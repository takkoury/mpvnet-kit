"""The public portable ZIP is a checked installation, not the installer payload."""
import hashlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

from support import dev_imports  # Add the developer tools to the test import path.
from portable_zip import _check_tree, build_portable_zip
from standard_package import FOOTER, MAGIC
import test_package_build as fixtures


ROOT = Path(__file__).resolve().parents[1]
RECORD = '.mpvnet-kit/installation.json'
IDENTITY = 'portable_config/.mpvnet-kit-install.json'


def digest(data):
    return hashlib.sha256(data).hexdigest()


def encode(data, *, ordered=False):
    return json.dumps(data, sort_keys=ordered, separators=(',', ':')).encode()


def packed(entries):
    data = io.BytesIO()
    with zipfile.ZipFile(data, 'w') as archive:
        for name, value in entries.items():
            archive.writestr(name, value)
    return data.getvalue()


class PortableZipTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix='mpvnet-portable-zip-')
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.portable = self.root / '全新 便携'
        self.exe = self.root / 'setup.exe'
        self.report = self.root / 'build.json'
        self.output = self.root / 'dist/ready.zip'
        self.source = self.root / 'source'
        descriptor = 'tools/portable-release.json'
        release = json.loads((ROOT / descriptor).read_bytes())
        ff = 'licenses/optional-tools/build-ffmpeg.sh'
        package = {'LICENSE': b'license', 'LICENSES.md': b'notices', ff: b'build ffmpeg',
                   'config/mpv.conf': b'volume=35', 'config/local.conf.example': b'example',
                   'Install.cmd': b'legacy installer', 'tools/KitWebPlayer.exe': b'web adapter'}
        self.files = {'mpvnet-kit.exe': b'MZ maintenance', 'portable_config/mpv.conf': package['config/mpv.conf'],
                      'LICENSE': package['LICENSE'], 'LICENSES.md': package['LICENSES.md'], ff: package[ff]}
        entries = []
        components = release['components']

        def install(name, data, part=0, archive=None):
            entries.append(dict(Name=name, Part=part, Hash=digest(data), Archive=archive))
            self.files[name.removeprefix('player/')] = data

        def attachment(item, data):
            item['sha256'] = digest(data)
            package[item['path']] = data

        for item, prefix, part, files in (
            (release['archive'], 'player/', 0, {'mpvnet.exe': b'MZ player', 'libmpv-2.dll': b'core'}),
            (components['python'], 'player/portable_config/kit-tools/python/', 2,
             {'python.exe': b'python', 'python313.zip': b'stdlib'}),
            (components['deno'], 'player/portable_config/kit-tools/deno/', 3, {'deno.exe': b'deno'}),
        ):
            attachment(item, packed(files))
            for name, data in files.items():
                install(prefix + name, data, part, item['sha256'])
        components['ffmpeg']['buildScriptSha256'] = digest(package[ff])
        attachment(components['ffmpeg'], b'ffmpeg')
        attachment(release['resolver'], b'yt-dlp')
        install('player/portable_config/kit-tools/ffmpeg/ffmpeg.exe', b'ffmpeg', 1)
        install('player/portable_config/yt-dlp.exe', b'yt-dlp', 3)
        self.sources = {item['path']: item['path'].encode() for item in release['ffmpegSources']}
        for item in release['ffmpegSources']:
            attachment(item, self.sources[item['path']])
        package[descriptor] = encode(release)
        (self.source / 'tools').mkdir(parents=True)
        (self.source / descriptor).write_bytes(package[descriptor])
        version = '1.2.3'
        (self.source / 'dev-tools').mkdir()
        self.mapping = self.source / 'dev-tools/package-map.json'
        self.mapping.write_bytes(encode({'portable': {'version': version}}))
        manifest = encode(dict(status='generated-distribution', version=version, schema=1,
                               files=[dict(path=k, sha256=digest(v)) for k, v in package.items()]))
        payload = packed({**package, 'manifest.json': manifest})
        helper = self.files['mpvnet-kit.exe']
        prefix = b'MZ setup' + helper
        exe = prefix + payload + bytes(-(len(prefix) + len(payload)) % 8) + FOOTER.pack(MAGIC, len(prefix), len(payload))
        self.exe.write_bytes(exe)
        self.report.write_bytes(encode(dict(
            installer_backend='wpf', dry_run=False, version=version, manifest_sha256=digest(manifest),
            maintenance_sha256=digest(helper), maintenance_bytes=len(helper), exe_sha256=digest(exe),
            exe_bytes=len(exe), payload_offset=len(prefix), payload_bytes=len(payload), payload_sha256=digest(payload))))
        instance = 'a' * 32
        install('player/' + IDENTITY, encode(dict(schema=1, owner='mpvnet-kit', kind='receipt', target='.',
            packageVersion=version, packageManifestSha256=digest(manifest), portableInstance=instance)))
        install('player/portable_config/mpv.conf', package['config/mpv.conf'])
        for name in ('LICENSE', 'LICENSES.md', ff, 'mpvnet-kit.exe'):
            install(name, self.files[name])
        dirs = ['licenses', 'licenses/optional-tools', 'player/portable_config']
        dirs += ['player/portable_config/' + d for d in
                 ('cache', 'kit-tools', 'kit-tools/deno', 'kit-tools/ffmpeg', 'kit-tools/python', 'watch_later')]
        self.state = dict(
            Instance=instance, Format='mpvnet-kit/portable/2', Root='.', Version=version, MaintenanceVersion=version,
            KitPlayerHash=digest(b'MZ player'), KitCoreHash=digest(b'core'), Payload=digest(payload), Size=len(payload),
            Files=sorted(entries, key=lambda f: f['Name'].upper()), Directories=dirs,
            ConfigPath=None, DesktopPath=None, StartPath=None, HostHash=None, HostVersion=None, Originals=None,
            LinkBinding=None, WebBinding=None, RegistryKeys=[], Previous=None,
            Options=dict(Ffmpeg=True, Python=True, Online=True, Audio=False, Video=False, Playlists=False,
                         Register=False, Desktop=False, StartMenu=False, Bilibili=False, YouTube=False, Web=False),
        )
        for name, data in self.files.items():
            path = self.portable / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
        (self.portable / '.mpvnet-kit').mkdir()
        self.write_record(self.state)

    def write_record(self, state):
        content = encode(state, ordered=True)
        (self.portable / RECORD).write_bytes(encode(dict(Sha256=digest(content), Content=content.decode())))

    def build(self, apply=True, output=None):
        return build_portable_zip(self.source, self.portable, self.exe, self.report, output or self.output, apply=apply)

    def test_checked_tree_single_root_and_corresponding_sources(self):
        self.assertTrue(self.build(apply=False)['dry_run'])
        self.assertFalse(self.output.parent.exists())
        report = self.build()
        self.assertEqual(report['instance'], self.state['Instance'])
        self.assertEqual(report['zip_sha256'], digest(self.output.read_bytes()))
        self.assertEqual(list(self.output.parent.iterdir()), [self.output])
        original = {**self.files, RECORD: (self.portable / RECORD).read_bytes()}
        self.assertEqual(fixtures.PackageBuild().snapshot(self.portable), original)
        with zipfile.ZipFile(self.output) as archive:
            self.assertIsNone(archive.testzip())
            self.assertEqual(report['file_count'], len(archive.namelist()))
            expected = {**original, **self.sources}
            self.assertCountEqual(archive.namelist(), ['mpvnet-kit/' + n for n in [*expected, '使用说明.txt']])
            for name, data in expected.items():
                self.assertEqual(archive.read('mpvnet-kit/' + name), data)
            guide = archive.read('mpvnet-kit/使用说明.txt').decode('utf-8-sig')
            for text in ('mpvnet.exe', 'mpvnet-kit.exe', 'MPVNET_HOME', '网页', '覆盖解压', '同版本', '源码'):
                self.assertIn(text, guide)
        second = self.build(output=self.output.with_name('second.zip'))
        self.assertEqual(second['zip_sha256'], report['zip_sha256'])

    def test_unknown_files_private_state_and_empty_folders_are_not_adopted(self):
        for name in ('portable_config/mpvnet-user.json', 'portable_config/.mpvnet-kit-update.json',
                     'KitPlayerLaunch.exe', '.mpvnet-kit/pending.json', 'other.txt'):
            with self.subTest(name=name):
                target = self.portable / name
                target.write_bytes(b'private')
                with self.assertRaisesRegex(ValueError, 'unexpected entry'):
                    self.build()
                target.unlink()
        (self.portable / '.mpvnet-kit/packages').mkdir()
        with self.assertRaisesRegex(ValueError, 'unexpected entry'):
            self.build()
        self.assertFalse(self.output.parent.exists())

    def test_resigned_local_record_cannot_reclassify_a_component(self):
        # The receipt uses historical numeric Part IDs, independently of the
        # Python inventory constants. A matching file hash is insufficient.
        entry = next(f for f in self.state['Files'] if f['Name'].endswith('/ffmpeg.exe'))
        self.assertEqual(entry['Part'], 1)
        entry['Part'] = 3
        self.write_record(self.state)
        with self.assertRaisesRegex(ValueError, 'untouched'):
            self.build()
        self.assertFalse(self.output.parent.exists())

    def test_resigned_local_record_cannot_admit_edited_binary_or_unexpected_metadata(self):
        for changes in (dict(Format='mpvnet-kit/portable/1'), dict(Previous={}), dict(WebBinding='a' * 64),
                        dict(Extra='C:/Users/example'), dict(Options={**self.state['Options'], 'Desktop': True}),
                        dict(Directories=[*self.state['Directories'], '../private'])):
            with self.subTest(changes=changes):
                self.write_record({**self.state, **changes})
                with self.assertRaisesRegex(ValueError, 'untouched'):
                    self.build()
        path = self.portable / 'mpvnet.exe'
        path.write_bytes(b'altered')
        self.write_record(self.state)
        with self.assertRaisesRegex(ValueError, 'mpvnet.exe'):
            self.build()
        entry = next(f for f in self.state['Files'] if f['Name'] == 'player/mpvnet.exe')
        entry['Hash'] = self.state['KitPlayerHash'] = digest(path.read_bytes())
        self.write_record(self.state)
        with self.assertRaisesRegex(ValueError, 'untouched'):
            self.build()
        self.assertFalse(self.output.parent.exists())

    def test_wrong_build_helper_identity_and_missing_file_fail_before_output(self):
        for path, reason in ((self.exe, 'installer'), (self.portable / 'mpvnet-kit.exe', 'maintenance'),
                             (self.portable / IDENTITY, 'portable file')):
            with self.subTest(path=path):
                data = path.read_bytes()
                path.write_bytes(data + b' changed')
                with self.assertRaisesRegex(ValueError, reason):
                    self.build()
                path.write_bytes(data)
        (self.portable / 'libmpv-2.dll').unlink()
        with self.assertRaises(FileNotFoundError):
            self.build()
        self.assertFalse(self.output.parent.exists())

    def test_wrong_release_and_zip_only_name_collisions(self):
        self.mapping.write_bytes(encode({'portable': {'version': '1.2.4'}}))
        with self.assertRaisesRegex(ValueError, 'installer version'):
            self.build()
        for name in ('使用说明.TXT', '使用说明.txt/file', 'UPSTREAM', 'upstream/sources/file'):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, 'ZIP-only'):
                _check_tree(self.portable, [name], ['使用说明.txt', *self.sources])
        self.assertFalse(self.output.parent.exists())

    def test_partial_archive_is_never_published_and_competing_output_survives(self):
        write = zipfile.ZipFile.writestr

        def fail(archive, *args, **kwargs):
            write(archive, *args, **kwargs)
            raise OSError('simulated write failure')

        with patch.object(zipfile.ZipFile, 'writestr', fail), self.assertRaisesRegex(OSError, 'write failure'):
            self.build()
        self.assertEqual(list(self.output.parent.iterdir()), [])

        def race(archive, *args, **kwargs):
            if not archive.namelist():
                with self.output.open('xb') as handle:
                    handle.write(b'other build')
            write(archive, *args, **kwargs)

        with patch.object(zipfile.ZipFile, 'writestr', race), self.assertRaises(FileExistsError):
            self.build()
        self.assertEqual(list(self.output.parent.iterdir()), [self.output])
        self.assertEqual(self.output.read_bytes(), b'other build')

    def test_reparse_points_and_unsafe_outputs_are_rejected(self):
        for output in (self.portable / 'nested.zip', self.source / 'source.zip', self.root / 'wrong.exe'):
            with self.assertRaises(ValueError):
                self.build(output=output)
        old = self.root / 'preserve.zip'
        old.write_bytes(b'preserve')
        with self.assertRaisesRegex(ValueError, 'already exists'):
            self.build(output=old)
        self.assertEqual(old.read_bytes(), b'preserve')
        original = self.portable / 'licenses'
        external = self.root / 'external'
        original.rename(external)
        fixtures.PackageBuild().link_directory(original, external)
        with self.assertRaisesRegex(ValueError, 'unexpected entry'):
            self.build()
        self.assertFalse(self.output.parent.exists())
