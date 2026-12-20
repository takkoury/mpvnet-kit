"""The runner must not turn missing coverage into success."""
import contextlib
import io
import json
import os
import subprocess
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from support import dev_imports  # Set up ordinary imports from dev-tools.
import test_runner as runner


class RunnerContract(unittest.TestCase):
    def test_registry_covers_discovery_once(self):
        tests = runner.inventory()
        self.assertEqual(len(tests), len({test.id() for test in tests}))
        self.assertGreater(len(tests), 290)
        with patch.dict(runner.PROFILES, {'core': runner.PROFILES['core'] + (runner.PROFILES['lua'][0],)}):
            with self.assertRaisesRegex(RuntimeError, '重复归组'):
                runner.inventory()

    def test_suites_reference_discovered_classes_and_cover_the_requested_areas(self):
        self.assertEqual(set(runner.SUITES['installer']), {
            'test_package_build.PackageBuild', 'test_standard_package.StandardPackageBuild',
            'test_portable_zip.PortableZipTests', 'test_standard_shell.StandardShell',
            'test_standard_lifecycle.StandardLifecycle'})
        self.assertLessEqual(set(runner.PROFILES['install']), set(runner.SUITES['installer-legacy']))
        self.assertLessEqual({
            'test_user_settings.UserSettings', 'test_user_shortcuts.UserShortcuts',
            'test_settings_storage.SettingsStorage', 'test_settings_window.SettingsWindow',
            'test_user_preferences.UserPreferences'}, set(runner.SUITES['settings']))
        self.assertLessEqual({
            'test_network_playback.NetworkPlayback', 'test_web_resume.WebResume',
            'test_online_tracks.OnlineTracks', 'test_track_selection.TrackSelection',
            'test_playlist_input_controller.PlaylistInputController', 'test_responsive_osc.ResponsiveOsc'},
            set(runner.SUITES['network']))
        for classes in ((), ('missing.Class',), ('test_package_build.PackageBuild',) * 2):
            with self.subTest(classes=classes), patch.dict(runner.SUITES, {'fixture': classes}):
                with self.assertRaisesRegex(RuntimeError, '场景组合登记无效'):
                    runner.inventory()

    def test_combining_profiles_and_suites_executes_shared_tests_once(self):
        calls = []

        class Shared(unittest.TestCase):
            def runTest(self):
                calls.append(self.id())

        class Other(unittest.TestCase):
            def runTest(self):
                calls.append(self.id())

        shared = Shared.__module__ + '.' + Shared.__name__
        other = Other.__module__ + '.' + Other.__name__
        output = io.StringIO()
        with patch.dict(runner.PROFILES, {'fixture': (shared,)}), \
             patch.dict(runner.SUITES, {'one': (shared,), 'two': (shared, other)}), \
             contextlib.redirect_stdout(output):
            self.assertEqual(runner.run(['fixture'], [Shared(), Other()], suites=['one', 'two'],
                                        stream=io.StringIO()), 0)
        self.assertEqual(len(calls), len(set(calls)))
        self.assertEqual(len(calls), 2)
        summary = json.loads(output.getvalue())
        self.assertEqual(summary['profiles'], ['fixture'])
        self.assertEqual(summary['suites'], ['one', 'two'])
        self.assertEqual(summary['run'], 2)

    def test_suite_arguments_can_repeat_and_mix_with_profiles(self):
        with patch.object(runner, 'preflight') as preflight, patch.object(runner, 'run', return_value=0) as execute:
            args = ['--suite', 'installer', '--profile', 'core', '--suite', 'network',
                    '--suite', 'installer', '--profile', 'core']
            self.assertEqual(runner.main(args), 0)
            preflight.assert_called_once_with(['core'], suites=['installer', 'network'])
            self.assertEqual(execute.call_args.args[0], ['core'])
            self.assertEqual(execute.call_args.kwargs['suites'], ['installer', 'network'])

    def test_suite_listing_only_lists_selected_classes_and_prerequisites(self):
        output = io.StringIO()
        with patch.object(runner, 'preflight') as preflight, patch.object(runner, 'run') as execute:
            with contextlib.redirect_stdout(output):
                self.assertEqual(runner.main(['--list', '--suite', 'installer']), 0)
            preflight.assert_not_called()
            execute.assert_not_called()
        listing = output.getvalue()
        self.assertIn('test_standard_lifecycle.StandardLifecycle', listing)
        self.assertIn('test_portable_zip.PortableZipTests', listing)
        for name in ('test_playlist_files.PlaylistFiles', 'MPVNET_TEST_LIBMPV', 'MPVNET_INSTALL_TARGET_ROOT'):
            self.assertNotIn(name, listing)

    def test_installer_suite_needs_standard_tools_but_no_legacy_packages_or_playlist(self):
        with patch.object(os, 'environ', {}), patch.object(runner, 'powershell_path') as powershell, \
             patch.object(runner.shutil, 'which', side_effect=lambda name: 'git' if name == 'git' else None), \
             patch.object(runner, '_preflight_standard') as standard, \
             patch.object(runner, '_preflight_legacy') as legacy:
            runner.preflight([], suites=['installer'])
            powershell.assert_called_once()
            standard.assert_called_once()
            legacy.assert_not_called()

    def test_installer_suite_rejects_missing_compiler_and_fixed_history_before_tests(self):
        import managed_build
        with patch.object(os, 'environ', {}), patch.object(runner, 'powershell_path'), \
             patch.object(runner.shutil, 'which', return_value='git'), patch.object(runner, 'run') as execute, \
             patch.object(managed_build, 'compiler', side_effect=ValueError('missing compiler')) as compiler, \
             patch.object(managed_build, 'reference_snapshot'), patch.object(runner, 'checked_fixture_root'), \
             contextlib.redirect_stderr(io.StringIO()) as error:
            self.assertEqual(runner.main(['--suite', 'installer']), 2)
            self.assertIn('missing compiler', error.getvalue())
            execute.assert_not_called()
            compiler.side_effect = None
            with patch.object(runner.subprocess, 'run', return_value=subprocess.CompletedProcess(['git'], 1)):
                self.assertEqual(runner.main(['--suite', 'installer']), 2)
                self.assertIn('缺少固定发行历史', error.getvalue())
            execute.assert_not_called()

    def test_network_suite_loads_lua_without_unrelated_optional_or_windows_conditions(self):
        import lua_runtime
        env = {'MPVNET_TEST_LUA51': 'lua', 'MPVNET_NATIVE_INPUT_HELP': 'irrelevant-invalid-file'}
        with patch.object(os, 'environ', env), patch.object(lua_runtime, 'load_lua51') as lua, \
             patch.object(runner, 'powershell_path') as powershell, \
             patch.object(runner.shutil, 'which', return_value=None) as which:
            runner.preflight([], suites=['network'])
            lua.assert_called_once()
            powershell.assert_not_called()
            which.assert_not_called()

    def test_web_handoff_preflights_both_compilers_without_playlist_or_browser_fixtures(self):
        self.assertEqual(set(runner.SUITES['web-handoff']), {
            'test_install_launcher.InstallLauncher', 'test_playlist_input.PlaylistInput', 'test_web_resume.WebResume'})
        with patch.object(os, 'environ', {'MPVNET_TEST_LUA51': 'lua'}), patch('lua_runtime.load_lua51') as lua, \
             patch.object(runner, 'powershell_path'), patch.object(runner, 'launcher_compiler') as launcher, \
             patch.object(runner.shutil, 'which', side_effect=lambda n: n if n in ('git', 'powershell.exe') else None), \
             patch('support.playlist_compiler.playlist_compiler') as playlist:
            runner.preflight([], suites=['web-handoff'])
            lua.assert_called_once()
            launcher.assert_called_once()
            playlist.assert_called_once()

    def test_settings_suite_requires_lua_and_powershell_without_playlist_or_sdk(self):
        import lua_runtime
        with patch.object(os, 'environ', {'MPVNET_TEST_LUA51': 'lua'}), \
             patch.object(lua_runtime, 'load_lua51') as lua, patch.object(runner, 'powershell_path') as powershell, \
             patch.object(runner.shutil, 'which', side_effect=lambda name: name if name == 'powershell.exe' else None), \
             patch.object(runner, '_preflight_standard') as standard:
            runner.preflight([], suites=['settings'])
            lua.assert_called_once()
            powershell.assert_called_once()
            standard.assert_not_called()

    def test_playback_core_requires_only_an_explicit_local_library(self):
        self.assertEqual(runner.SUITES['playback-core'], ('test_playback_core.PlaybackCore',))
        with patch.object(os, 'environ', {}), patch.object(runner, 'powershell_path') as powershell, \
             patch.object(runner.shutil, 'which', return_value=None) as which:
            with self.assertRaisesRegex(RuntimeError, 'MPVNET_TEST_LIBMPV'):
                runner.preflight([], suites=['playback-core'])
            os.environ['MPVNET_TEST_LIBMPV'] = 'relative.dll'
            with self.assertRaisesRegex(RuntimeError, 'MPVNET_TEST_LIBMPV'):
                runner.preflight([], suites=['playback-core'])
            os.environ['MPVNET_TEST_LIBMPV'] = str(Path(__file__).resolve())
            runner.preflight([], suites=['playback-core'])
            powershell.assert_not_called()
            which.assert_not_called()

    def test_launcher_compiler_is_required_only_for_suites_that_run_it(self):
        with patch.object(os, 'environ', {}), patch.object(runner, 'powershell_path'), \
             patch.object(runner.shutil, 'which', return_value='git'), patch.object(runner, '_preflight_legacy'):
            runner.preflight(['install'])
            with self.assertRaisesRegex(RuntimeError, 'csc.exe'):
                runner.preflight([], suites=['installer-legacy'])

    def test_missing_dependency_prevents_all_selected_groups(self):
        with patch.object(os, 'environ', {}), patch.object(runner, 'run') as execute:
            with contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(runner.main(['--profile', 'core', '--profile', 'lua']), 2)
            execute.assert_not_called()

    def test_missing_install_package_does_not_create_fixture_root(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / 'must-stay-absent'
            with patch.object(os, 'environ', {'MPVNET_INSTALL_TARGET_ROOT': str(root)}), \
                 patch.object(runner, 'powershell_path', return_value=Path('powershell.exe')), \
                 patch.object(runner.shutil, 'which', return_value='git'), \
                 patch('support.install_fixtures.source_worktrees', return_value=[runner.ROOT]):
                with self.assertRaisesRegex(RuntimeError, 'MPVNET_LEGACY_PACKAGE'):
                    runner.preflight(['install'])
                with self.assertRaisesRegex(RuntimeError, 'MPVNET_LEGACY_PACKAGE'):
                    runner.preflight([], suites=['installer-legacy'])
            self.assertFalse(root.exists())

    def test_placeholder_player_suites_reject_real_installer_payloads_before_setup(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / 'config-package'
            package.mkdir()
            full = root / 'offline'
            (full / 'tools').mkdir(parents=True)
            for path in (full, package):
                (path / 'manifest.json').write_text('{"files":[]}', encoding='utf-8')
            (full / 'tools/portable-release.json').write_text('{}', encoding='utf-8')
            env = {name: str(package) for name in (
                'MPVNET_LEGACY_PACKAGE', 'MPVNET_MAINTENANCE_PACKAGE',
                'MPVNET_USER_UPGRADE_OLD_PACKAGE', 'MPVNET_USER_UPGRADE_NEW_PACKAGE')}
            self.assertEqual(runner.package_directory(package), package.resolve())
            for name in env:
                with self.subTest(package=name), patch.dict(os.environ, {**env, name: str(full)}), \
                     patch.object(runner, 'checked_fixture_root') as prepare:
                    with self.assertRaisesRegex(RuntimeError, r'build-package\.py'):
                        runner._preflight_legacy(None)
                    prepare.assert_not_called()

    def test_listing_never_runs_or_prepares_fixtures(self):
        output = io.StringIO()
        with patch.object(runner, 'preflight') as preflight, patch.object(runner, 'run') as execute:
            with contextlib.redirect_stdout(output):
                self.assertEqual(runner.main(['--list']), 0)
            preflight.assert_not_called()
            execute.assert_not_called()
        listing = output.getvalue()
        for classes in runner.PROFILES.values():
            for name in classes:
                self.assertEqual(listing.count(name + '\n'), 1)
        self.assertIn('场景组合', listing)

    def test_selected_groups_cannot_write_inside_any_input_package(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / 'package'; package.mkdir()
            (package / 'manifest.json').write_text(json.dumps({'files': []}), encoding='utf-8')
            env = {name: str(package) for name in (
                'MPVNET_LEGACY_PACKAGE', 'MPVNET_MAINTENANCE_PACKAGE',
                'MPVNET_USER_UPGRADE_OLD_PACKAGE', 'MPVNET_USER_UPGRADE_NEW_PACKAGE')}
            names = ('MPVNET_INSTALL_TARGET_ROOT', 'MPVNET_LEGACY_ROOT',
                     'MPVNET_MAINTENANCE_ROOT', 'MPVNET_USER_UPGRADE_ROOT')
            env.update({name: str(root / name) for name in names})
            env['MPVNET_TEST_PLAYLIST_ARTIFACTS'] = str(root / 'helpers')
            library = root / 'libmpv-fixture.dll'
            library.write_bytes(b'fixture; preflight checks existence only')
            env['MPVNET_TEST_LIBMPV'] = str(library)
            with patch.object(runner, 'powershell_path'), patch.object(runner.shutil, 'which', return_value='available'), \
                 patch('support.install_fixtures.source_worktrees', return_value=[runner.ROOT]):
                for name in (*names, 'MPVNET_TEST_PLAYLIST_ARTIFACTS'):
                    with self.subTest(name=name), patch.object(os, 'environ', {**env, name: str(package / 'output')}):
                        with self.assertRaisesRegex(RuntimeError, 'separate'):
                            runner.preflight(['helpers', 'install'])
                        self.assertFalse((package / 'output').exists())
                nested = str(root / names[0] / 'helpers')
                with patch.object(os, 'environ', dict(env, MPVNET_TEST_PLAYLIST_ARTIFACTS=nested)):
                    with self.assertRaisesRegex(RuntimeError, 'helpers'):
                        runner.preflight(['helpers', 'install'])
                self.assertTrue(all(not Path(env[name]).exists() for name in names))

    def test_helpers_requires_the_powershell_resolution_its_tests_use(self):
        with patch.object(runner, 'powershell_path'), patch.object(runner.shutil, 'which', return_value=None):
            with self.assertRaisesRegex(RuntimeError, 'Git'):
                runner.preflight(['helpers'])
        with patch.object(runner, 'powershell_path'), \
             patch.object(runner.shutil, 'which', side_effect=lambda name: 'git' if name == 'git' else None):
            with self.assertRaisesRegex(RuntimeError, 'PATH'):
                runner.preflight(['helpers'])

    def test_only_unconfigured_optional_tests_may_skip(self):
        test = unittest.FunctionTestCase(lambda: None)
        optional = next(iter(runner.OPTIONAL_SKIPS))
        result = unittest.TestResult()
        with patch.object(test, 'id', return_value=optional), patch.object(os, 'environ', {}):
            result.addSkip(test, 'optional input absent')
            self.assertEqual(runner.unexpected_skips(result), [])
            os.environ[runner.OPTIONAL_SKIPS[optional]] = 'configured'
            self.assertEqual(len(runner.unexpected_skips(result)), 1)
        with patch.object(test, 'id', return_value='unregistered.skip'):
            self.assertEqual(len(runner.unexpected_skips(result)), 1)

    def test_unexpected_skip_changes_exit_code(self):
        class Skipped(unittest.TestCase):
            def runTest(self):
                self.skipTest('unexpected')
        name = Skipped.__module__ + '.' + Skipped.__name__
        with patch.dict(runner.PROFILES, {'fixture': (name,)}), \
             patch.dict(runner.SUITES, {'fixture': (name,)}), contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(runner.run(['fixture'], [Skipped()], stream=io.StringIO()), 1)
            self.assertEqual(runner.run([], [Skipped()], suites=['fixture'], stream=io.StringIO()), 1)
