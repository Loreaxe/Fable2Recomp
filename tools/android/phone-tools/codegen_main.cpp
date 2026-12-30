// librefii_codegen.so: the ReXGlue generator as a program, run by the launcher as a child process
// (AndroidPhoneCompiler). The generator itself is src/recompiler, the library the desktop launcher
// loads, compiled into this one: the SDK's own command line is not in the package it installs, and
// the phone needs one command of it.
//
//   librefii_codegen.so --force codegen <manifest>
#include <refii_recompiler/recompiler.h>

#include <cstdio>
#include <cstring>

namespace {

int32_t Report(void*, int32_t event, const char* detail, int32_t index, int32_t total) {
  // One line for each step in the attempt's log; the launcher shows its own phases.
  if (event == REFII_RECOMPILER_EVENT_MODULE_STARTED) {
    std::printf("module %s (%d of %d)\n", detail, index + 1, total);
  } else if (detail != nullptr && *detail != '\0') {
    std::printf("%s\n", detail);
  }
  std::fflush(stdout);
  return 0;
}

}  // namespace

int main(int argc, char** argv) {
  const char* manifest = nullptr;
  if (argc == 4 && std::strcmp(argv[1], "--force") == 0 && std::strcmp(argv[2], "codegen") == 0) {
    manifest = argv[3];
  }
  if (manifest == nullptr) {
    std::fprintf(stderr, "Usage: %s --force codegen <manifest>\n", argc > 0 ? argv[0] : "codegen");
    return 2;
  }
  char error[4096] = {};
  const int32_t status =
      refii_recompiler_v1_codegen(manifest, Report, nullptr, error, sizeof(error));
  if (status != REFII_RECOMPILER_OK) {
    std::fprintf(stderr, "error: %s\n", error);
  }
  return status;
}
