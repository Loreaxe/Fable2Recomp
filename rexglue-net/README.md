# rexglue-net: the ReXGlue SDK

`rexglue-sdk/` is a git submodule: our branch of ReXGlue 0.16.1
(`https://github.com/Loreaxe/rexglue-sdk.git`). It holds everything of ours that belongs to ReXGlue,
RexNet (`src/rexnet/`) among it. What belongs to Fable 2, Fable 3 or our host is in `src/`, `Fable2/`
and `Fable3/` of this repository, and reaches the SDK through its public headers.

There is no overlay any more. Up to ReXGlue 0.10 a `shadow/` folder here held changed copies of SDK
files that the build put over the SDK's own. A change to the SDK is now a commit on its branch, which
arrives here by moving the submodule. What the old overlay held is in this repository's
history: `git log -- rexglue-net/shadow`.

## Building

The build finds an installed SDK package. This makes it, once and again after the submodule moves:

```
cmake -P cmake/refii_build_sdk.cmake
```

The package goes to `out/sdk/<platform>`; the options are at the top of the script. For another one
pass `-DREFII_REXGLUE_PACKAGE_DIR=<folder>` when configuring this repository.

- **Version tags.** The SDK names its version after its `v*` tags, and our build asks for exactly
  0.16.1. A shallow clone has no tags: `-DFETCH_TAGS=ON` fetches them. They have to exist in the
  repository the submodule points at.
- **Compilers.** Clang 20 on Linux and Android, 22 on Windows, Apple's Clang 17. The SDK's configure
  refuses older ones.
- **Rust.** RexNet needs cargo; `-DREXNET=OFF` leaves it out.
- **Profiler.** The SDK is built with its in-game Tracy (the F4 menu), Release too, except for
  Android; `-DTRACY=OFF` leaves it out. It takes Capstone from `src/thirdparty/capstone`, and git has to
  be on the PATH: the build applies the SDK's changes to a copy of Tracy.
- **SDK sources.** `git submodule update --init --recursive` fetches what the SDK is built from.

## What a package of the game takes from it

The `rex*` libraries of the package, the headers the game code is compiled against
(`bin/recompile/include`) and the code generator, which is linked into our own `refii_recompiler`.
The game module a player's machine builds links `rexkernel`, `rexxam`, `rexppc` and `rexbase`
(`Godot/src/Engine/recompile/PayloadLibraries.cs`), so those must come from the same build as the
headers.

## RexNet

Per-game configuration is `rexnet.toml` in the title's metadata folder; see
`rexglue-sdk/src/rexnet/README.md`.
