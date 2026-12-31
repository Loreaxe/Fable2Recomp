# Android native build

The ARM64 runtime libraries (the guest runtime, host bridge, Lua, the Bink and XMA
decoders, RexNet) are built from this repository by `build-native.py`. The game module is
made from the player's own game image, normally on the phone itself; it is never committed
or packaged. `build-apk.py` runs this build as its native step (see
[the Android guide](../../docs/android.md)).

## Building the runtime

Needs NDK r29, CMake 3.25+, Ninja, Python 3, the pinned ReXGlue SDK and zlib submodules
(or `--sdk-source` / `--zlib-source` pointing at initialized trees), rustup's
`aarch64-linux-android` target for `--rexnet`. Generating a game module on the PC
(`--game-directory`) also needs `--host-codegen`, the desktop `rexglue` generator built from the
same SDK revision: the build generates on the PC and never runs an ARM64 generator there.

ReXGlue 0.16 needs Clang 20 or newer; r29 (29.0.14206865) has 21. The NDK, the phone compiler's LLVM
pin and the bundle's sysroot and Clang resources are one set: `NDK_REVISION` and `LLVM_PIN` in `build-phone-tools.py`,
the revision in `export-apk.py` and `AndroidPhoneCompiler.cs`, and the workflow's `NDK_RUNTIME` and
`LLVM_PIN` move together.

The SDK is built first and installed into `<output>/sdk` (`cmake/refii_build_sdk.cmake`); the runtime
is built against that package.

```sh
python tools/android/build-native.py --ndk <ndk-r29> \
  --output <outside the repo>/android-native --api 31 --jobs 8 --rexnet
```

`native/` holds the production closure, with the NDK's `libc++_shared.so`.
`native-manifest.json` records the target, each library's hash, SONAME and NEEDED edges,
the 16 KiB ELF load alignment, the compiler and the header identities the game module must
match; `build/compile_commands.json` lists the payload hooks the phone compiler bundle
carries. Build commands and logs are written beside them.

## The phone compiler bundle

`pack-phone-bundle.py` refreshes the bundle `export-apk.py --phone-compiler-bundle` packages.
Its `data.zip` holds the NDK sysroot and resources, the SDK and bridge headers, the public
version configs and the payload hook sources; `bundle.json` hashes every file and records
the hook recipe, and `bundle-proof.json` binds the ZIP to its `native-manifest.json`. The
export checks the signed APK's copy against those hashes. No game file, generated source or
module is in it.

The hooks' include directories come from the build's compile commands. Their headers are the SDK
package's, this checkout's (without other projects' sources below `src`), and four of Tracy's from the
SDK's source with its licence: Fable 2's hooks name Tracy's macros with the profiler off, and the
Android SDK package has no Tracy. `build-native.py` stops right after its configure step when a hook has
an include directory that the bundle does not carry.

Its executables are `librefii_clang.so`, `librefii_lld.so` and `librefii_codegen.so` (Clang, ELF
lld and the ReXGlue generator as ARM64/Bionic/API 31 PIEs from NDK r29's LLVM, source pin
`5e96669f06077099aa41290cdb4c5e6fa0f59349`), and `librefii_phone_bridge.so`.
`build-phone-tools.py` builds them into a folder that `pack-phone-bundle.py --tools-from` (and
`build-apk.toml`'s `phone_tools_from`) takes. The generator and bridge come from this checkout's SDK
package (`REFII_ANDROID_PHONE_TOOLS` in `cmake/refii_android.cmake`); Clang and lld are cross-built from
llvm-project at the pin, or, without `--llvm-source`, reused from an earlier bundle:

The pin is the llvm-project revision that r29's `BUILD_INFO` names. GitHub's llvm-project does not have
it; fetch it from `https://android.googlesource.com/toolchain/llvm-project`.

```sh
python tools/android/build-phone-tools.py --ndk <ndk-r29> --native <a build-native.py output> \
  --llvm-source <llvm-project at the pin> --out <new folder>
```

Clang and LLD depend on the pin and the NDK alone, so they can be built once and reused:
`--llvm-only --llvm-source <llvm-project at the pin> --out <folder>` builds just those two (no
`--native`), and a later run's `--tools-from <folder>` takes them while building the generator and
bridge from its own checkout. The release workflow caches them this way
(`.github/workflows/reusable-build-android.yml`).

They must keep these SONAMEs, 16 KiB load alignment and no RPATH; every payload
translation unit is compiled with `payload_abi_guard.h` and the guest's floating-point model
(precise, no contraction). The app runs them from its extracted native library directory.

## A game module compiled on a PC

`--game-directory <folder with default.xex and default.xexp>` also generates and compiles
the module (`build/private-module/librefii_generated.so`, with
`private-module-manifest.json`); `--generated-dir` compiles earlier generated source
instead. Keep both outside the repository and import them with `prepare-import.py`.

- **Bridge.** The module logs and reads the guest's clock through the runtime's C bridge
  (`src/runtime/include/core/rex_payload_bridge.h`). Every generated and hook translation unit
  forces an assertion of that, and the build audits each ELF object for the SDK's C++ logger.
- **Physical memory offset.** `REX_PHYSICAL_OFFSET_IN_CODE` is a setting of the SDK package that
  the module must be compiled with too. The bundle records it (`Definitions` in `bundle.json`). It is on
  for ARM64 Android and Linux, so one build runs on 4 KiB and 16 KiB pages.
- **ARM64 barriers.** ReXGlue 0.16 writes a host fence for PPC `sync`, `lwsync` and `eieio`.
  `prepare-generated.py` checks that, and restores the fences in source of an older generator (a
  content-addressed copy under `build/android-generated/`).

## Self-tests

Fibers, threads and clocks are the SDK's, tested by its own unit tests. The tooling's own tests: `python -m unittest discover -s tools/android/tests`.

## Runtime constraints

- The guest initializes and steps on one dedicated OS thread: a guest fiber cannot move
  between threads, and the guest cannot be torn down live, so restart the process instead.
- Godot owns the Activity, the window, input and sound. No library of the APK links SDL: the SDK's SDL
  drivers are modules of their own, which are not packaged. SDL cannot run here without `SDLActivity`.
- Some older kernels ignore `MAP_FIXED_NOREPLACE`; the runtime checks the address it got,
  unmaps a moved mapping and never falls back to `MAP_FIXED`.
- No `content://` paths: an importer copies files to ordinary app storage first.
- API 31 and 32 keep crash diagnostics without Bionic's API 33 `execinfo`.
