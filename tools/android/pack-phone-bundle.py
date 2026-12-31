#!/usr/bin/env python3
"""Refresh the phone compiler bundle for this checkout's native runtime.

The bundle is what lets the phone generate, compile and link the game itself
(`export-apk.py --phone-compiler-bundle`). Its executable tools (the ARM64
Clang, lld and ReXGlue generator, and the phone bridge) are taken unchanged from
`--tools-from` (build-phone-tools.py's output, or an earlier bundle), with its NDK
sysroot, Clang resources, third-party headers and recipe pins; this checkout and a
`build-native.py` output are laid over them: the runtime libraries, the public headers, the payload hook sources the
phone compiles and the version configs. The data ZIP is rehashed and `bundle-proof.json` binds it to the new
`native-manifest.json`. No game files, generated source or game module are read
or written.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import shlex
import shutil
import sys
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parent))
from android_common import inspect_elf, private_resource  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
HEADER_SUFFIXES = ('.h', '.hpp', '.hxx', '.inc', '.inl', '.ipp', '.def', '.tcc')
# The checkout's folders whose headers go into the bundle at the same path.
CHECKOUT_HEADERS = ('src', 'Fable2/src', 'Fable3/src', 'tools/android')
# Other projects' sources below src (Capstone, ncnn, the shader tools, zlib, the asset browser): 35 MB of
# headers for the PC's tools and the profiler, which no hook reads. Fable2/src/lua keeps its Lua.
NOT_BUNDLED = ('thirdparty', 'assetbrowser-sdk')
# Tracy for Fable 2's hooks, which name its macros with the profiler off (Fable2/src/hooks/CMakeLists.txt).
# The Android SDK package is built without Tracy and installs none of it, so what Tracy.hpp reads then
# comes from the SDK's source.
SDK_SOURCE = 'rexglue-net/rexglue-sdk'
TRACY = SDK_SOURCE + '/thirdparty/tracy'
TRACY_HEADERS = ('tracy/Tracy.hpp', 'common/TracyApi.h', 'common/TracyColor.hpp', 'common/TracySystem.hpp')


def sha(path: Path) -> str:
    """The SHA-256 of a file."""
    with path.open('rb') as handle:
        return hashlib.file_digest(handle, 'sha256').hexdigest()


def host_abi(repo: Path) -> int:
    """RefiiHostBridgeAbiVersion as host_exports.cpp returns it."""
    text = (repo / 'src/hostcore/src/host_exports.cpp').read_text(encoding='utf-8')
    match = re.search(r'RefiiHostBridgeAbiVersion\(void\)\s*\{\s*return\s+(\d+);', text)
    if not match:
        raise ValueError('RefiiHostBridgeAbiVersion not found in host_exports.cpp')
    return int(match.group(1))


def copy_headers(source: Path, target: Path, without: tuple[str, ...] = ()) -> None:
    """Overlays the public text headers under source, less the folders named in without; a private resource
    name stops the run."""
    for file in source.rglob('*'):
        if file.suffix.lower() in HEADER_SUFFIXES and file.is_file() and \
                not any(part in without for part in file.relative_to(source).parts):
            if private_resource(file.name):
                raise ValueError('Private header selected: ' + str(file))
            dest = target / file.relative_to(source)
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, dest)


def sdk_source(repo: Path, build: Path) -> Path:
    """The SDK source tree the build was configured with: this checkout's submodule unless it names another."""
    cache = build / 'CMakeCache.txt'
    if cache.is_file():
        match = re.search(r'(?m)^REFII_REXGLUE_SDK_SOURCE_DIR:[A-Z]+=(.+)$', cache.read_text(encoding='utf-8'))
        if match:
            return Path(match.group(1))
    return repo / SDK_SOURCE


def copy_tracy(sdk: Path, data: Path) -> None:
    """Tracy's headers as the hooks need them with the profiler off, and its licence."""
    tracy = sdk / 'thirdparty/tracy'
    for source, target in ((tracy / 'LICENSE', data / 'licenses/tracy/LICENSE'),
                           *((tracy / 'public' / name, data / TRACY / 'public' / name) for name in TRACY_HEADERS)):
        if not source.is_file():
            raise ValueError(f'The SDK source has no {source}; run: git submodule update --init --recursive {SDK_SOURCE}')
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)


def hook_includes(command: str, repo: Path, built_from: Path | None, build: Path) -> list[str]:
    """A hook's -I directories as bundle paths: the SDK package beside the build is sdk/, and a checkout
    directory keeps its path."""
    words = shlex.split(command)
    found = []
    for i, word in enumerate(words):
        if word in ('-I', '-isystem') and i + 1 < len(words):
            found.append(words[i + 1])
        elif word.startswith('-I') and len(word) > 2:
            found.append(word[2:])
    roots = ((build.parent / 'sdk', 'sdk'), (sdk_source(repo, build), SDK_SOURCE), (repo, ''), ((built_from or repo), ''))
    result = []
    for directory in found:
        path = Path(directory).resolve()
        if not path.is_dir():
            # CMake still names include directories the title split emptied; the compiler skips them too.
            continue
        if path.is_relative_to((build / 'android-generated').resolve()):
            # A build that also compiled a PC module (build-native.py --game-directory) gives the hooks
            # its private generated source; the phone generates its own, and none of it ships.
            continue
        for root, prefix in roots:
            if path.is_relative_to(root.resolve()):
                relative = path.relative_to(root.resolve()).as_posix()
                result.append(f'{prefix}/{relative}' if prefix else relative)
                break
        else:
            raise ValueError('Hook include outside this checkout and build: ' + directory)
    return result


def hook_titles(command: str) -> tuple[bool, bool]:
    """Whether a compile command is of Fable 2's hooks and of Fable 3's; the payload's shared sources are of both."""
    shared = 'refii_payload_core.dir' in command
    return shared or 'refii_hooks.dir' in command, shared or 'refiii_hooks.dir' in command


def bundled(include: str) -> bool:
    """Whether pack() puts the headers of an include directory (a bundle path) into the bundle."""
    path = PurePosixPath(include)
    if path.is_relative_to('src') and any(part in NOT_BUNDLED for part in path.parts):
        return False
    return path.is_relative_to('sdk/include') or include == TRACY + '/public' or \
        any(path.is_relative_to(root) for root in CHECKOUT_HEADERS)


def check_hook_includes(repo: Path, build: Path) -> None:
    """Stops when a configured build gives a hook an include directory the bundle does not carry. build-native.py
    asks before it compiles anything, so that a new directory is not first missed at the end of the build."""
    missing: dict[str, str] = {}
    for row in json.loads((build / 'compile_commands.json').read_text(encoding='utf-8')):
        if any(hook_titles(row.get('command', ''))):
            for include in hook_includes(row['command'], repo, None, build):
                if not bundled(include):
                    missing.setdefault(include, row['file'])
    if missing:
        raise ValueError('The phone compiler bundle does not carry these include directories of the hooks; '
                         'tools/android/pack-phone-bundle.py has to copy their headers, and their licence: ' +
                         ', '.join(f'{include} (for {Path(file).name})' for include, file in missing.items()))


def sdk_definitions(command: str) -> list[str]:
    """The definitions of a hook's compile that the SDK package gave it and its headers insist on."""
    return [word[2:] for word in shlex.split(command) if word.startswith('-DREX_PHYSICAL_OFFSET_IN_CODE=')]


def pack(repo: Path, native: Path, tools_from: Path, out: Path, built_from: Path | None = None) -> dict:
    """Writes the refreshed bundle to out (which must not exist) and returns its proof. built_from is the
    checkout the native build compiled, when not this one; its hook sources must match this checkout's."""
    if out.exists():
        raise ValueError('The bundle output must be a new directory: ' + str(out))
    for required in ('data/bundle.json', 'native', 'native-manifest.json'):
        if not (tools_from / required).exists():
            raise ValueError(f'{tools_from} is not a phone compiler bundle (no {required})')
    build = native / 'build'
    if not (native / 'native-manifest.json').is_file() or not (build / 'compile_commands.json').is_file():
        raise ValueError(f'{native} is not a build-native.py output (native-manifest.json, build/compile_commands.json)')

    shutil.copytree(tools_from / 'data', out / 'data')
    shutil.copytree(tools_from / 'native', out / 'native')
    data, tools = out / 'data', out / 'native'
    # The earlier bundle's checkout files go: a header the checkout has since moved would otherwise stay
    # on the include path ahead of its new copy.
    for relative in ('src', 'Fable2', 'Fable3', 'tools', 'rexglue-net', 'versions', 'sdk', 'sdk-generated'):
        if (data / relative).exists():
            shutil.rmtree(data / relative)
    for relative in CHECKOUT_HEADERS:
        if (repo / relative).is_dir():
            copy_headers(repo / relative, data / relative, NOT_BUNDLED if relative == 'src' else ())
    # The SDK as the build used it: one include folder with its own headers and those it installs of
    # others (SDL, simde, Dear ImGui).
    sdk_package = native / 'sdk'
    if not (sdk_package / 'include/rex/ppc/context.h').is_file():
        raise ValueError(f'{native} has no ReXGlue SDK package (sdk/include); build it with this build-native.py')
    copy_headers(sdk_package / 'include', data / 'sdk/include')
    copy_tracy(sdk_source(built_from or repo, build), data)

    # The payload hooks the phone compiles beside the generated game code, in the build's order, and the
    # payload's shared sources (refii_payload_core), which the module also needs. Fable 2's hooks
    # (refii_hooks) and Fable 3's (refiii_hooks) are separate lists, each with its own include
    # directories; the phone compiles the one for the title it installs.
    recipe = json.loads((data / 'bundle.json').read_text(encoding='utf-8'))
    commands = json.loads((build / 'compile_commands.json').read_text(encoding='utf-8'))
    hooks = []
    includes = []
    definitions = []
    fable3_hooks = []
    fable3_includes = []
    for row in commands:
        command = row.get('command', '')
        fable2, fable3 = hook_titles(command)
        if not (fable2 or fable3) or not row['file'].endswith('.cpp'):
            continue
        for include in hook_includes(row['command'], repo, built_from, build):
            if fable2 and include not in includes:
                includes.append(include)
            if fable3 and include not in fable3_includes:
                fable3_includes.append(include)
        for definition in sdk_definitions(command):
            if definition not in definitions:
                definitions.append(definition)
        source = Path(row['file']).resolve()
        relative = next((source.relative_to(root).as_posix() for root in (repo.resolve(), (built_from or repo).resolve())
                         if source.is_relative_to(root)), None)
        if relative is None or not (repo / relative).is_file():
            raise ValueError('Payload hook outside this checkout: ' + row['file'])
        if fable2:
            hooks.append(relative)
        if fable3:
            fable3_hooks.append(relative)
        (data / relative).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(repo / relative, data / relative)
    if not hooks:
        raise ValueError('No payload hook compile commands in ' + str(build / 'compile_commands.json'))
    if not any('refiii_hooks.dir' in row.get('command', '') for row in commands):
        raise ValueError('No Fable 3 hook compile commands (refiii_hooks) in ' + str(build / 'compile_commands.json'))
    # The Fable II frontend VM includes Lua's vendored implementation files in one TU.
    vm = repo / 'Fable2/src/vfs/src/hooks/mod_frontend_lua_vm.cpp'
    lua_source = repo / 'Fable2/src/lua/thirdparty/lua512/src'
    for line in vm.read_text(encoding='utf-8').splitlines():
        if line.startswith('#include "../../../lua/thirdparty/lua512/src/') and line.endswith('.c"'):
            dependency = lua_source / Path(line.split('"')[1]).name
            target = data / dependency.relative_to(repo)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(dependency, target)
    if len(definitions) != 1:
        raise ValueError('The hooks must agree on one REX_PHYSICAL_OFFSET_IN_CODE: ' + ', '.join(definitions or ['none']))
    recipe['Definitions'] = definitions
    recipe['Hooks'] = hooks
    recipe['Fable3Hooks'] = fable3_hooks
    # The hooks' include directories as this build compiled them, in its order: the earlier bundle's list
    # predates the title split's Fable2/src headers.
    missing = [include for include in includes + fable3_includes if not (data / include).is_dir()]
    if missing:
        raise ValueError('Hook include directories missing from the bundle: ' + ', '.join(missing))
    recipe['Includes'] = includes
    recipe['Fable3Includes'] = fable3_includes
    shutil.copyfile(repo / 'src/payload/src/payload_export.cpp', data / 'src/payload/src/payload_export.cpp')
    # The phone reads the version configs at versions/<version>; the checkout keeps them under Fable2/.
    versions = repo / 'Fable2' / 'versions' if (repo / 'Fable2' / 'versions').is_dir() else repo / 'versions'
    for version in ('Fable2', 'Fable2TU1'):
        for name in ('refii_manifest.toml', 'refii_config.toml'):
            (data / 'versions' / version).mkdir(parents=True, exist_ok=True)
            shutil.copyfile(versions / version / name, data / 'versions' / version / name)
    # Fable 3's, named for its key (refiii_*.toml), at versions/Fable3 and versions/Fable3TU3.
    for version in ('Fable3', 'Fable3TU3'):
        (data / 'versions' / version).mkdir(parents=True, exist_ok=True)
        for name in ('refiii_manifest.toml', 'refiii_config.toml'):
            shutil.copyfile(repo / 'Fable3' / 'versions' / version / name, data / 'versions' / version / name)

    # The runtime libraries from this build; the tools stay as they came.
    manifest = json.loads((native / 'native-manifest.json').read_text(encoding='utf-8'))
    for row in manifest['libraries']:
        shutil.copyfile(native / row['path'], tools / Path(row['path']).name)
    for name, expected in manifest['header_identity'].items():
        relative = name.replace('\\', '/')
        if sha(data / relative) != expected:
            raise ValueError('Runtime/header mismatch: ' + relative)
    for file in sorted(tools.iterdir()):
        info = inspect_elf(file.read_bytes())
        if info['soname'] != file.name or not info['load_alignment_16k'] or info['rpath']:
            raise ValueError('Tool ELF contract (SONAME, 16 KiB alignment, no RPATH): ' + file.name)
        if not any(Path(row['path']).name == file.name for row in manifest['libraries']):
            manifest['libraries'].append(dict(path='native/' + file.name, sha256=sha(file), bytes=file.stat().st_size,
                                              soname=info['soname'], needed=info['needed'], load_alignment=16384))
    (out / 'native-manifest.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')

    recipe['Files'] = {p.relative_to(data).as_posix(): sha(p) for p in sorted(data.rglob('*'))
                       if p.is_file() and p.name != 'bundle.json'}
    recipe['NativeFiles'] = {p.name: sha(p) for p in sorted(tools.iterdir())}
    (data / 'bundle.json').write_text(json.dumps(recipe, indent=2), encoding='utf-8')
    with zipfile.ZipFile(out / 'data.zip', 'w', zipfile.ZIP_DEFLATED) as archive:
        for file in sorted(data.rglob('*')):
            if file.is_file():
                archive.write(file, file.relative_to(data).as_posix())
    proof = dict(schema=1, data_sha256=sha(out / 'data.zip'), native_manifest_sha256=sha(out / 'native-manifest.json'),
                 data_files=len(recipe['Files']), hooks=len(hooks), private_module_excluded=True,
                 contains_game_files=False, host_abi=host_abi(repo), executable_tools_reused_from=str(tools_from))
    (out / 'bundle-proof.json').write_text(json.dumps(proof, indent=2), encoding='utf-8')
    return proof


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--native', type=Path, required=True, help='a build-native.py --output directory')
    parser.add_argument('--tools-from', type=Path, required=True, help='build-phone-tools.py output, or an earlier phone compiler bundle')
    parser.add_argument('--out', type=Path, required=True, help='a new directory for the bundle')
    parser.add_argument('--built-from', type=Path, help='the checkout --native was built from, if not this one')
    args = parser.parse_args()
    proof = pack(REPO, args.native.resolve(), args.tools_from.resolve(), args.out.resolve(), args.built_from)
    print(f"Phone compiler bundle: {args.out} ({proof['data_files']} files, {proof['hooks']} hooks, host ABI {proof['host_abi']})")
    return 0


if __name__ == '__main__':
    sys.exit(main())
