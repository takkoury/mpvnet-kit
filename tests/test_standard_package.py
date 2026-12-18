"""The WPF frontend uses the same verified package as the ZIP and Inno builders."""
import hashlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

from support import dev_imports  # Add the developer tools to the test import path.
import managed_build
from portable_release import build_portable_release
import standard_package as wpf
import test_package_build as fixtures


class StandardPackageBuild(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix='mpvnet-wpf-package-')
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.source, self.upstream, self.release = fixtures.PackageBuild().portable_fixture(self.root, components=True)
        # The standard edition accounts for the uncompressed runtime, not the source ZIP.
        deno = self.root / 'deno-x86_64-pc-windows-msvc.zip'
        with zipfile.ZipFile(deno, 'w') as archive:
            archive.writestr('deno.exe', b'fixture deno')
        self.release['components']['deno']['sha256'] = hashlib.sha256(deno.read_bytes()).hexdigest()
        (self.source / 'tools/portable-release.json').write_text(json.dumps(self.release), encoding='utf-8')
        self.destination = self.root / 'expanded'
        self.exe = self.root / '安装程序.exe'
        self.names = list(wpf.PROGRAM_FILES)
        for name in self.names:
            path = self.source / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(name.encode())
        # Fixture player binaries are synthetic and do not match the real launchers.
        for target in ('web_player_build.verify', 'player_launch_build.verify'):
            check = patch(target)
            check.start()
            self.addCleanup(check.stop)

    def build(self, **kwargs):
        return build_portable_release(self.source, self.upstream, self.destination, self.exe, backend='wpf', **kwargs)

    def test_preview_uses_only_specified_trees_and_does_not_compile(self):
        with patch.object(managed_build, 'compiler') as compiler:
            original = build_portable_release(self.source, self.upstream, self.destination, self.exe)
            self.assertEqual(original['installer_backend'], 'wpf')
            self.assertEqual(original, self.build())
            self.assertEqual(original['installer_sources'], sorted(self.names))
            other = self.source / 'src/installer/unlisted'
            other.mkdir()
            (other / 'Other.cs').write_text('not a build input')
            (self.source / 'src/installer/UI/scratch.cs').write_text('not a build input')
            self.assertEqual(self.build(), original)
            icon = self.source / wpf.ICON
            icon.write_bytes(b'other icon')
            self.assertNotEqual(self.build()['installer_source_sha256'], original['installer_source_sha256'])
            icon.unlink()
            with self.assertRaisesRegex(ValueError, 'missing or linked WPF installer'):
                self.build(apply=True)
            compiler.assert_not_called()
        self.assertFalse(self.destination.exists())
        self.assertFalse(self.exe.exists())

    def test_rejects_linked_source_directory(self):
        original = self.source / 'src/installer/UI'
        external = self.root / 'other'
        original.rename(external)
        fixtures.PackageBuild().link_directory(original, external)
        with self.assertRaisesRegex(ValueError, 'missing or linked'):
            self.build()
        self.assertFalse(self.destination.exists())

    def test_pin_failure_and_compiler_failure_preserve_all_requested_outputs(self):
        with self.assertRaisesRegex(ValueError, '--iscc'):
            self.build(iscc=self.root / 'unnecessary.exe')
        deno = self.root / 'deno-x86_64-pc-windows-msvc.zip'
        original = deno.read_bytes()
        deno.write_bytes(b'changed')
        with patch.object(managed_build, 'compiler') as compiler:
            with self.assertRaisesRegex(ValueError, 'offline attachment SHA256 mismatch: deno'):
                self.build(apply=True)
            compiler.assert_not_called()
        deno.write_bytes(original)
        with patch.object(managed_build, 'compiler', side_effect=ValueError('simulated SDK error')):
            with self.assertRaisesRegex(ValueError, 'simulated SDK error'):
                self.build(apply=True)
        for path in (self.exe, self.destination, self.exe.with_suffix('.exe.sha256')):
            self.assertFalse(path.exists())

    def test_helper_embedding_and_zip_match_the_standalone_fixture(self):
        compiler = self.root / 'fake-csc'
        compiler.write_bytes(b'compiler')
        helper = b'MZ maintenance-only fixture'
        prefix = b'MZ installer fixture' + helper

        def compile_mock(output, dotnet, compiler_path, inputs, refs, digest, **options):
            self.assertEqual(options['manifest'], wpf.MANIFEST)
            self.assertEqual(options['win32icon'], wpf.ICON)
            self.assertEqual(options['platform'], 'x64')
            self.assertEqual(options['framework_version'], 'v4.7.2')
            identity = inputs['PackageIdentity.cs'].decode('utf-8')
            self.assertIn(self.release['runtime']['executableSha256'], identity)
            self.assertIn(self.release['runtime']['coreSha256'], identity)
            self.assertIn(data_hash, identity)
            self.assertIn('OnlineBytes = 28L;', identity)
            self.assertNotIn('payload.zip', inputs)
            self.assertEqual(options['resources'][0], ('src/installer/Shell/Retire.ps1', 'MpvNetKit.Retire'))
            if len(options['resources']) == 1:
                self.assertNotIn('maintenance.exe', inputs)
                return helper
            self.assertEqual(options['resources'][1:], (('maintenance.exe', 'MpvNetKit.Maintenance'),))
            self.assertEqual(inputs['maintenance.exe'], helper)
            self.assertIn(hashlib.sha256(helper).hexdigest(), identity)
            return prefix

        fixture = self.root / 'standalone.zip'
        reference = build_portable_release(self.source, self.upstream, self.root / 'reference', fixture, apply=True)
        data_hash = reference['zip_sha256']
        with patch.object(managed_build, 'compiler', return_value=('dotnet', compiler, '10.test')), \
             patch.object(managed_build, 'reference_snapshot', return_value={'ref.dll': b'data'}), \
             patch.object(managed_build, 'compile_assembly', side_effect=compile_mock) as build, \
             patch.object(managed_build, 'matches_source_digest', return_value=True):
            report = self.build(apply=True)
        self.assertEqual(build.call_count, 2)
        data = self.exe.read_bytes()
        self.assertEqual(len(data) % 8, 0)
        tag, start, length = wpf.FOOTER.unpack(data[-wpf.FOOTER.size:])
        self.assertEqual(tag, b'MPKZIP01')
        self.assertEqual(data[:start], prefix)
        self.assertEqual(data[start:start+length], fixture.read_bytes())
        self.assertEqual(report['payload_sha256'], data_hash)
        self.assertEqual(report['payload_bytes'], length)
        self.assertEqual(report['manifest_sha256'], reference['manifest_sha256'])
        self.assertEqual(report['maintenance_sha256'], hashlib.sha256(helper).hexdigest())
        self.assertEqual(report['exe_sha256'], hashlib.sha256(data).hexdigest())
        self.assertEqual(self.exe.with_suffix('.exe.sha256').read_text(encoding='utf-8'),
                         report['exe_sha256'] + '  ' + self.exe.name + '\n')
        with zipfile.ZipFile(io.BytesIO(data[start:start+length])) as archive:
            self.assertEqual({n: archive.read(n) for n in archive.namelist()},
                             fixtures.PackageBuild().snapshot(self.destination))
