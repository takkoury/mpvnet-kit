"""Exercise the standard engine with real NTFS files and process-local shell adapters."""
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from zipfile import ZipFile

from support import dev_imports
from support.install_fixtures import checked_fixture_root
import managed_build
from standard_package import FRAMEWORK, REFERENCES


ROOT = Path(__file__).resolve().parents[1]


def media(version):
    def pack(files):
        out = io.BytesIO()
        with ZipFile(out, 'w') as archive:
            for path, data in files.items():
                archive.writestr(path, data)
        return out.getvalue()

    return pack({
        'upstream/mpv.net-v7.1.2.0-portable-x64.zip': pack({
            'mpvnet.exe': b'player', 'libmpv-2.dll': b'core',
        }),
        'upstream/ffmpeg.exe': b'test tool',
        'upstream/yt-dlp.exe': b'private copy',
        'upstream/deno-windows.zip': pack({'deno.exe': b'private runtime'}),
        'upstream/python-test.zip': pack({'vcruntime140.dll': b'crt', 'python.exe': b'python'}),
        'upstream/url-scheme-handler.exe': b'handler',
        'tools/KitWebPlayer.exe': b'adapter',
        'config/browser/guide.html': b'<body data-sites="bilibili youtube">',
        'config/browser/external-player.user.js': b'// @match https://www.youtube.com/*\n',
        'tools/KitPlayerLaunch.exe': b'launcher', 'config/mpv.conf': version,
        'config/example.conf.example': b'not runtime data',
        # Exercise removals, replacements and identical previous file contents.
        'config/extra-' + version + '.conf': version + '-extra',
        'config/current.txt': version + '-extra',
    })


@unittest.skipUnless(os.name == 'nt', 'Requires Windows and the offline .NET toolchain')
class StandardLifecycle(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        parent = checked_fixture_root(tempfile.gettempdir(), ROOT, mode='unique')
        temp = tempfile.TemporaryDirectory(prefix='kit-', dir=parent)
        cls.addClassCleanup(temp.cleanup)
        cls.root = Path(temp.name)
        sources = ROOT / 'src/installer'
        # Compile the actual engine with test-only package and shell adapters. Neither the
        # production app nor the tests accept a runtime switch for substituting HKCU.
        files = [sources / 'Contracts.cs', *sorted((sources / 'Core').glob('*.cs')),
                 sources / 'Shell/ShellLinkWriter.cs',
                 ROOT / 'tests/fixtures/standard_host.cs', ROOT / 'tests/fixtures/standard_lifecycle.cs',
                 ROOT / 'tests/fixtures/addon_lifecycle.cs', ROOT / 'tests/fixtures/portable_lifecycle.cs',
                 ROOT / 'tests/fixtures/legacy_lifecycle.cs', ROOT / 'tests/fixtures/web_switch.cs',
                 ROOT / 'tests/fixtures/undo_update.cs']
        contents = {f.name: f.read_bytes() for f in files}
        # Exercise both production registry templates and real .lnk bytes while
        # keeping paths, notifications and all registry I/O inside the fixture.
        contents['ShellTemplates.cs'] = (sources / 'Shell/WindowsShell.cs').read_bytes().replace(
            b'class WindowsShell', b'class ShellTemplates')
        dotnet, compiler, _ = managed_build.compiler()
        cls.probe = cls.root / 'trial.exe'
        try:
            cls.probe.write_bytes(managed_build.compile_assembly(
                cls.root / 'compile', dotnet, compiler, contents,
                managed_build.reference_snapshot(FRAMEWORK, REFERENCES),
                managed_build.source_digest(contents), assembly=cls.probe.name, framework_version=FRAMEWORK,
                metadata_key='LifecycleProbe', label='lifecycle tests', platform='x64'))
        except ValueError:
            log = cls.root / 'compile/build.log'
            if log.is_file():
                raise AssertionError(log.read_text(encoding='utf-8-sig')) from None
            raise
        for version in ['0.8.0', '1.0.0', '1.0.1', '1.0.2']:
            (cls.root / (version + '.zip')).write_bytes(media(version))

    def exercise(self, action, files=()):
        folder = self.root / action
        folder.mkdir()
        (folder / 'fixture.marker').touch()
        for name, data in files:
            (folder / name).write_bytes(data)
        if action.startswith('legacy-'):
            from support.legacy_fixtures import prepare_legacy
            prepare_legacy(ROOT, folder, media)
        status = subprocess.run([self.probe, action], cwd=folder, timeout=120 if action.startswith('legacy-') else 40).returncode
        log = folder / 'error.txt'
        self.assertEqual(status, 0, log.read_text(encoding='utf-8-sig') if log.exists() else action)
        return folder

    def test_persisted_component_parts(self):
        # Numeric values from the previous record format. Do not derive these
        # from the current C# enum or the Python portable ZIP inventory.
        names = [
            'player/portable_config/mpv.conf',
            'player/portable_config/kit-tools/ffmpeg/ffmpeg.exe',
            'player/portable_config/kit-tools/python/python.exe',
            'player/portable_config/yt-dlp.exe', 'player/KitWebPlayer.exe',
            '@desktop', '@start',
        ]
        assets = [dict(Name=name, Part=part, Hash='a' * 64, Archive=None)
                  for part, name in enumerate(names)]
        originals = [dict(Name=f['Name'], Part=f['Part'], Hash=f['Hash']) for f in assets[:5]]
        # This serialization fixture isolates the fields that carry Part in
        # each record type. Full records are covered by lifecycle roundtrips.
        record = dict(Files=assets, Originals=originals, Previous=dict(Files=assets[:5]))
        content = json.dumps(record, separators=(',', ':'), sort_keys=True)
        envelope = json.dumps(dict(Content=content, Sha256=hashlib.sha256(content.encode()).hexdigest())).encode()
        folder = self.exercise('part-contract', files=[('legacy-parts.json', envelope)])
        saved = json.loads((folder / 'parts-roundtrip.json').read_bytes())
        self.assertEqual(hashlib.sha256(saved['Content'].encode()).hexdigest(), saved['Sha256'])
        decoded = json.loads(saved['Content'])
        self.assertEqual(decoded['Files'], assets)
        self.assertEqual(decoded['Originals'], originals)
        self.assertEqual(decoded['Previous']['Files'], assets[:5])
        self.assertTrue(all(type(f['Part']) is int for f in decoded['Files']))

    def test_legacy_roundtrip(self):
        self.exercise('legacy-roundtrip')

    def test_legacy_conflict(self):
        self.exercise('legacy-conflict')

    def test_legacy_recovery(self):
        self.exercise('legacy-recovery')

    def test_web_switch_roundtrip(self):
        self.exercise('web-switch-roundtrip')

    def test_web_switch_conflict(self):
        self.exercise('web-switch-conflict')

    def test_web_switch_stale(self):
        self.exercise('web-switch-stale')

    def test_web_switch_rollback(self):
        self.exercise('web-switch-rollback')

    def test_web_switch_move(self):
        self.exercise('web-switch-move')

    def test_web_switch_portable(self):
        self.exercise('web-switch-portable')

    def test_web_switch_committed(self):
        self.exercise('web-switch-committed')

    def test_undo_standard(self):
        self.exercise('undo-standard')

    def test_standard_launcher_migration(self):
        self.exercise('undo-launcher')

    def test_portable_launcher_migration(self):
        self.exercise('undo-nested')

    def test_undo_addon(self):
        self.exercise('undo-addon')

    def test_undo_portable(self):
        self.exercise('undo-portable')

    def test_undo_components(self):
        self.exercise('undo-components')

    def test_undo_conflicts(self):
        self.exercise('undo-conflicts')

    def test_undo_recovery(self):
        self.exercise('undo-recovery')

    def test_refuse_unowned_paths(self):
        self.exercise('paths')

    def test_portable_copy_move_update_and_cacheless_removal(self):
        self.exercise('portable-folders')

    def test_portable_zip_extractions_create_separate_windows_bindings(self):
        self.exercise('portable-extract')

    def test_direct_launch_warns_about_conflicting_config_environment(self):
        self.exercise('portable-environment')

    def test_portable_web_rebinding_and_shortcut_ownership(self):
        self.exercise('portable-links')

    def test_portable_same_drive_letter_keeps_other_installation_registrations(self):
        self.exercise('portable-swap')

    def test_portable_recovery_and_stale_roots(self):
        self.exercise('portable-recovery')

    def test_portable_web_rollback_remains_on_the_originating_machine(self):
        self.exercise('portable-web')

    def test_portable_conflicts_and_profile_scope(self):
        self.exercise('portable-conflict')

    def test_addon_preserves_the_first_original_across_updates_and_component_cycles(self):
        self.exercise('addon-roundtrip')

    def test_addon_does_not_take_over_shared_config_or_legacy_receipts(self):
        self.exercise('addon-shared')

    def test_addon_registration_is_optional_and_independent_of_other_instances(self):
        self.exercise('addon-coexist')

    def test_addon_detects_changed_targets_and_originals(self):
        self.exercise('addon-conflict')

    def test_addon_respects_incomplete_operations_and_stale_windows(self):
        self.exercise('addon-reservation')

    def test_addon_pending_web_protocol_cannot_be_claimed_by_another_instance(self):
        self.exercise('addon-web')

    def test_addon_recovers_originals_and_registration_after_interruption(self):
        for point in ['journal', 'first-file', 'files', 'registered', 'record', 'committed']:
            with self.subTest(point=point):
                self.exercise('addon-interrupt-' + point)

    def test_protect_reused_install_directory(self):
        self.exercise('ownership')

    def test_revalidate_after_preview_and_protect_modified_files(self):
        self.exercise('stale')

    def test_missing_parameter_must_not_consume_preview(self):
        self.exercise('parse')

    def test_cacheless_remove_reinstall_and_interrupt_uninstall(self):
        self.exercise('cache')

    def test_repair_and_reject_different_media(self):
        self.exercise('repair')

    def test_change_requirement_independent_of_preview_text(self):
        self.exercise('plan-gating')

    def test_profile_directories_survive_reinstall_then_retire_on_purge(self):
        self.exercise('reinstall')

    def test_modification_does_not_repair_unrelated_windows_entries(self):
        self.exercise('unrelated')

    def test_purge_only_recognized_profile_files(self):
        self.exercise('purge')

    def test_recover_at_publication_boundaries_including_repeat_interruption(self):
        for point in ['journal', 'first-file', 'files', 'registered', 'record', 'committed']:
            with self.subTest(point=point):
                self.exercise('interrupt-' + point)
