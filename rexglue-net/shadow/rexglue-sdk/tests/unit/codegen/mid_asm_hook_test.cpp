/**
 * @file codegen/mid_asm_hook_test.cpp
 * @brief The host floating point mode after a mid function hook.
 * @license BSD 3-Clause License; see the SDK LICENSE.
 */

#include <catch2/catch_test_macros.hpp>

#include <cstdint>
#include <filesystem>
#include <fstream>
#include <initializer_list>
#include <iterator>
#include <string>
#include <string_view>
#include <vector>

#include <rex/codegen/codegen_context.h>
#include <rex/codegen/codegen_writer.h>
#include <rex/codegen/test_support.h>

namespace {
namespace fs = std::filesystem;
using namespace rex::codegen;

constexpr uint32_t kBase = 0x82000000;
constexpr uint32_t kVaddfp = 0x1020180A;
constexpr uint32_t kVsubfp = 0x1040184A;
constexpr uint32_t kFadd = 0xFC22182A;
constexpr uint32_t kBlr = 0x4E800020;

/// Emits one function with a hook on its second instruction and returns the generated text.
std::string EmitWithHook(std::string_view name, bool with_hook,
                         std::initializer_list<uint32_t> opcodes) {
  const fs::path root = fs::temp_directory_path() / "rexglue_mid_asm_hook_test" / name;
  fs::remove_all(root);
  fs::create_directories(root);
  std::vector<uint8_t> bytes;
  for (uint32_t opcode : opcodes) {
    for (int shift : {24, 16, 8, 0})
      bytes.push_back(static_cast<uint8_t>(opcode >> shift));
  }
  const uint32_t size = static_cast<uint32_t>(bytes.size());
  TestModule module;
  module.Load(kBase, bytes.data(), bytes.size());
  RecompilerConfig config;
  config.projectName = "hook_test";
  config.outDirectoryPath = "generated";
  if (with_hook) {
    MidAsmHook hook;
    hook.name = "TestHook";
    config.midAsmHooks.emplace(kBase + 4, hook);
  }
  CodegenContext context =
      CodegenContext::Create(BinaryView::fromModule(module), std::move(config));
  context.setConfigDir(root);
  context.analysisState().format = "xex";
  context.analysisState().loadAddress = kBase;
  context.analysisState().entryPoint = kBase;
  context.analysisState().imageSize = size;
  auto* function = context.graph.addFunction(kBase, size, FunctionAuthority::DISCOVERED, true);
  REQUIRE(function != nullptr);
  function->discover({{kBase, size}}, {}, {});
  function->seal();
  CodegenWriter writer(context);
  REQUIRE(writer.write(false));

  std::string text;
  for (const auto& entry : fs::directory_iterator(root / "generated")) {
    if (entry.path().filename().string().starts_with("hook_test_recomp.") &&
        entry.path().extension() == ".cpp") {
      std::ifstream stream(entry.path(), std::ios::binary);
      text.append(std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>());
    }
  }
  std::error_code error;
  fs::remove_all(root, error);
  return text;
}

size_t Count(const std::string& text, std::string_view needle) {
  size_t count = 0;
  for (size_t at = text.find(needle); at != std::string::npos; at = text.find(needle, at + 1))
    ++count;
  return count;
}
}  // namespace

TEST_CASE("A vector operation after a mid function hook sets the FP mode again",
          "[codegen][mid_asm_hook]") {
  const std::string text = EmitWithHook("vector", true, {kVaddfp, kVsubfp, kBlr});
  const size_t hook = text.find("TestHook(");
  REQUIRE(hook != std::string::npos);
  CHECK(Count(text, "ctx.fpscr.enableFlushMode();") == 2);
  CHECK(text.find("ctx.fpscr.enableFlushMode();", hook) != std::string::npos);
}

TEST_CASE("A scalar operation after a mid function hook sets the FP mode again",
          "[codegen][mid_asm_hook]") {
  const std::string text = EmitWithHook("scalar", true, {kFadd, kFadd, kBlr});
  const size_t hook = text.find("TestHook(");
  REQUIRE(hook != std::string::npos);
  CHECK(Count(text, "ctx.fpscr.disableFlushMode();") == 2);
  CHECK(text.find("ctx.fpscr.disableFlushMode();", hook) != std::string::npos);
}

TEST_CASE("Without a hook a run of vector operations sets the FP mode once",
          "[codegen][mid_asm_hook]") {
  const std::string text = EmitWithHook("no_hook", false, {kVaddfp, kVsubfp, kBlr});
  CHECK(Count(text, "ctx.fpscr.enableFlushMode") == 1);
}
