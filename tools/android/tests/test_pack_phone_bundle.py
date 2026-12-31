"""The phone compiler bundle's headers: a small checkout and build stand in for the real ones."""
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / 'tools/android'))
spec = importlib.util.spec_from_file_location('pack_phone_bundle', ROOT / 'tools/android/pack-phone-bundle.py')
packer = importlib.util.module_from_spec(spec)
spec.loader.exec_module(packer)

TRACY_PUBLIC = packer.TRACY + '/public'


def write(path: Path, text: str = '') -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding='utf-8')
    return path


class PackPhoneBundleTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        self.repo, self.native, self.tools = (self.root / name for name in ('repo', 'native', 'tools'))
        self.build = self.native / 'build'

        write(self.repo / 'src/hostcore/src/host_exports.cpp', 'int RefiiHostBridgeAbiVersion(void) { return 7; }')
        write(self.repo / 'src/runtime/include/core/bridge.h')
        write(self.repo / 'src/payload/src/payload_export.cpp')
        write(self.repo / 'src/payload/src/core/shared.cpp')
        write(self.repo / 'src/thirdparty/capstone/arch.inc')
        write(self.repo / 'src/assetbrowser/assetbrowser-sdk/browser.h')
        write(self.repo / 'tools/android/payload_abi_guard.h')
        write(self.repo / 'Fable2/src/hooks/two.cpp')
        write(self.repo / 'Fable2/src/lua/thirdparty/lua512/src/lua.h')
        write(self.repo / 'Fable2/src/lua/thirdparty/lua512/src/lapi.c')
        write(self.repo / 'Fable2/src/vfs/src/hooks/mod_frontend_lua_vm.cpp',
              '#include "../../../lua/thirdparty/lua512/src/lapi.c"\n')
        write(self.repo / 'Fable3/src/hooks/three.cpp')
        for title, key, versions in (('Fable2', 'refii', ('Fable2', 'Fable2TU1')), ('Fable3', 'refiii', ('Fable3', 'Fable3TU3'))):
            for version in versions:
                for name in ('manifest', 'config'):
                    write(self.repo / title / 'versions' / version / f'{key}_{name}.toml')
        tracy = self.repo / packer.TRACY
        write(tracy / 'LICENSE', 'Tracy licence')
        write(tracy / '.git', 'gitdir: elsewhere')
        write(tracy / 'public/client/TracyProfiler.hpp')
        for name in packer.TRACY_HEADERS:
            write(tracy / 'public' / name, name)

        write(self.native / 'sdk/include/rex/ppc/context.h')
        write(self.native / 'native-manifest.json', json.dumps(dict(libraries=[], header_identity={})))
        write(self.tools / 'data/bundle.json', '{}')
        write(self.tools / 'native-manifest.json', '{}')
        (self.tools / 'native').mkdir()
        self.commands()

    def commands(self, *more: Path):
        """The build's compile commands; Fable 2's hooks get the directories in more as well."""
        def row(target, file, *includes):
            flags = ' '.join(f'-I{path}' for path in includes)
            return dict(file=str(self.repo / file), command=f'clang++ -DREX_PHYSICAL_OFFSET_IN_CODE=1 {flags} '
                        f'-isystem {self.native}/sdk/include -o {target}.dir/x.o -c {self.repo / file}')
        runtime = self.repo / 'src/runtime/include'
        write(self.build / 'compile_commands.json', json.dumps([
            row('refii_payload_core', 'src/payload/src/core/shared.cpp', runtime),
            row('refii_hooks', 'Fable2/src/hooks/two.cpp', runtime, self.repo / TRACY_PUBLIC, *more),
            row('refiii_hooks', 'Fable3/src/hooks/three.cpp', runtime)]))

    def pack(self) -> tuple[dict, set[str]]:
        out = self.root / 'out'
        packer.pack(self.repo, self.native, self.tools, out)
        recipe = json.loads((out / 'data/bundle.json').read_text(encoding='utf-8'))
        return recipe, set(recipe['Files'])

    def test_tracy_goes_in_with_its_licence_and_nothing_else_of_it(self):
        packer.check_hook_includes(self.repo, self.build)
        recipe, files = self.pack()
        self.assertEqual(recipe['Includes'], ['src/runtime/include', 'sdk/include', TRACY_PUBLIC])
        self.assertEqual(recipe['Fable3Includes'], ['src/runtime/include', 'sdk/include'])
        self.assertEqual({name for name in files if 'tracy' in name.lower()},
                         {'licenses/tracy/LICENSE', *(f'{TRACY_PUBLIC}/{name}' for name in packer.TRACY_HEADERS)})
        self.assertFalse([name for name in files if '.git' in name])

    def test_the_sdk_source_the_build_names_is_the_one_read(self):
        other = self.root / 'sdk-source'
        shutil.move(self.repo / packer.SDK_SOURCE, other)
        write(self.build / 'CMakeCache.txt', f'REFII_REXGLUE_SDK_SOURCE_DIR:PATH={other}\n')
        text = (self.build / 'compile_commands.json').read_text(encoding='utf-8')
        write(self.build / 'compile_commands.json', text.replace(str(self.repo / packer.SDK_SOURCE), str(other)))
        packer.check_hook_includes(self.repo, self.build)
        recipe, _ = self.pack()
        self.assertIn(TRACY_PUBLIC, recipe['Includes'])

    def test_other_projects_sources_stay_out_but_the_games_lua(self):
        _, files = self.pack()
        self.assertFalse([name for name in files if name.startswith(('src/thirdparty', 'src/assetbrowser'))])
        self.assertIn('Fable2/src/lua/thirdparty/lua512/src/lua.h', files)
        self.assertIn('Fable2/src/lua/thirdparty/lua512/src/lapi.c', files)

    def test_an_include_directory_the_bundle_lacks_is_named_with_its_hook(self):
        for directory in (packer.SDK_SOURCE + '/thirdparty/new/include', 'src/thirdparty/capstone'):
            with self.subTest(directory):
                (self.repo / directory).mkdir(parents=True, exist_ok=True)
                self.commands(self.repo / directory)
                with self.assertRaisesRegex(ValueError, directory + r' \(for two\.cpp\)'):
                    packer.check_hook_includes(self.repo, self.build)

    def test_a_missing_tracy_source_says_what_to_run(self):
        (self.repo / packer.TRACY / 'LICENSE').unlink()
        with self.assertRaisesRegex(ValueError, 'git submodule update'):
            self.pack()

    @unittest.skipUnless(shutil.which('clang++') and (ROOT / packer.TRACY / 'LICENSE').is_file(),
                         'requires clang++ and the SDK submodule')
    def test_the_real_tracy_headers_are_complete_with_the_profiler_off(self):
        packer.copy_tracy(ROOT / packer.SDK_SOURCE, self.root / 'data')
        source = write(self.root / 'unit.cpp', '#include <tracy/Tracy.hpp>\nvoid Unit() { ZoneScopedN("unit"); TracyPlot("plot", int64_t(1)); }\n')
        subprocess.run(['clang++', '-std=c++20', '-fsyntax-only', '-I', self.root / 'data' / TRACY_PUBLIC, source], check=True)


if __name__ == '__main__':
    unittest.main()
