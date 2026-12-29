"""The source checkout can build a complete package without local-only files."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch
import zipfile

from support.dev_imports import package_lib, package_zip, stage_package
from legacy_runtime import LEGACY_RUNTIME_PATHS, check_legacy_runtime_coverage
from portable_release import (
    DESCRIPTOR, INNO_LANGUAGE, INNO_LOCK, INNO_SCRIPT, INNO_SOURCES, PLAYER_LAUNCHER, WEB_PLAYER, build_portable_release,
)

ROOT = Path(__file__).resolve().parents[1]
BUILDER = ROOT / 'dev-tools/build-package.py'
PACKAGER = ROOT / 'dev-tools/prepare-release.py'


class PackageBuild(unittest.TestCase):
    def test_license_index_matches_complete_package(self):
        spec = json.loads((ROOT / 'dev-tools/package-map.json').read_text(encoding='utf-8'))
        files = spec['files'] + spec['portable']['files']
        licenses = (ROOT / 'LICENSES.md').read_text(encoding='utf-8')
        notices, _, section = licenses.partition('## MITNC-1.0 适用文件')
        listed = re.findall(r'^- `([^`]+)`$', section.partition('\n## ')[0], re.MULTILINE)
        self.assertCountEqual(listed, [f['destination'] for f in files if f['component'] == 'author'])
        for item in files:
            if item['component'] == 'documentation-media':
                self.assertIn(f"`{item['destination']}`", notices)

    def test_legacy_runtime_baseline_matches_pinned_historical_paths(self):
        # These path-only fingerprints were derived independently from git
        # archive of the two accepted legacy receipts. The installation fixtures
        # also compare the paths with the actual archived historical files.
        expected = {
            '0.7.0': (84, '1980efc7552c156aca2b0f3a43446020658a4a098a2c83562ff9ad30e474467c'),
            '0.7.1': (97, 'bc4771881918d6199681fba479c9abcb359474ce875a5ccdeb4ce19e25cb9b3b'),
        }
        actual = {}
        for version, paths in LEGACY_RUNTIME_PATHS.items():
            data = ('\n'.join(sorted(paths)) + '\n').encode()
            actual[version] = (len(paths), hashlib.sha256(data).hexdigest())
        self.assertEqual(actual, expected)
        installer = (ROOT / 'src/installer/Core/LegacyInstallation.cs').read_text(encoding='utf-8')
        accepted = set(re.findall(r'\bversion\s*==\s*"([0-9.]+)"', installer))
        self.assertEqual(set(LEGACY_RUNTIME_PATHS), accepted)

    def test_source_build_rejects_retired_paths_before_writing(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            mapping = json.loads((ROOT / 'dev-tools/package-map.json').read_text(encoding='utf-8'))
            # A path shared by both versions is renamed and another introduced
            # in M5 is removed from the source map completely.
            common = 'config/scripts/modernz.lua'
            m5 = 'config/script-modules/online-tracks.lua'
            mapping['files'] = [item for item in mapping['files'] if item['destination'] != m5]
            for item in mapping['files']:
                if item['destination'] == common:
                    item['destination'] = common + '.example'
            spec = root / 'map.json'
            spec.write_text(json.dumps(mapping), encoding='utf-8')
            destination = root / 'package'
            for apply in (False, True):
                with self.subTest(apply=apply):
                    with self.assertRaisesRegex(ValueError, 'legacy add-on runtime coverage missing') as failure:
                        stage_package(ROOT, destination, spec, apply=apply)
                    self.assertIn(common + ' (0.7.0, 0.7.1)', str(failure.exception))
                    self.assertIn(m5 + ' (0.7.1)', str(failure.exception))
                    self.assertFalse(destination.exists())

    def test_legacy_runtime_paths_match_installer_selection(self):
        paths = set(LEGACY_RUNTIME_PATHS['0.7.1'])
        paths.remove('config/mpv.conf')
        check_legacy_runtime_coverage(ROOT, paths | {'config/MPV.CONF', 'config/future.lua'})
        # The WPF ZIP scan requires an exact config/ prefix and skips examples.
        for name in ('CONFIG/mpv.conf', 'config/mpv.conf.example'):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, r'config/mpv\.conf \(0\.7\.0, 0\.7\.1\)'):
                check_legacy_runtime_coverage(ROOT, paths | {name})
        original = 'config/scripts/bilibiliAssert/Danmu2Ass.py'
        renamed = 'config/scripts/bilibiliAssert/Danmu2Aß.py'
        paths = (paths | {'config/mpv.conf'}) - {original}
        with self.assertRaisesRegex(ValueError, re.escape(original)):
            check_legacy_runtime_coverage(ROOT, paths | {renamed})

    def test_old_manifest_can_still_be_zipped_without_current_source_coverage(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, spec, mapping = self.fixture(root, {
                'config/mpv.conf': b'volume=20\n',
                'LICENSE': b'fixture license',
                'LICENSES.md': b'# Licenses\n',
            })
            mapping['version'] = '0.7.0'
            spec.write_text(json.dumps(mapping), encoding='utf-8')
            destination, output = root / 'package', root / 'legacy.zip'
            stage_package(source, destination, spec, apply=True)
            self.assertEqual(package_zip(destination, output)['version'], '0.7.0')
            self.assertFalse(output.exists())
            self.assertEqual(package_zip(destination, output, apply=True)['version'], '0.7.0')
            self.assertTrue(output.is_file())

    def test_missing_menu_sources_and_stale_binary_are_rejected_before_writes(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            target = 'config/extensions/KitContextMenu/KitContextMenu.dll'
            source, spec, _ = self.fixture(root, {target: (ROOT / target).read_bytes()})
            destination = root / 'package'
            with self.assertRaisesRegex(ValueError, 'missing or linked extension source'):
                stage_package(source, destination, spec, apply=True)
            self.assertFalse(destination.exists())
            inputs = source / 'src/context-menu'
            inputs.mkdir(parents=True)
            for name in ('ContextMenu.csproj', 'ContextMenuExtension.cs', 'MenuPresentation.cs', 'MenuStyles.xaml'):
                (inputs / name).write_bytes((ROOT / 'src/context-menu' / name).read_bytes())
            stage_package(source, destination, spec)
            (inputs / 'MenuStyles.xaml').write_bytes(b'changed source')
            with self.assertRaisesRegex(ValueError, 'does not match its sources'):
                stage_package(source, destination, spec, apply=True)
            self.assertFalse(destination.exists())

    def test_danmaku_requires_matching_managed_native_and_source_inputs(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            managed = 'config/extensions/KitDanmaku/KitDanmaku.dll'
            native = 'config/extensions/KitDanmaku/KitDanmaku.Native.dll'
            source, spec, mapping = self.fixture(root, {name: (ROOT / name).read_bytes()
                                                       for name in (native, managed)})
            inputs = source / 'src/danmaku'
            inputs.mkdir(parents=True)
            for path in (ROOT / 'src/danmaku').iterdir():
                if path.suffix in ('.csproj', '.cs', '.cpp', '.h'):
                    (inputs / path.name).write_bytes(path.read_bytes())
            destination = root / 'package'
            stage_package(source, destination, spec)
            for missing, error in ((managed, 'requires the managed'), (native, 'matching native')):
                subset = [row for row in mapping['files'] if row['destination'] != missing]
                with self.assertRaisesRegex(ValueError, error):
                    package_lib.read_source_contents(source, dict(mapping, files=subset))
            (source / native).write_bytes(b'MZ another build')
            with self.assertRaisesRegex(ValueError, 'matching native'):
                stage_package(source, destination, spec, apply=True)
            (source / native).write_bytes((ROOT / native).read_bytes())
            (inputs / 'Timeline.h').write_bytes(b'changed timeline')
            with self.assertRaisesRegex(ValueError, 'does not match its sources'):
                stage_package(source, destination, spec, apply=True)
            self.assertFalse(destination.exists())

    def fixture(self, root, files=None):
        files = files or {
            'README.md': b'# Package\n\n[Guide](docs/guide.md#usage)\n',
            'docs/guide.md': b'# Guide\n\n## Usage\n\nRead the guide.\n',
            'LICENSE': b'Synthetic license fixture.\n',
            'LICENSES.md': b'# Licenses\n\nSynthetic test content.\n',
        }
        source = root / 'source'
        source.mkdir()
        for name, data in files.items():
            target = source / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
        mapping = {'schema': 1, 'version': 'test', 'files': [
            {'source': name, 'destination': name, 'component': 'author', 'origin': 'test'}
            for name in files
        ]}
        spec = root / 'map.json'
        spec.write_text(json.dumps(mapping), encoding='utf-8')
        return source, spec, mapping

    def write_manifest(self, source, entries, version='test'):
        (source / 'manifest.json').write_text(json.dumps({
            'schema': 1, 'version': version, 'status': 'generated-distribution',
            'files': entries,
        }), encoding='utf-8')

    def snapshot(self, directory):
        return {p.relative_to(directory).as_posix(): p.read_bytes()
                for p in directory.rglob('*') if p.is_file()}

    def link_directory(self, link, target):
        if os.name == 'nt':
            subprocess.run(['cmd.exe', '/d', '/c', 'mklink', '/j', str(link), str(target)],
                           check=True, capture_output=True)
        else:
            link.symlink_to(target, target_is_directory=True)

    def invoke(self, destination, *args, expected=0):
        result = subprocess.run([
            sys.executable, '-B', str(BUILDER), '--source', str(ROOT),
            '--destination', str(destination), '--map', str(ROOT / 'dev-tools/package-map.json'),
            *args,
        ], capture_output=True)
        self.assertEqual(result.returncode, expected, result.stderr.decode('utf-8', errors='replace'))
        return result

    def test_preview_apply_and_zip_exclude_development_content(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp) / 'package'
            preview = json.loads(self.invoke(directory).stdout)
            self.assertTrue(preview['dry_run'])
            self.assertFalse(directory.exists())
            self.invoke(directory, '--apply')
            manifest = json.loads((directory / 'manifest.json').read_text(encoding='utf-8'))
            names = {f['path'] for f in manifest['files']}
            spec = json.loads((ROOT / 'dev-tools/package-map.json').read_text(encoding='utf-8'))
            self.assertEqual(names, {f['destination'] for f in spec['files']})
            self.assertFalse(any(n.startswith(('tests/', 'dev-tools/', '.git/', '.notes/')) for n in names))
            self.assertNotIn(DESCRIPTOR, names)
            self.assertFalse(any(n.startswith('upstream/') for n in names))
            self.assertFalse(names & {'AGENTS.md', 'AGENTS.local.md', 'CONTRIBUTING.md', 'docs/roadmap.md'})
            for f in manifest['files']:
                self.assertEqual(hashlib.sha256((directory / f['path']).read_bytes()).hexdigest(), f['sha256'])
            output = Path(temp) / 'trial.zip'
            report = package_zip(directory, output)
            self.assertEqual(report['blockers'], [])
            self.assertFalse(output.exists())
            package_zip(directory, output, apply=True)
            with zipfile.ZipFile(output) as archive:
                self.assertIsNone(archive.testzip())
                self.assertEqual(set(archive.namelist()), {
                    'mpvnet-kit-' + manifest['version'] + '/' + n for n in names | {'manifest.json'}
                })

    def portable_fixture(self, root, *, components=False):
        source, _, mapping = self.fixture(root, {
            'Install.cmd': b'@echo off\r\n',
            'LICENSE': b'Test license\n',
            'LICENSES.md': b'# Licenses\n',
            'config/mpv.conf': b'volume=20\n',
        })
        upstream = root / 'fixture.zip'
        executable, core = b'fixture executable', b'fixture core'
        with zipfile.ZipFile(upstream, 'w') as archive:
            archive.writestr('mpvnet.exe', executable)
            archive.writestr('libmpv-2.dll', core)
        description = json.loads((ROOT / DESCRIPTOR).read_text(encoding='utf-8'))
        if not components:
            description.pop('components', None)
            description.pop('ffmpegSources', None)
        else:
            for item in [*description['components'].values(), *description['ffmpegSources']]:
                filename = item['path'].rsplit('/', 1)[-1]
                data = ('fixture attachment: ' + filename).encode()
                if item is description['components']['python']:
                    runtime = b'fixture web runtime'
                    with zipfile.ZipFile(root / filename, 'w') as archive:
                        archive.writestr('vcruntime140.dll', runtime)
                    data = (root / filename).read_bytes()
                    description['components']['handler']['runtimeSha256'] = hashlib.sha256(runtime).hexdigest()
                else:
                    (root / filename).write_bytes(data)
                item['sha256'] = hashlib.sha256(data).hexdigest()
        resolver = root / 'yt-dlp.exe'
        resolver.write_bytes(b'fixture resolver')
        description['resolver']['sha256'] = hashlib.sha256(resolver.read_bytes()).hexdigest()
        description['archive']['sha256'] = hashlib.sha256(upstream.read_bytes()).hexdigest()
        description['runtime']['executableSha256'] = hashlib.sha256(executable).hexdigest()
        description['runtime']['coreSha256'] = hashlib.sha256(core).hexdigest()
        portable = json.loads((ROOT / 'dev-tools/package-map.json').read_text(encoding='utf-8'))['portable']
        if not components:
            portable['files'] = [item for item in portable['files'] if item['destination'] not in (WEB_PLAYER, PLAYER_LAUNCHER)]
        for item in portable['files']:
            name = item['source']
            path = source / name
            path.parent.mkdir(parents=True, exist_ok=True)
            if name == DESCRIPTOR:
                path.write_text(json.dumps(description), encoding='utf-8')
            else:
                path.write_bytes((ROOT / name).read_bytes())
        spec = source / 'dev-tools/package-map.json'
        spec.parent.mkdir(parents=True, exist_ok=True)
        spec.write_text(json.dumps({**mapping, 'portable': portable}), encoding='utf-8')
        return source, upstream, description

    def test_full_package_checks_legacy_source_contract_before_writes(self):
        markers = ('dev-tools/legacy_runtime.py', 'src/installer/Core/LegacyInstallation.cs')
        for marker in markers:
            with self.subTest(marker=marker), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, upstream, _ = self.portable_fixture(root)
                path = source / marker
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(b'legacy runtime source marker')
                if marker.endswith('.cs'):
                    (source / 'dev-tools/build-package.py').write_bytes(b'source builder fixture')
                destination, output = root / 'package', root / 'offline.zip'
                for apply in (False, True):
                    with self.subTest(apply=apply):
                        with self.assertRaisesRegex(ValueError, 'legacy add-on runtime coverage missing') as failure:
                            build_portable_release(source, upstream, destination, output, apply=apply)
                        self.assertIn('config/scripts/modernz.lua (0.7.0, 0.7.1)', str(failure.exception))
                        self.assertIn('config/script-modules/online-tracks.lua (0.7.1)', str(failure.exception))
                        self.assertFalse(destination.exists())
                        self.assertFalse(output.exists())
                        self.assertFalse(Path(str(output) + '.sha256').exists())

    def test_offline_candidate_preserves_official_archive_and_uses_zip_root(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, description = self.portable_fixture(root)
            destination, output = root / 'package', root / 'offline.zip'
            preview = build_portable_release(source, upstream, destination, output)
            self.assertTrue(preview['dry_run'])
            self.assertFalse(destination.exists())
            self.assertFalse(output.exists())
            applied = build_portable_release(source, upstream, destination, output, apply=True)
            self.assertEqual({**preview, 'dry_run': False, 'zip_sha256': applied['zip_sha256']}, applied)
            archive_path = description['archive']['path']
            manifest = json.loads((destination / 'manifest.json').read_bytes())
            self.assertRegex(manifest['version'], r'\A[0-9]+\.[0-9]+\.[0-9]+\Z')
            self.assertEqual(manifest['version'], applied['version'])
            entries = {entry['path']: entry['sha256'] for entry in manifest['files']}
            self.assertEqual(entries.keys(), self.snapshot(destination).keys() - {'manifest.json'})
            self.assertEqual(entries['upstream/yt-dlp.exe'], description['resolver']['sha256'])
            self.assertEqual((destination / 'upstream/yt-dlp.exe').read_bytes(), (root / 'yt-dlp.exe').read_bytes())
            self.assertEqual(entries[archive_path], description['archive']['sha256'])
            self.assertEqual((destination / archive_path).read_bytes(), upstream.read_bytes())
            self.assertEqual((root / 'offline.zip.sha256').read_text(encoding='utf-8'),
                             applied['zip_sha256'] + '  offline.zip\n')
            with zipfile.ZipFile(output) as archive:
                self.assertIn('Install.cmd', archive.namelist())
                self.assertEqual({name: archive.read(name) for name in archive.namelist()}, self.snapshot(destination))
            second = build_portable_release(source, upstream, root / 'another-package', root / 'another.zip',
                                            apply=True)
            self.assertEqual(applied['zip_sha256'], second['zip_sha256'])
            self.assertEqual(output.read_bytes(), (root / 'another.zip').read_bytes())

    def test_offline_candidate_pins_all_optional_attachments_and_sources(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, description = self.portable_fixture(root, components=True)
            destination, output = root / 'package', root / 'offline.zip'
            verify = Mock()
            verify_launcher = Mock()
            with patch.dict(sys.modules, web_player_build=SimpleNamespace(verify=verify),
                            player_launch_build=SimpleNamespace(verify=verify_launcher)):
                build_portable_release(source, upstream, destination, output, apply=True)
                verify.assert_called_once_with(source, (destination / WEB_PLAYER).read_bytes(),
                                               description['runtime']['executableSha256'])
                verify_launcher.assert_called_once_with(source, (destination / PLAYER_LAUNCHER).read_bytes(),
                                                        description['runtime']['executableSha256'])
                manifest = json.loads((destination / 'manifest.json').read_bytes())
                entries = {item['path']: item['sha256'] for item in manifest['files']}
                attachments = [*description['components'].values(), *description['ffmpegSources']]
                for item in attachments:
                    placed = destination / item['path']
                    self.assertEqual(placed.read_bytes(), (root / placed.name).read_bytes())
                    self.assertEqual(entries[item['path']], item['sha256'])
                invalid = root / Path(description['components']['deno']['path']).name
                invalid.write_bytes(b'wrong runtime')
                with self.assertRaisesRegex(ValueError, 'offline attachment SHA256 mismatch: deno'):
                    build_portable_release(source, upstream, root / 'unused', root / 'invalid.zip', apply=True)
                self.assertFalse((root / 'unused').exists())

    def test_offline_candidate_rejects_changed_archive_and_mismatched_runtime_digest(self):
        for change in ('archive', 'runtime'):
            with self.subTest(change=change), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, upstream, description = self.portable_fixture(root)
                if change == 'archive':
                    upstream.write_bytes(upstream.read_bytes() + b'changed')
                else:
                    description['runtime']['coreSha256'] = '0' * 64
                    (source / DESCRIPTOR).write_text(json.dumps(description), encoding='utf-8')
                destination, output = root / 'package', root / 'offline.zip'
                before = self.snapshot(root)
                with self.assertRaisesRegex(ValueError, 'upstream ' + change + ' SHA256 mismatch'):
                    build_portable_release(source, upstream, destination, output, apply=True)
                self.assertEqual(before, self.snapshot(root))
                self.assertFalse(destination.exists())

    def test_offline_candidate_requires_the_pinned_resolver(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, _ = self.portable_fixture(root)
            resolver = root / 'yt-dlp.exe'
            resolver.unlink()
            for message in ('supply the official yt-dlp', 'yt-dlp SHA256 mismatch'):
                with self.assertRaisesRegex(ValueError, message):
                    build_portable_release(source, upstream, root / 'package', root / 'offline.zip', apply=True)
                self.assertFalse((root / 'package').exists())
                resolver.write_bytes(b'wrong version')

    def inno_fixture(self, root, source):
        compiler = root / '外部 compiler' / 'ISCC.exe'
        compiler.parent.mkdir()
        binaries = {'ISCC.exe': b'fixture compiler', 'Setup.e32': b'fixture installer template'}
        for name, data in binaries.items():
            (compiler.parent / name).write_bytes(data)
        script, language = source / INNO_SCRIPT, source / INNO_LANGUAGE
        script.parent.mkdir(parents=True)
        script.write_bytes(b'[Setup]\nAppName=Fixture\n')
        for name in INNO_SOURCES[1:]:
            (source / name).write_bytes(b'// Fixture include\n')
        language.parent.mkdir()
        language.write_bytes((ROOT / INNO_LANGUAGE).read_bytes())
        lock = {'schema': 1, 'version': '6.7.4',
                'files': {name: hashlib.sha256(data).hexdigest() for name, data in binaries.items()},
                'language': {'sha256': hashlib.sha256(language.read_bytes()).hexdigest()}}
        (source / INNO_LOCK).write_text(json.dumps(lock), encoding='utf-8')
        return compiler

    def test_exe_preview_checks_inno_sources_without_creating_outputs(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, _ = self.portable_fixture(root)
            destination, output = root / 'package', root / 'installer.exe'
            with self.assertRaisesRegex(ValueError, 'missing or linked Inno Setup script source'):
                build_portable_release(source, upstream, destination, output, backend='inno')
            compiler = self.inno_fixture(root, source)
            before = self.snapshot(root)
            report = build_portable_release(source, upstream, destination, output, backend='inno', iscc=compiler)
            self.assertTrue(report['dry_run'])
            self.assertEqual(report['installer_backend'], 'inno-setup')
            self.assertEqual(report['inno_version'], '6.7.4')
            self.assertEqual(self.snapshot(root), before)

    def test_inno_requires_its_pinned_compiler_and_template_on_apply(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, _ = self.portable_fixture(root)
            compiler = self.inno_fixture(root, source)
            destination, output = root / 'package', root / 'installer.exe'
            with self.assertRaisesRegex(ValueError, 'requires --iscc'):
                build_portable_release(source, upstream, destination, output, backend='inno', apply=True)
            (compiler.parent / 'Setup.e32').write_bytes(b'modified template')
            with self.assertRaisesRegex(ValueError, 'SHA256 mismatch: Setup.e32'):
                build_portable_release(source, upstream, destination, output, backend='inno', iscc=compiler, apply=True)
            (source / INNO_LANGUAGE).write_bytes(b'modified translation')
            with self.assertRaisesRegex(ValueError, 'Chinese language SHA256 mismatch'):
                build_portable_release(source, upstream, destination, output, backend='inno', apply=True)
            self.assertFalse(destination.exists())
            self.assertFalse(output.exists())

    def test_inno_build_stages_the_same_payload_and_preserves_outputs_on_failure(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, upstream, _ = self.portable_fixture(root)
            compiler = self.inno_fixture(root, source)
            destination, output = root / 'package', root / 'test installer.exe'
            staged = {}

            def compile_installer(args, **options):
                definitions = dict(arg[2:].split('=', 1) for arg in args[2:])
                self.assertEqual(Path(args[0]).read_bytes(), compiler.read_bytes())
                self.assertNotEqual(Path(args[0]), compiler)
                for name in INNO_SOURCES:
                    self.assertEqual((Path(args[1]).parent / Path(name).name).read_bytes(),
                                     (source / name).read_bytes())
                self.assertEqual(Path(definitions['ChineseLanguageFile']).read_bytes(),
                                 (source / INNO_LANGUAGE).read_bytes())
                self.assertEqual(definitions['OutputName'], output.stem)
                stage = Path(definitions['PackageDir'])
                staged.update(self.snapshot(stage))
                manifest = json.loads(staged['manifest.json'])
                self.assertEqual(definitions['KitVersion'], manifest['version'])
                payload = Path(definitions['PayloadFile'])
                self.assertEqual(definitions['PayloadSha256'], hashlib.sha256(payload.read_bytes()).hexdigest())
                with zipfile.ZipFile(payload) as archive:
                    self.assertEqual({name: archive.read(name) for name in archive.namelist()}, staged)
                path = Path(definitions['OutputDirectory']) / output.name
                path.write_bytes(b'MZfixture')
                return SimpleNamespace(returncode=0, stdout='')

            with patch('portable_release.subprocess.run', return_value=SimpleNamespace(returncode=2, stdout='broken script')):
                with self.assertRaisesRegex(ValueError, 'broken script'):
                    build_portable_release(source, upstream, destination, output, backend='inno', iscc=compiler, apply=True)
                self.assertFalse(destination.exists())
                self.assertFalse(output.exists())
            with patch('portable_release.subprocess.run', side_effect=compile_installer):
                report = build_portable_release(source, upstream, destination, output, backend='inno', iscc=compiler, apply=True)
            self.assertEqual(self.snapshot(destination), staged)
            self.assertEqual(output.read_bytes(), b'MZfixture')
            self.assertEqual(report['exe_sha256'], hashlib.sha256(output.read_bytes()).hexdigest())
            self.assertEqual(output.with_suffix('.exe.sha256').read_text(encoding='utf-8'),
                             report['exe_sha256'] + '  ' + output.name + '\n')

    def test_offline_candidate_requires_all_outputs_to_be_new_and_separate(self):
        for occupied in ('destination', 'zip', 'sidecar', 'nested'):
            with self.subTest(occupied=occupied), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, upstream, _ = self.portable_fixture(root)
                destination, output = root / 'package', root / 'offline.zip'
                if occupied == 'destination':
                    destination.mkdir()
                    (destination / 'keep.txt').write_bytes(b'preserve this directory')
                elif occupied == 'nested':
                    output = destination / output.name
                else:
                    path = output if occupied == 'zip' else root / 'offline.zip.sha256'
                    path.write_bytes(b'preserve this file')
                before = self.snapshot(root)
                with self.assertRaisesRegex(ValueError, 'must be separate' if occupied == 'nested' else 'already exists'):
                    build_portable_release(source, upstream, destination, output, apply=True)
                self.assertEqual(before, self.snapshot(root))

    def test_paths_are_canonicalized_before_isolation_checks(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            source, spec, _ = self.fixture(root)
            (root / 'detour').mkdir()
            alias = root / 'detour' / '..'
            original = self.snapshot(source)
            for source_path, destination in ((source, alias / 'source' / 'nested'),
                                             (alias / 'source', source / 'nested'),
                                             (source, alias)):
                with self.subTest(source=source_path, destination=destination):
                    with self.assertRaisesRegex(ValueError, 'must be separate trees'):
                        stage_package(source_path, destination, spec, apply=True)
            self.assertEqual(original, self.snapshot(source))
            destination = root / 'package'
            stage_package(alias / 'source', alias / 'package', spec, apply=True)
            with self.assertRaisesRegex(ValueError, 'output must be outside'):
                package_zip(destination, alias / 'package' / 'trial.zip', apply=True)
            self.assertFalse((destination / 'trial.zip').exists())
            outside = root / 'trial.zip'
            self.assertEqual(package_zip(destination, alias / 'trial.zip', apply=True)['output'], str(outside))
            self.assertTrue(outside.is_file())

    def test_stage_and_zip_refuse_reparse_points_in_the_original_chain_and_entries(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            source, spec, mapping = self.fixture(root)
            linked_target = root / 'linked-target'
            linked_target.mkdir()
            (linked_target / 'data.txt').write_bytes(b'outside data')
            link = root / 'link'
            self.link_directory(link, linked_target)
            alias = link / '..'
            destination, output = root / 'package', root / 'trial.zip'
            with self.assertRaisesRegex(ValueError, 'link or reparse point'):
                stage_package(source, alias / 'package', spec, apply=True)
            self.assertFalse(destination.exists())
            stage_package(source, destination, spec, apply=True)
            for zip_source, zip_output in ((alias / 'package', output), (destination, alias / 'trial.zip')):
                with self.subTest(source=zip_source, output=zip_output):
                    with self.assertRaisesRegex(ValueError, 'link or reparse point'):
                        package_zip(zip_source, zip_output, apply=True)

            self.link_directory(source / 'linked', linked_target)
            mapping['files'].append({'source': 'linked/data.txt', 'destination': 'data.txt',
                                     'component': 'author', 'origin': 'test'})
            spec.write_text(json.dumps(mapping), encoding='utf-8')
            before = self.snapshot(destination)
            with self.assertRaisesRegex(ValueError, 'link or reparse point'):
                stage_package(source, destination, spec, apply=True)
            self.assertEqual(before, self.snapshot(destination))
            self.write_manifest(source, [{'path': 'linked/data.txt', 'sha256': hashlib.sha256(b'outside data').hexdigest()}])
            with self.assertRaisesRegex(ValueError, 'link or reparse point'):
                package_zip(source, output, apply=True)
            self.assertFalse(output.exists())
            self.assertFalse((root / 'trial.zip.sha256').exists())

    def test_windows_device_paths_cannot_alias_another_root(self):
        if os.name != 'nt':
            return
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            source, spec, _ = self.fixture(root)
            destination = root / 'package'
            alias = Path('\\\\?\\' + str(source))
            with self.assertRaisesRegex(ValueError, 'device paths are not supported'):
                stage_package(source, alias / 'nested', spec, apply=True)
            self.assertFalse((source / 'nested').exists())
            stage_package(source, destination, spec, apply=True)
            alias = Path('\\\\?\\' + str(destination))
            with self.assertRaisesRegex(ValueError, 'device paths are not supported'):
                package_zip(destination, alias / 'trial.zip', apply=True)
            self.assertFalse((destination / 'trial.zip').exists())

    def test_modified_package_is_preserved_and_git_checkout_is_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp) / 'package'
            self.invoke(directory, '--apply')
            target = directory / 'README.md'
            target.write_bytes(b'External edit. Preserve this file.')
            before = {str(p.relative_to(directory)): p.read_bytes() for p in directory.rglob('*') if p.is_file()}
            self.invoke(directory, '--apply', expected=1)
            self.assertEqual(before, {str(p.relative_to(directory)): p.read_bytes() for p in directory.rglob('*') if p.is_file()})
            checkout = Path(temp) / 'checkout'
            (checkout / '.git').mkdir(parents=True)
            self.invoke(checkout, '--apply', expected=1)
            self.assertEqual(list(checkout.iterdir()), [checkout / '.git'])

    def test_library_defaults_and_repeated_apply_preserve_package_bytes(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, spec, _ = self.fixture(root)
            destination, output = root / 'package', root / 'trial.zip'
            preview = stage_package(source, destination, spec)
            self.assertTrue(preview['dry_run'])
            self.assertFalse(destination.exists())
            applied = stage_package(source, destination, spec, apply=True)
            self.assertEqual(applied, {**preview, 'dry_run': False})
            before = self.snapshot(destination)
            self.assertEqual(stage_package(source, destination, spec, apply=True), applied)
            self.assertEqual(before, self.snapshot(destination))
            zip_preview = package_zip(destination, output)
            self.assertTrue(zip_preview['dry_run'])
            self.assertEqual(zip_preview['blockers'], [])
            self.assertFalse(output.exists())
            self.assertFalse(Path(str(output) + '.sha256').exists())
            zip_applied = package_zip(destination, output, apply=True)
            self.assertEqual(zip_applied, {**zip_preview, 'dry_run': False, 'result': 'created-or-identical'})
            original = output.read_bytes()
            package_zip(destination, output, apply=True)
            self.assertEqual(original, output.read_bytes())
            self.assertEqual(hashlib.sha256(original).hexdigest(), zip_applied['zip_sha256'])
            self.assertEqual(Path(str(output) + '.sha256').read_bytes(),
                             (zip_applied['zip_sha256'] + '  trial.zip\n').encode())
            with zipfile.ZipFile(output) as archive:
                self.assertEqual({name[len('mpvnet-kit-test/'):]: archive.read(name)
                                  for name in archive.namelist()}, before)

    def test_invalid_versions_are_rejected_before_stage_or_zip_write(self):
        for version in (None, '', '../bad', 'v 1', '1/2', '1:2'):
            with self.subTest(version=version), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, mapping = self.fixture(root)
                mapping['version'] = version
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                self.write_manifest(source, [], version)
                with self.assertRaisesRegex(ValueError, 'invalid export map schema/version'):
                    stage_package(source, root / 'package', spec, apply=True)
                with self.assertRaisesRegex(ValueError, 'invalid manifest schema/version'):
                    package_zip(source, root / 'trial.zip', apply=True)
                self.assertFalse((root / 'package').exists())
                self.assertFalse((root / 'trial.zip').exists())

    def test_invalid_package_paths_are_rejected_before_stage_or_zip_write(self):
        cases = [
            ('.', 'unsafe relative path'),
            ('../outside.txt', 'unsafe relative path'),
            ('config/NUL.txt', 'nonportable Windows path'),
            ('config/trailing.', 'nonportable Windows path'),
            ('config/trailing ', 'nonportable Windows path'),
            ('config/bad?.txt', 'nonportable Windows path'),
            ('MANIFEST.JSON', 'reserved manifest entry'),
            ('manifest.json/entry', 'reserved manifest entry'),
            ('.GIT/config', 'reserved manifest entry'),
            ('config/script-opts/MPVNET-LOCAL.CONF', 'private or state file'),
            ('config/.mpvnet-kit-install.json', 'private or state file'),
            ('config/.MPVNET-KIT-OPERATION.JSON', 'private or state file'),
            ('config/.MPVNET-KIT-UPDATE.JSON', 'private or state file'),
            ('config/local.conf', 'private or state runtime path'),
            ('config/watch_later/file', 'private or state runtime path'),
            ('config/watch_history.jsonl', 'private or state runtime path'),
            ('CONFIG/WATCH_HISTORY.JSONL', 'private or state runtime path'),
            ('CONFIG/SETTINGS.XML', 'private or state runtime path'),
            ('CONFIG/WATCH_LATER/file', 'private or state runtime path'),
            ('CONFIG/CACHE/shader_0123456789abcdef', 'private or state runtime path'),
            ('watch_history.jsonl', 'private or state runtime path'),
        ]
        for name, error in cases:
            with self.subTest(name=name), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, mapping = self.fixture(root, {'file.txt': b'fixture'})
                mapping['files'][0]['destination'] = name
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                self.write_manifest(source, [{'path': name, 'sha256': '0' * 64}])
                with self.assertRaisesRegex(ValueError, error):
                    stage_package(source, root / 'package', spec, apply=True)
                with self.assertRaisesRegex(ValueError, error):
                    package_zip(source, root / 'trial.zip', apply=True)
                self.assertFalse((root / 'package').exists())
                self.assertFalse((root / 'trial.zip').exists())

    def test_private_and_state_files_cannot_be_exported_under_another_name(self):
        names = (
            'script-opts/mpvnet-local.conf', '.mpvnet-kit-operation.json', '.mpvnet-kit-update.json',
            'watch_history.jsonl', 'config/WATCH_HISTORY.JSONL', 'CONFIG/SETTINGS.XML',
            'config/watch_later/0123456789ABCDEF0123456789ABCDEF', 'CONFIG/cache/shader_0123456789abcdef',
            'watch_later/file', 'cache/file',
        )
        for name in names:
            with self.subTest(name=name), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, mapping = self.fixture(root, {name: b'private fixture'})
                mapping['files'][0]['destination'] = 'config/renamed.conf'
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                with self.assertRaisesRegex(ValueError, 'private or state (file|runtime path)'):
                    stage_package(source, root / 'package', spec, apply=True)
                mapping['files'][0]['source'] += '.'
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                with self.assertRaisesRegex(ValueError, 'nonportable Windows path'):
                    stage_package(source, root / 'package', spec, apply=True)
                self.assertFalse((root / 'package').exists())

    def test_export_keeps_examples_and_non_runtime_names(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            files = {
                'config/script-opts/mpvnet-local.conf.example': b'fixture example',
                'config/watch_history.jsonl.example': b'fixture example',
                'config/watch_later/README.example': b'fixture example',
                'config/script-modules/history-data.lua': b'fixture Lua',
                'docs/watch_history.jsonl': b'fixture documentation data',
                'docs/cache/example.txt': b'fixture documentation data',
                'LICENSE': b'fixture license',
                'LICENSES.md': b'# Licenses\n',
            }
            source, spec, _ = self.fixture(root, files)
            destination, output = root / 'package', root / 'trial.zip'
            stage_package(source, destination, spec, apply=True)
            self.assertEqual(package_zip(destination, output, apply=True)['blockers'], [])
            self.assertEqual(self.snapshot(destination).keys() - {'manifest.json'}, files.keys())

    def test_upgrade_notice_limit_applies_to_bytes_in_stage_and_zip(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            notice = 'docs/upgrade-notice.txt'
            maximum = ('升' * 1365).encode('utf-8') + b'\n'
            files = {notice: maximum, 'LICENSE': b'Test license', 'LICENSES.md': b'# Licenses'}
            source, spec, _ = self.fixture(root, files)
            destination, output = root / 'package', root / 'trial.zip'
            stage_package(source, destination, spec, apply=True)
            self.assertEqual((destination / notice).read_bytes(), maximum)
            self.assertEqual(package_zip(destination, output)['blockers'], [])
            before = self.snapshot(destination)

            files[notice] += b'!'
            (source / notice).write_bytes(files[notice])
            with self.assertRaisesRegex(ValueError, 'upgrade notice exceeds 4096 bytes'):
                stage_package(source, destination, spec, apply=True)
            self.assertEqual(before, self.snapshot(destination))
            self.write_manifest(source, [{'path': name, 'sha256': hashlib.sha256(data).hexdigest()}
                                         for name, data in files.items()])
            with self.assertRaisesRegex(ValueError, 'upgrade notice exceeds 4096 bytes'):
                package_zip(source, output, apply=True)
            self.assertFalse(output.exists())
            self.assertFalse((root / 'trial.zip.sha256').exists())

    def test_file_and_directory_cannot_share_a_package_path(self):
        for targets in (('docs', 'docs/guide.md'), ('docs/guide.md', 'docs')):
            with self.subTest(targets=targets), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, mapping = self.fixture(root, {'one': b'one', 'two': b'two'})
                for entry, name in zip(mapping['files'], targets):
                    entry['destination'] = name
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                destination = root / 'package'
                for apply in (False, True):
                    with self.assertRaisesRegex(ValueError, 'file/directory collision'):
                        stage_package(source, destination, spec, apply=apply)
                    self.assertFalse(destination.exists())

    def test_directory_case_collisions_are_rejected_by_both_operations(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, spec, mapping = self.fixture(root, {'Dir/one.txt': b'one', 'two.txt': b'two'})
            mapping['files'][1]['destination'] = 'dir/two.txt'
            spec.write_text(json.dumps(mapping), encoding='utf-8')
            self.write_manifest(source, [
                {'path': 'Dir/one.txt', 'sha256': hashlib.sha256(b'one').hexdigest()},
                {'path': 'dir/two.txt', 'sha256': hashlib.sha256(b'two').hexdigest()},
            ])
            with self.assertRaisesRegex(ValueError, 'case-insensitive path collision'):
                stage_package(source, root / 'package', spec, apply=True)
            with self.assertRaisesRegex(ValueError, 'case-insensitive path collision'):
                package_zip(source, root / 'trial.zip', apply=True)
            self.assertFalse((root / 'package').exists())
            self.assertFalse((root / 'trial.zip').exists())

    def test_all_existing_link_forms_are_checked_before_either_write(self):
        cases = [
            ('[Missing](missing.md)', 'missing local Markdown link'),
            ('[Missing][target]\n\n[target]: missing.md', 'missing local Markdown link'),
            ('<img src="missing.png">', 'missing local Markdown link'),
            ('[Missing](README.md#absent)', 'missing local Markdown heading'),
            ('<a href="README.md#absent">Missing</a>', 'missing local Markdown heading'),
            ('[External](//example.invalid/path)', 'nonportable Markdown link'),
        ]
        for link, error in cases:
            with self.subTest(link=link), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                data = ('# Package\n\n' + link + '\n').encode()
                source, spec, _ = self.fixture(root, {'README.md': data})
                self.write_manifest(source, [{'path': 'README.md', 'sha256': hashlib.sha256(data).hexdigest()}])
                with self.assertRaisesRegex(ValueError, error):
                    stage_package(source, root / 'package', spec, apply=True)
                with self.assertRaisesRegex(ValueError, error):
                    package_zip(source, root / 'trial.zip', apply=True)
                self.assertFalse((root / 'package').exists())
                self.assertFalse((root / 'trial.zip').exists())

    def test_valid_reference_html_and_encoded_heading_links_are_accepted(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            readme = ('# Package\n\n[Inline](<docs/guide.md#usage> "Guide")\n'
                      '[Reference][guide]\n\n[guide]: docs/guide.md#usage\n'
                      '<a href="docs/guide.md#%E4%BD%BF%E7%94%A8">Guide</a>\n'
                      '[External](https://example.invalid/)\n').encode()
            source, spec, _ = self.fixture(root, {
                'README.MD': readme,
                'docs/guide.md': '# Guide\n\n## Usage\n\n## 使用\n'.encode(),
                'LICENSE': b'Test license.\n', 'LICENSES.md': b'# Licenses\n',
            })
            stage_package(source, root / 'package', spec, apply=True)
            self.assertEqual(package_zip(root / 'package', root / 'trial.zip')['blockers'], [])

    def test_public_license_origin_can_contain_a_crate_named_home(self):
        package_lib._inspect_contents({'NOTICE': b'https://static.crates.io/crates/home/home-0.5.9.crate'})
        with self.assertRaisesRegex(ValueError, 'private environment reference'):
            package_lib._inspect_contents({'NOTICE': b'cache=/home/example/cache'})

    def test_private_text_is_rejected_by_both_operations(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            data = b'fixture=C:/Users/SyntheticUser/private.txt\n'
            source, spec, _ = self.fixture(root, {'settings.conf': data})
            self.write_manifest(source, [{'path': 'settings.conf', 'sha256': hashlib.sha256(data).hexdigest()}])
            with self.assertRaisesRegex(ValueError, 'private environment reference'):
                stage_package(source, root / 'package', spec, apply=True)
            with self.assertRaisesRegex(ValueError, 'private environment reference'):
                package_zip(source, root / 'trial.zip', apply=True)
            self.assertFalse((root / 'package').exists())
            self.assertFalse((root / 'trial.zip').exists())

    def test_unknown_collision_and_retired_managed_file_preserve_destination(self):
        for change in ('collision', 'retired'):
            with self.subTest(change=change), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, mapping = self.fixture(root)
                destination = root / 'package'
                stage_package(source, destination, spec, apply=True)
                if change == 'collision':
                    (source / 'new.txt').write_bytes(b'new managed data')
                    (destination / 'new.txt').write_bytes(b'unknown data to preserve')
                    mapping['files'].append({'source': 'new.txt', 'destination': 'new.txt',
                                             'component': 'author', 'origin': 'test'})
                    error = 'unknown destination collision'
                else:
                    mapping['files'] = [entry for entry in mapping['files'] if entry['source'] != 'LICENSE']
                    error = 'old managed files removed'
                spec.write_text(json.dumps(mapping), encoding='utf-8')
                before = self.snapshot(destination)
                with self.assertRaisesRegex(ValueError, error):
                    stage_package(source, destination, spec, apply=True)
                self.assertEqual(before, self.snapshot(destination))

    def test_zip_rejects_modified_input_and_different_existing_outputs(self):
        for change in ('source', 'zip', 'sidecar'):
            with self.subTest(change=change), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                source, spec, _ = self.fixture(root)
                destination, output = root / 'package', root / 'trial.zip'
                stage_package(source, destination, spec, apply=True)
                if change == 'source':
                    (destination / 'LICENSE').write_bytes(b'changed externally')
                    error = 'SHA256 mismatch'
                else:
                    target = output if change == 'zip' else Path(str(output) + '.sha256')
                    target.write_bytes(b'existing output to preserve')
                    error = 'existing output differs'
                before = self.snapshot(root)
                with self.assertRaisesRegex(ValueError, error):
                    package_zip(destination, output, apply=True)
                self.assertEqual(before, self.snapshot(root))

    def test_license_blockers_remain_preview_only_until_zip_apply(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, spec, _ = self.fixture(root, {'README.md': b'# Package\n'})
            destination, output = root / 'package', root / 'trial.zip'
            stage_package(source, destination, spec, apply=True)
            self.assertEqual(package_zip(destination, output)['blockers'], [
                'manifest must include a nonempty top-level LICENSE',
                'manifest must include LICENSES.md',
            ])
            with self.assertRaisesRegex(ValueError, 'release blocked'):
                package_zip(destination, output, apply=True)
            self.assertFalse(output.exists())
            self.assertFalse(Path(str(output) + '.sha256').exists())

    def test_cli_defaults_explicit_preview_and_error_prefixes_are_preserved(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source, spec, mapping = self.fixture(root)
            destination, output = root / 'package', root / 'trial.zip'
            build_command = [sys.executable, '-B', str(BUILDER), '--source', str(source),
                             '--destination', str(destination), '--map', str(spec)]
            default = subprocess.run(build_command, capture_output=True)
            explicit = subprocess.run(build_command + ['--dry-run'], capture_output=True)
            self.assertEqual(default.returncode, 0, default.stderr)
            self.assertEqual(default.stdout, explicit.stdout)
            self.assertFalse(destination.exists())
            stage_package(source, destination, spec, apply=True)
            zip_command = [sys.executable, '-B', str(PACKAGER), '--source', str(destination),
                           '--output', str(output)]
            default = subprocess.run(zip_command, capture_output=True)
            explicit = subprocess.run(zip_command + ['--dry-run'], capture_output=True)
            self.assertEqual(default.returncode, 0, default.stderr)
            self.assertEqual(default.stdout, explicit.stdout)
            self.assertEqual(json.loads(default.stdout), package_zip(destination, output))
            self.assertFalse(output.exists())
            mapping['version'] = '../bad'
            spec.write_text(json.dumps(mapping), encoding='utf-8')
            failed_build = subprocess.run(build_command + ['--apply'], capture_output=True)
            self.assertEqual(failed_build.returncode, 1)
            self.assertTrue(failed_build.stderr.startswith(b'Package build stopped: '))
            (destination / 'LICENSE').write_bytes(b'changed externally')
            failed_zip = subprocess.run(zip_command + ['--apply'], capture_output=True)
            self.assertEqual(failed_zip.returncode, 1)
            self.assertTrue(failed_zip.stderr.startswith(b'Release preparation stopped: '))
            self.assertFalse(output.exists())


if __name__ == '__main__':
    unittest.main()
