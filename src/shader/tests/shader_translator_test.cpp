// Host tests for the shader translator and its report, on blobs written here by hand: a container
// with one or two constants and a few microcode instructions. No shader of the games is in this
// file, and none may be added.

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>
#include <utility>
#include <vector>

#include "shader/refii_shader_build.h"
#include "shader/refii_shader_xenos_translator.h"
#include "shader/shader_sbk_pipeline.h"

namespace {

namespace fs = std::filesystem;

int g_failures = 0;
std::string g_test;
std::string g_output;

void Check(bool held, const char* what, int line) {
  if (held) {
    return;
  }
  ++g_failures;
  std::fprintf(stderr, "[shader_translator_test] %s, line %d: %s\n--- output\n%s\n---\n",
               g_test.c_str(), line, what, g_output.c_str());
}
#define CHECK(condition) Check((condition), #condition, __LINE__)

std::size_t Count(const std::string& text, const std::string& part) {
  std::size_t count = 0;
  for (std::size_t at = text.find(part); at != std::string::npos;
       at = text.find(part, at + part.size())) {
    ++count;
  }
  return count;
}

bool Has(const std::string& text, const std::string& part) {
  return text.find(part) != std::string::npos;
}

// `before` is in the text, and `after` follows it.
bool InOrder(const std::string& text, const std::string& before, const std::string& after) {
  const std::size_t at = text.find(before);
  return at != std::string::npos && text.find(after, at + before.size()) != std::string::npos;
}

// ---- Microcode -------------------------------------------------------------------------------

struct Instruction {
  std::uint32_t words[3] = {};
  bool fetch = false;
  int element = -1;  // a vertex fetch: what it reads, usage | usage index << 4
};

constexpr int kAlways = -1;  // else the predicate value the instruction runs on

// A register component list ("xy") as a fetch source swizzle.
std::uint32_t SourceSwizzle(const char* components) {
  std::uint32_t swizzle = 0;
  for (std::uint32_t i = 0; components[i] != '\0'; ++i) {
    const char* const names = "xyzw";
    swizzle |= std::uint32_t(std::strchr(names, components[i]) - names) << (i * 2);
  }
  return swizzle;
}

struct Fetch {
  std::uint32_t opcode = 1;  // tfetch
  std::uint32_t destination = 0;
  std::uint32_t source = 0;
  const char* coordinates = "xy";
  std::uint32_t sampler = 0;
  std::uint32_t dimension = 1;  // 2D
  bool computed_lod = true;
  bool register_lod = false;
  bool register_gradients = false;
  int lod_bias = 0;           // sixteenths of a level
  std::uint32_t filter = 3;   // min and mag: 0 point, 1 linear, 3 the texture's own
  std::uint32_t mip_filter = 3;
  int offset_x = 0;           // half texels
  int predicate = kAlways;
};

constexpr std::uint32_t kGetGradients = 18;
constexpr std::uint32_t kSetTexLod = 24;
constexpr std::uint32_t kSetGradientH = 25;

Instruction Encode(const Fetch& fetch) {
  Instruction out;
  out.fetch = true;
  out.words[0] = fetch.opcode | fetch.source << 5 | fetch.destination << 12 | 1u << 19 |
                 fetch.sampler << 20 | SourceSwizzle(fetch.coordinates) << 26;
  out.words[1] = 0x688u /* .xyzw */ | fetch.filter << 12 | fetch.filter << 14 |
                 fetch.mip_filter << 16 | 7u << 18 | 7u << 21 | 3u << 24 | 3u << 26 |
                 std::uint32_t(fetch.computed_lod) << 28 | std::uint32_t(fetch.register_lod) << 29 |
                 std::uint32_t(fetch.predicate != kAlways) << 31;
  out.words[2] = std::uint32_t(fetch.register_gradients) |
                 (std::uint32_t(fetch.lod_bias) & 0x7Fu) << 2 | fetch.dimension << 14 |
                 (std::uint32_t(fetch.offset_x) & 0x1Fu) << 16 |
                 std::uint32_t(fetch.predicate == 1) << 31;
  return out;
}

// vfetch rD.xyzw of one vertex element
constexpr int kTangent = 6;

Instruction FetchVertex(std::uint32_t destination, int element) {
  Instruction out;
  out.fetch = true;
  out.element = element;
  out.words[0] = destination << 12 | 1u << 19;
  out.words[1] = 0x688u;  // .xyzw
  return out;
}

constexpr std::uint32_t kNoScalar = 50;  // retain_prev
constexpr std::uint32_t kSetpNe = 28;
constexpr std::uint32_t kVectorMul = 1;

// mul rD.xyzw, rS, rS
Instruction Square(std::uint32_t destination, std::uint32_t source, int predicate = kAlways) {
  Instruction out;
  out.words[0] = destination | 0xFu << 16 | kNoScalar << 26;
  out.words[1] = std::uint32_t(predicate == 1) << 27 | std::uint32_t(predicate != kAlways) << 28;
  out.words[2] = source << 16 | source << 8 | kVectorMul << 24 | 7u << 29;
  return out;
}

// setp_ne p0, rS.x
Instruction SetPredicate(std::uint32_t source) {
  Instruction out;
  out.words[0] = kSetpNe << 26;
  out.words[2] = source | 2u << 24 /* max */ | 7u << 29;
  return out;
}

// kill_gt rA, rB.wzyx: writes nothing.
Instruction KillGreater(std::uint32_t left, std::uint32_t right) {
  constexpr std::uint32_t kReversed = 0x1Bu;  // each component's swizzle counts from its own
  std::uint32_t swizzle = 0;
  for (std::uint32_t i = 0; i < 4; ++i) {
    swizzle |= (((kReversed >> (i * 2)) - i) & 3u) << (i * 2);
  }
  Instruction out;
  out.words[0] = kNoScalar << 26;
  out.words[1] = swizzle << 8;
  out.words[2] = left << 16 | right << 8 | 25u << 24 | 7u << 29;
  return out;
}

// max oC0 (pixel) or an export register, rS, rS
Instruction Export(std::uint32_t target, std::uint32_t source) {
  Instruction out;
  out.words[0] = target | 1u << 15 | 0xFu << 16 | kNoScalar << 26;
  out.words[2] = source << 16 | source << 8 | 2u << 24 | 7u << 29;
  return out;
}

// One control flow instruction: an exec carries its body.
struct Flow {
  std::uint64_t bits = 0;
  std::vector<Instruction> body;
};

constexpr std::uint64_t kExec = 1, kExecEnd = 2, kExecPredicated = 5, kJump = 11;

Flow Exec(std::vector<Instruction> body, int predicate = kAlways) {
  Flow flow;
  flow.bits = (predicate == kAlways ? kExec : kExecPredicated) << 44 |
              std::uint64_t(predicate == 1) << 42;
  flow.body = std::move(body);
  return flow;
}

Flow End(std::vector<Instruction> body) {
  Flow flow = Exec(std::move(body));
  flow.bits = kExecEnd << 44;
  return flow;
}

// jmp to control flow instruction `target` where p0 equals `predicate`.
Flow Jump(std::uint32_t target, int predicate) {
  Flow flow;
  flow.bits = kJump << 44 | std::uint64_t(predicate == 1) << 42 | 1u << 14 | target;
  return flow;
}

struct Sampler {
  const char* name;
  std::uint16_t index;
};

class Bytes {
 public:
  void Word(std::uint32_t value) {
    for (int shift = 24; shift >= 0; shift -= 8) {
      data.push_back(std::uint8_t(value >> shift));
    }
  }
  void Half(std::uint32_t value) {
    data.push_back(std::uint8_t(value >> 8));
    data.push_back(std::uint8_t(value));
  }
  void Text(const char* text) { data.insert(data.end(), text, text + std::strlen(text) + 1); }
  void Align() { data.resize((data.size() + 3) & ~std::size_t(3)); }
  void Patch(std::size_t at, std::uint32_t value) {
    for (int i = 0; i < 4; ++i) {
      data[at + i] = std::uint8_t(value >> (24 - i * 8));
    }
  }
  std::vector<std::uint8_t> data;
};

// The compiled shader container: header, constant table, shader record, microcode. A pixel
// shader starts with TEXCOORD0 in r0 and writes one colour.
std::vector<std::uint8_t> Blob(bool pixel, const std::vector<Sampler>& samplers,
                               std::vector<Flow> flows) {
  if (flows.size() % 2 != 0) {
    flows.emplace_back();
  }
  std::vector<std::uint32_t> code(flows.size() / 2 * 3);
  std::vector<std::uint32_t> elements;
  for (std::size_t i = 0; i < flows.size(); ++i) {
    std::uint64_t bits = flows[i].bits;
    if (!flows[i].body.empty()) {
      bits |= code.size() / 3 | std::uint64_t(flows[i].body.size()) << 12;
      for (std::size_t k = 0; k < flows[i].body.size(); ++k) {
        bits |= std::uint64_t(flows[i].body[k].fetch) << (16 + k * 2);
        if (flows[i].body[k].element >= 0) {
          elements.push_back(std::uint32_t(code.size() / 3) |
                             std::uint32_t(flows[i].body[k].element) << 12);
        }
        code.insert(code.end(), std::begin(flows[i].body[k].words),
                    std::end(flows[i].body[k].words));
      }
    }
    std::uint32_t* const pair = code.data() + i / 2 * 3;
    if (i % 2 == 0) {
      pair[0] = std::uint32_t(bits);
      pair[1] |= std::uint32_t(bits >> 32);
    } else {
      pair[1] |= std::uint32_t(bits & 0xFFFF) << 16;
      pair[2] = std::uint32_t(bits >> 16);
    }
  }

  Bytes out;
  for (int i = 0; i < 9; ++i) {
    out.Word(0);
  }
  out.Patch(0, 0x102A1100u | std::uint32_t(!pixel));
  out.Patch(16, std::uint32_t(out.data.size()));
  out.Word(0);
  const std::size_t table = out.data.size();
  for (std::uint32_t value : {28u, 0u, 0u, std::uint32_t(samplers.size()), 28u, 0u, 0u}) {
    out.Word(value);
  }
  const std::size_t constants = out.data.size();
  for (const Sampler& sampler : samplers) {
    out.Word(0);
    out.Half(3);  // the sampler registers
    out.Half(sampler.index);
    out.Half(1);
    out.Half(0);
    out.Word(0);
    out.Word(0);
  }
  for (std::size_t i = 0; i < samplers.size(); ++i) {
    out.Patch(constants + i * 20, std::uint32_t(out.data.size() - table));
    out.Text(samplers[i].name);
  }
  out.Align();
  out.Patch(24, std::uint32_t(out.data.size()));
  out.Word(0);
  out.Word(std::uint32_t(code.size() * 4));
  out.Word(0);
  out.Word(0xFF00);  // no parameter register
  out.Word(0);
  out.Word(pixel ? 1u << 5 : 0u);
  out.Word(0);
  out.Word(pixel ? 1u : std::uint32_t(elements.size()));  // COLOR0, or the vertex elements
  out.Word(pixel ? 5u << 4 : 0u);  // TEXCOORD0 in r0
  for (std::uint32_t element : elements) {
    out.Word(element);
  }
  out.Patch(4, std::uint32_t(out.data.size()));
  for (std::uint32_t word : code) {
    out.Word(word);
  }
  out.Patch(8, std::uint32_t(code.size() * 4));
  return out.data;
}

fs::path g_dir;

fs::path Write(const std::string& name, const std::vector<std::uint8_t>& blob) {
  const fs::path path = g_dir / (name + ".bin");
  std::ofstream(path, std::ios::binary)
      .write(reinterpret_cast<const char*>(blob.data()), std::streamsize(blob.size()));
  return path;
}

std::string Read(const fs::path& path) {
  std::ifstream file(path, std::ios::binary);
  return {std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
}

// The Godot stage of one blob, whitespace at line starts removed.
std::string Translate(const std::string& name, bool pixel, const std::vector<Sampler>& samplers,
                      std::vector<Flow> flows, refii::shader::XenosTranslationNotes* notes = nullptr) {
  g_test = name;
  const fs::path output = g_dir / (name + ".gdshaderinc");
  std::string error;
  g_output.clear();
  const bool ok = refii::shader::TranslateXenosShaderBlob(
      Write(name, Blob(pixel, samplers, std::move(flows))), "godot", pixel ? "pixel" : "vertex",
      name, output, {}, &error, nullptr, {}, "Fable2", notes);
  const std::string text = Read(output);
  for (std::size_t i = 0; i < text.size(); ++i) {
    if (text[i] != '\t') {
      g_output += text[i];
    }
  }
  if (!error.empty()) {
    g_output += error;
  }
  CHECK(ok);
  return g_output;
}

// ---- The report ------------------------------------------------------------------------------

void TestReportCountsStubsAndNamesDroppedInstructions() {
  g_test = "report";
  Fetch gradient;
  gradient.opcode = kSetGradientH;
  Fetch by_register;
  by_register.register_gradients = true;
  const std::vector<Sampler> samplers = {{"g_Test", 0}};

  std::ofstream manifest(g_dir / "manifest.tsv");
  manifest << "header\n";
  const auto add = [&](int index, const char* stage, const char* name, std::vector<Flow> flows) {
    const fs::path path =
        Write(name, Blob(std::strcmp(stage, "pixel") == 0, samplers, std::move(flows)));
    manifest << "blob\tTest.sbk\t\t" << index << "\t\t" << stage << "\t\t\t" << name << "\t\t\t"
             << path.generic_string() << '\t' << name << '\n';
  };
  add(0, "pixel", "0000_plain", {End({Encode(Fetch{}), Export(0, 0)})});
  add(1, "vertex", "0001_export", {End({Export(33, 0)})});
  add(2, "pixel", "0002_dropped",
      {End({Encode(gradient), Encode(gradient), Encode(by_register), Export(0, 0)})});
  manifest.close();

  refii::shader::ShaderSbkTranslateOptions options;
  options.title = "Fable2";
  options.extract_manifest_path = g_dir / "manifest.tsv";
  options.translate_out_dir = g_dir / "out";
  options.report_path = g_dir / "out" / "compile_report.tsv";
  options.targets = "godot";
  refii::shader::ShaderSbkTranslateSummary summary;
  std::string error;
  CHECK(refii::shader::TranslateExtractedShaderSbk(options, &summary, &error));
  g_output = error + Read(options.report_path);

  // The empty stage of a shader that writes to memory is no success, and no failure either.
  CHECK(summary.attempted == 3);
  CHECK(summary.succeeded == 2);
  CHECK(summary.stubs == 1);
  CHECK(summary.failed == 0);
  CHECK(Count(g_output, "\tok\t0\tok\t") == 2);
  CHECK(Count(g_output, "\tstub\t0\t") == 1);

  // A left-out instruction is named, with its shader.
  CHECK(summary.warnings.size() == 1);
  CHECK(summary.warnings.size() == 1 && Has(summary.warnings[0], "0002_dropped") &&
        Has(summary.warnings[0], "setGradientH x2") &&
        Has(summary.warnings[0], "tfetch UseRegisterGradients"));
  CHECK(Count(g_output, "\tsetGradientH x2, tfetch UseRegisterGradients\n") == 1);
  CHECK(Count(g_output, "\tnone\n") == 2);

  // What the launcher log tells the player.
  const std::string line = refii::shader::DescribeShaderTranslateSummary(summary);
  g_output = line;
  CHECK(Has(line, "2 of 3 translated, 1 left empty"));
  CHECK(Has(line, "1 with instructions missing"));

  refii::shader::ShaderSbkCoverageOptions coverage;
  coverage.shader_root = options.translate_out_dir;
  coverage.extract_manifest_path = options.extract_manifest_path;
  coverage.report_path = options.report_path;
  coverage.targets = "godot";
  refii::shader::ShaderSbkCoverageSummary covered;
  CHECK(refii::shader::VerifyTranslatedShaderCoverage(coverage, &covered, &error));
  g_output = refii::shader::DescribeShaderCoverageSummary(covered) + error;
  CHECK(Has(g_output, "godot=2/3 (1 empty)"));

  // The set says which translator wrote it, and a set with a shader missing says nothing.
  const fs::path revision = options.translate_out_dir / REFII_SHADER_TRANSLATOR_REVISION_FILE;
  g_output = Read(revision);
  CHECK(g_output == std::to_string(REFII_SHADER_TRANSLATOR_REVISION) + "\n");
  fs::remove(g_dir / "0000_plain.bin");
  refii::shader::TranslateExtractedShaderSbk(options, &summary, &error);
  CHECK(summary.failed == 1);
  CHECK(!fs::exists(revision));
}

// ---- Texture levels --------------------------------------------------------------------------

const std::vector<Sampler> kOneSampler = {{"g_Test", 0}};

void TestAFetchOfAStatedLevelReadsThatLevel() {
  Fetch fetch;
  std::string text = Translate("implicit", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetch2D(ps_g_Test, r0.xy, vec2(0.0014648438, 0.0014648438)).xyzw;"));
  CHECK(!Has(text, "_lod("));

  fetch.computed_lod = false;
  text = Translate("level_zero", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetch2D_lod(ps_g_Test, r0.xy, vec2(0.0014648438, 0.0014648438), 0.0, 0).xyzw;"));

  // Its LOD bias is then the level, in sixteenths, and the texel offset counts that level's.
  fetch.lod_bias = 24;
  fetch.offset_x = 1;
  text = Translate("biased_level", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetch2D_lod(ps_g_Test, r0.xy, vec2(0.50146484, 0.0014648438), 1.5, "
                  "xr_level(textureQueryLevels(ps_g_Test), 1.5)).xyzw;"));

  fetch = Fetch{};
  fetch.computed_lod = false;
  fetch.dimension = 0;
  fetch.coordinates = "x";
  text = Translate("level_zero_1d", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetch1D_offset_lod(ps_g_Test, r0.x, 0.0014648438, 0.0, 0).xyzw;"));
  fetch.dimension = 2;
  fetch.coordinates = "xyz";
  text = Translate("level_zero_3d", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetch3D_lod(ps_g_Test_3d, r0.xyz, 0.0).xyzw;"));
  fetch.dimension = 3;
  text = Translate("level_zero_cube", true, kOneSampler, {End({Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "xr_tfetchCube_lod(ps_g_Test_cube, r0.xyz, cubeMapData, 0.0).xyzw;"));

  // A vertex stage has no gradients: its plain fetch is level 0.
  fetch = Fetch{};
  fetch.computed_lod = false;
  text = Translate("vertex_level_zero", false, kOneSampler, {End({Encode(fetch), Export(62, 0)})});
  CHECK(Has(text, "xr_tfetch2D(vs_g_Test, r0.xy, "));
}

void TestGetGradientsAndSetTexLod() {
  Fetch gradients;
  gradients.opcode = kGetGradients;
  gradients.destination = 1;
  gradients.coordinates = "xw";
  refii::shader::XenosTranslationNotes notes;
  std::string text = Translate("get_gradients", true, {},
                               {End({Encode(gradients), Export(0, 1)})}, &notes);
  CHECK(InOrder(text, "vec2 xr_dx0 = dFdx(r0.xw), xr_dy0 = dFdy(r0.xw);",
                "r1.xyzw = xr_getGradients(xr_dx0, xr_dy0).xyzw;"));
  CHECK(notes.dropped_instructions == 0);

  // The gradients come from all four pixels of a quad, so ahead of the instruction's predicate.
  gradients.predicate = 1;
  text = Translate("get_gradients_predicated", true, {},
                   {End({SetPredicate(0), Encode(gradients), Export(0, 1)})});
  CHECK(InOrder(text, "xr_dy0 = dFdy(r0.xw);\nif (p0)\n{\n", "= xr_getGradients("));

  // setTexLOD holds until the next one, and the fetches that ask for it read that level.
  Fetch level;
  level.opcode = kSetTexLod;
  level.source = 1;
  level.coordinates = "z";
  Fetch fetch;
  fetch.computed_lod = false;
  fetch.register_lod = true;
  fetch.filter = 0;
  fetch.mip_filter = 0;
  text = Translate("set_tex_lod", true, {{"g_DepthTextureSampler", 0}},
                   {Exec({Encode(level)}), End({Encode(fetch), Export(0, 0)})}, &notes);
  CHECK(InOrder(text, "float xr_tex_lod = 0.0;\n", "xr_tex_lod = r1.z;\n"));
  CHECK(InOrder(text, "xr_tex_lod = r1.z;\n",
                "vec2(0.0014648438, 0.0014648438), xr_tex_lod, "
                "xr_level(textureQueryLevels(ps_g_DepthTextureSampler), xr_tex_lod)).xyzw;"));
  // Godot's own depth buffer has one level, and a filter without mipmaps reads only the first.
  CHECK(Has(text, "uniform sampler2D ps_g_DepthTextureSampler : hint_default_black, "
                  "filter_nearest_mipmap, repeat_disable;"));
  CHECK(notes.dropped_instructions == 0);

  fetch.lod_bias = -8;
  level.predicate = 0;
  text = Translate("set_tex_lod_biased", true, kOneSampler,
                   {End({SetPredicate(0), Encode(level), Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, "if (!p0)\n{\nxr_tex_lod = r1.z;\n}\n"));
  CHECK(Has(text, "xr_tex_lod + -0.5, xr_level("));

  text = Translate("no_tex_lod", true, kOneSampler, {End({Encode(Fetch{}), Export(0, 0)})});
  CHECK(!Has(text, "xr_tex_lod"));
}

// ---- Predicates ------------------------------------------------------------------------------

void TestAPredicatedFetchTakesItsGradientsFirst() {
  // The console has all four pixels' coordinates for the level; `texture` in an `if` has not.
  const std::string take = "vec2 xr_dx0 = dFdx(r0.xy), xr_dy0 = dFdy(r0.xy);\n";
  const std::string read =
      "if (p0)\n{\nr0.xyzw = xr_tfetch2D_grad(ps_g_Test, r0.xy, vec2(0.0014648438, 0.0014648438), "
      "xr_dx0, xr_dy0).xyzw;\n}\n";
  Fetch fetch;
  fetch.predicate = 1;
  std::string text = Translate("predicated", true, kOneSampler,
                               {End({SetPredicate(0), Encode(fetch), Export(0, 0)})});
  CHECK(Has(text, take + read));

  // An exec on the predicate its instructions carry themselves adds nothing but a branch around
  // the gradients; without a fetch that needs them it stays as it was.
  text = Translate("predicated_exec", true, kOneSampler,
                   {Exec({SetPredicate(0)}), Exec({Square(1, 0, 1), Encode(fetch)}, 1),
                    End({Export(0, 0)})});
  CHECK(Has(text, "}\n" + take + read));
  CHECK(Count(text, "if (p0)") == 2);
  text = Translate("predicated_exec_alu", true, kOneSampler,
                   {Exec({SetPredicate(0)}), Exec({Square(1, 0, 1)}, 1), End({Export(0, 0)})});
  CHECK(Has(text, "if (p0)\n{\nif (p0)\n{\n"));

  // So does a jump over instructions that carry the other predicate.
  text = Translate("predicated_jump", true, kOneSampler,
                   {Exec({SetPredicate(0)}), Jump(3, 0), Exec({Square(1, 0, 1), Encode(fetch)}),
                    End({Export(0, 0)})});
  CHECK(Has(text, "}\n" + take + read));
  CHECK(Count(text, "if (p0)") == 2);
  // One over an instruction without a predicate is the only test there is.
  text = Translate("needed_jump", true, kOneSampler,
                   {Exec({SetPredicate(0)}), Jump(3, 0), Exec({Square(1, 0), Encode(fetch)}),
                    End({Export(0, 0)})});
  CHECK(Has(text, "if (p0)\n{\nr1.xyzw = r0.xyzw * r0.xyzw;\n" + take + read + "}\n"));

  // Nothing is taken where there is no level to pick: a filter without mipmaps, a stated level,
  // a shadow map, a vertex stage, and the post chain, which runs as compute.
  Fetch plain = fetch;
  plain.filter = 1;
  plain.mip_filter = 0;
  text = Translate("no_mips", true, kOneSampler,
                   {End({SetPredicate(0), Encode(plain), Export(0, 0)})});
  CHECK(!Has(text, "dFdx") && !Has(text, "_grad("));
  plain = fetch;
  plain.computed_lod = false;
  text = Translate("stated_level", true, kOneSampler,
                   {End({SetPredicate(0), Encode(plain), Export(0, 0)})});
  CHECK(!Has(text, "dFdx") && Has(text, "xr_tfetch2D_lod("));
  text = Translate("shadow_map", true, {{"g_ShadowMapSampler", 0}},
                   {End({SetPredicate(0), Encode(fetch), Export(0, 0)})});
  CHECK(!Has(text, "dFdx") && !Has(text, "_grad("));
  text = Translate("vertex", false, kOneSampler,
                   {End({SetPredicate(0), Encode(fetch), Export(62, 0)})});
  CHECK(!Has(text, "dFdx") && !Has(text, "_grad("));
  text = Translate("pshader_postprocessing_test", true, kOneSampler,
                   {End({SetPredicate(0), Encode(fetch), Export(0, 0)})});
  CHECK(!Has(text, "dFdx") && !Has(text, "_grad("));

  // The bias on a level the gradients pick.
  plain = Fetch{};
  plain.lod_bias = -16;
  text = Translate("biased", true, kOneSampler, {End({Encode(plain), Export(0, 0)})});
  CHECK(Has(text, take));
  CHECK(Has(text, "xr_dx0 * exp2(-1.0), xr_dy0 * exp2(-1.0)).xyzw;"));
  plain = fetch;
  plain.dimension = 3;
  plain.coordinates = "xyz";
  text = Translate("predicated_cube", true, kOneSampler,
                   {End({SetPredicate(0), Encode(plain), Export(0, 0)})});
  CHECK(Has(text, "vec3 xr_dx0 = dFdx(cubeMapData.dirs[clamp(int(r0.z), 0, 1)])"));
  CHECK(Has(text, "xr_tfetchCube_grad(ps_g_Test_cube, r0.xyz, cubeMapData, xr_dx0, xr_dy0)"));
}

// ---- Kills -----------------------------------------------------------------------------------

void TestAKillComparesAllFourComponents() {
  const std::string text =
      Translate("kill", true, {}, {End({KillGreater(0, 1), Export(0, 0)})});
  CHECK(Has(text, "if (xr_any_gt(r0.xyzw, r1.wzyx)) { discard; }"));
}

// ---- Vertex inputs ---------------------------------------------------------------------------

void TestATangentCarriesItsHandedness() {
  // A repeated mesh reads its tangent as TANGENT0 and takes the bitangent as cross(N, T) * w.
  const std::string text =
      Translate("vshader_repeatedmaterial", false, {}, {End({FetchVertex(1, kTangent), Export(62, 1)})});
  CHECK(Has(text, "r1.xyzw = vec4(xr_file_dir(TANGENT), "
                  "dot(cross(NORMAL, TANGENT), BINORMAL) < 0.0 ? -1.0 : 1.0).xyzw;"));
}

}  // namespace

int main(int argc, char** argv) {
  g_dir = argc > 1 ? fs::path(argv[1]) : fs::current_path() / "shader_translator_test";
  fs::remove_all(g_dir);
  fs::create_directories(g_dir / "out");

  TestReportCountsStubsAndNamesDroppedInstructions();
  TestAFetchOfAStatedLevelReadsThatLevel();
  TestGetGradientsAndSetTexLod();
  TestAPredicatedFetchTakesItsGradientsFirst();
  TestAKillComparesAllFourComponents();
  TestATangentCarriesItsHandedness();

  if (g_failures != 0) {
    std::fprintf(stderr, "[shader_translator_test] %d check(s) failed\n", g_failures);
    return EXIT_FAILURE;
  }
  fs::remove_all(g_dir);
  std::puts("[shader_translator_test] all passed");
  return EXIT_SUCCESS;
}
