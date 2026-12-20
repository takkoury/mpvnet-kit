"""Named unittest groups with explicit prerequisites and skip accounting."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
TESTS = ROOT / 'tests'
if str(TESTS) not in sys.path:
    sys.path.insert(0, str(TESTS))

from support.install_fixtures import (checked_fixture_root, launcher_compiler, load_release_files,
                                      package_directory, powershell_path, runtime_hashes)

PROFILES = {
    'core': (
        'test_context_menu.ContextMenu', 'test_context_menu_build.ContextMenuBuild', 'test_danmaku.DanmakuTests',
        'test_package_build.PackageBuild', 'test_settings_build.SettingsBuild', 'test_playlist_input_build.PlaylistInputBuild', 'test_user_preferences_export.UserPreferencesExport',
        'test_standard_package.StandardPackageBuild', 'test_portable_zip.PortableZipTests',
        'test_playlist_window_build.PlaylistWindowBuild',
        'test_test_support.TestSupport', 'test_test_runner.RunnerContract',
        'test_documentation.DocumentationLinks',
    ),
    'lua': (
        'test_playlist_selector_data.PlaylistSelectorData',
        'test_selector_menu.SelectorMenu',
        'test_properties_data.PropertiesData',
        'test_bindings_data.BindingsData',
        'test_subtitle_lines.SubtitleLines',
        'test_watch_later_data.WatchLaterData',
        'test_history_data.HistoryData',
        'test_track_selection.TrackSelection',
        'test_online_tracks.OnlineTracks',
        'test_subtitle_selector.SubtitleSelector',
        'test_media_info_controller.MediaInfoController',
        'test_about_window.AboutController',
        'test_update_controller.UpdateController',
        'test_capture_single_format.CaptureRouting', 'test_chapter_preview.ChapterPreview',
        'test_control_tooltips.ControlTooltips', 'test_enhancement_controls.EnhancementControls',
        'test_enhancement_controls.ModernzEnhancementFooter',
        'test_motion_controls.MotionControls',
        'test_audio_controls.AudioControls',
        'test_feedback_client.FeedbackClient', 'test_feedback_osd.FeedbackOSD',
        'test_web_resume.WebResume',
        'test_network_playback.NetworkPlayback', 'test_failure_feedback.FailureFeedback',
        'test_failure_feedback.VideoRestore',
        'test_failure_feedback.DanmakuFailureFeedback', 'test_failure_feedback.ThumbnailFeedback',
        'test_modernz.ModernzInteractions',
        'test_playlist_controls.PlaylistControls', 'test_playlist_input_controller.PlaylistInputController', 'test_responsive_osc.ResponsiveOsc',
        'test_seekbar_markers.SeekbarMarkers', 'test_subtitle_controls.SubtitleControls',
        'test_user_shortcuts.UserShortcuts', 'test_user_settings.UserSettings', 'test_settings_display.SettingsDisplay',
    ),
    'helpers': (
        'test_standard_shell.StandardShell', 'test_standard_lifecycle.StandardLifecycle',
        'test_playback_core.PlaybackCore',
        'test_playlist_input.PlaylistInput',
        'test_playlist_files.PlaylistFiles',
        'test_playlist_input_build.PlaylistInputCompilation',
        'test_playlist_window_build.PlaylistWindowCompilation',
        'test_playlist_context_menu.PlaylistContextMenuTests',
        'test_install_launcher.InstallLauncher',
        'test_watch_later_data.WatchLaterStore',
        'test_history_data.HistoryStore',
        'test_media_info_data.MediaInfoDataTests', 'test_media_info_view.MediaInfoViewTests', 'test_media_info_controller.MediaInfoLauncher',
        'test_about_window.AboutWindowTests',
        'test_update_check.UpdateCheckTests',
        'test_capture_single_format.CaptureOutputs', 'test_failure_feedback.CaptureHelperReasons',
        'test_playlist_window.PlaylistWindow', 'test_shortcuts_window.ShortcutsWindow',
        'test_user_preferences.UserPreferences', 'test_settings_storage.SettingsStorage',
        'test_settings_window.SettingsWindow', 'test_settings_preview.SettingsPreviewGeometry',
        'test_settings_shortcuts.SettingsShortcutsPanelTests',
        'test_settings_close.SettingsCloseTests', 'test_settings_chrome.SettingsChrome',
        'test_installer_ui.InstallerUI',
    ),
    'install': (
        'test_install_targets.InstallTargets', 'test_legacy_backup.LegacyBackup',
        'test_maintenance.Maintenance', 'test_user_settings_upgrade.UserSettingsUpgrade',
    ),
}
# Suites select classes across profiles. Profiles remain the discovery registry,
# and a class can be reused by multiple suites without owning it twice.
SUITES = {
    'installer': (
        'test_package_build.PackageBuild',
        'test_standard_package.StandardPackageBuild', 'test_portable_zip.PortableZipTests',
        'test_standard_shell.StandardShell', 'test_standard_lifecycle.StandardLifecycle',
    ),
    'installer-legacy': (
        *PROFILES['install'], 'test_install_launcher.InstallLauncher', 'test_installer_ui.InstallerUI',
    ),
    'web-handoff': (
        'test_install_launcher.InstallLauncher', 'test_playlist_input.PlaylistInput', 'test_web_resume.WebResume',
    ),
    'settings': (
        'test_settings_build.SettingsBuild', 'test_user_preferences_export.UserPreferencesExport',
        'test_user_settings.UserSettings', 'test_user_shortcuts.UserShortcuts', 'test_settings_display.SettingsDisplay',
        'test_shortcuts_window.ShortcutsWindow', 'test_user_preferences.UserPreferences',
        'test_settings_storage.SettingsStorage', 'test_settings_window.SettingsWindow',
        'test_settings_preview.SettingsPreviewGeometry', 'test_settings_shortcuts.SettingsShortcutsPanelTests',
        'test_settings_close.SettingsCloseTests', 'test_settings_chrome.SettingsChrome',
    ),
    'network': (
        'test_network_playback.NetworkPlayback', 'test_web_resume.WebResume', 'test_online_tracks.OnlineTracks',
        'test_track_selection.TrackSelection', 'test_playlist_input_controller.PlaylistInputController',
        'test_responsive_osc.ResponsiveOsc',
    ),
    'playback-core': ('test_playback_core.PlaybackCore',),
}
REQUIREMENTS = {
    'core': 'Python 标准库；Git（源码文档清单）',
    'lua': 'MPVNET_TEST_LUA51：已有的 Lua 5.1 共享库',
    'helpers': ('Windows PowerShell（含 PATH）、Git 与固定旧发行历史、本地 .NET 10 SDK 与 Framework 4.7.2 引用；'
                  'MPVNET_TEST_LIBMPV：已有播放核心；MPVNET_TEST_PLAYLIST_ARTIFACTS：仓外证据目录'),
    'install': ('Windows PowerShell、Git 与固定旧发行历史；MPVNET_INSTALL_TARGET_ROOT、'
                'MPVNET_LEGACY_ROOT/PACKAGE、MPVNET_MAINTENANCE_ROOT/PACKAGE、'
                'MPVNET_USER_UPGRADE_ROOT/OLD_PACKAGE/NEW_PACKAGE'),
    'installer': ('Windows PowerShell、Git 与 0.7.0/M5 固定历史、本地 .NET 10 SDK 与 Framework 4.7.2 引用；'
                  '合成资料由测试在系统临时目录创建'),
    'installer-legacy': ('Windows PowerShell（含 PATH）、.NET Framework（含系统 csc）、Git 与固定旧发行历史；'
                         'MPVNET_INSTALL_TARGET_ROOT、'
                         'MPVNET_LEGACY_ROOT/PACKAGE、MPVNET_MAINTENANCE_ROOT/PACKAGE、'
                         'MPVNET_USER_UPGRADE_ROOT/OLD_PACKAGE/NEW_PACKAGE'),
    'settings': 'Windows PowerShell（含 PATH）与 Framework/WPF 运行环境；MPVNET_TEST_LUA51',
    'web-handoff': ('MPVNET_TEST_LUA51、Git、Windows PowerShell、系统 csc、.NET 10 SDK 和 Framework 4.7.2 引用；'
                    '网页协议、粘贴和返回网页，Chromium 交接另验'),
    'network': 'MPVNET_TEST_LUA51；合成站点返回、播放器及浏览器调用替身',
    'playback-core': 'MPVNET_TEST_LIBMPV：已有宿主的播放核心；使用独立的临时配置和合成音频',
}
OPTIONAL_SKIPS = {
    'test_media_info_data.MediaInfoDataTests.test_native_report_matches_default_mediainfo_inform': 'MPVNET_TEST_MEDIAINFO',
    'test_user_shortcuts.UserShortcuts.test_native_snapshot_matches_cached_upstream_getdefaults': 'MPVNET_NATIVE_INPUT_HELP',
    'test_capture_single_format.CaptureOutputs.test_real_encoders_save_only_selected_file_and_remove_intermediate': 'MPVNET_TEST_FFMPEG',
    'test_capture_single_format.CaptureOutputs.test_commit_and_clipboard_failure_leave_existing_files_untouched': 'MPVNET_TEST_FFMPEG',
    'test_playlist_window.PlaylistWindow.test_owned_window_visible_edges': 'MPVNET_TEST_PLAYLIST_WINDOWS',
}


def flatten(suite):
    for test in suite:
        if isinstance(test, unittest.TestSuite):
            yield from flatten(test)
        else:
            yield test


def inventory():
    """Every discovered test must belong to exactly one class in the registry."""
    loader = unittest.TestLoader()
    found = list(flatten(loader.discover(str(TESTS))))
    if loader.errors:
        raise RuntimeError('\n'.join(loader.errors))
    owners = [name for names in PROFILES.values() for name in names]
    if len(owners) != len(set(owners)):
        raise RuntimeError('测试类重复归组')
    actual = {test.__class__.__module__ + '.' + test.__class__.__name__ for test in found}
    if actual != set(owners):
        raise RuntimeError('测试类归组不一致；未归组=%s，失效登记=%s' %
                           (sorted(actual - set(owners)), sorted(set(owners) - actual)))
    for name, classes in SUITES.items():
        unknown = set(classes) - actual
        if not classes or len(classes) != len(set(classes)) or unknown:
            raise RuntimeError('场景组合登记无效：%s；未归组=%s' % (name, sorted(unknown)))
    ids = [test.id() for test in found]
    if len(ids) != len(set(ids)):
        raise RuntimeError('发现重复测试 ID')
    return found


def _required(name):
    value = os.environ.get(name)
    if not value:
        raise RuntimeError('缺少必要条件：' + name)
    return value


def _optional_file(name):
    value = os.environ.get(name)
    if value and (not Path(value).is_absolute() or not Path(value).is_file()):
        raise RuntimeError(name + ' 必须指向已有文件的绝对路径')


def selected_classes(profiles, suites=()):
    return {name for group in profiles for name in PROFILES[group]} | {
        name for suite in suites for name in SUITES[suite]}


def preflight(profiles, *, suites=()):
    """Inspect the prerequisites of the selected classes before running fixtures."""
    classes = selected_classes(profiles, suites)
    helpers = classes.intersection(PROFILES['helpers'])
    legacy = classes.intersection(PROFILES['install'])
    standard = helpers.intersection(('test_standard_shell.StandardShell', 'test_standard_lifecycle.StandardLifecycle'))
    playlist_artifacts = helpers.intersection(('test_playlist_window.PlaylistWindow',
                                                'test_playlist_context_menu.PlaylistContextMenuTests'))
    git_classes = classes.intersection(('test_documentation.DocumentationLinks', 'test_install_launcher.InstallLauncher'))
    if (git_classes or standard or playlist_artifacts or legacy) and not shutil.which('git'):
        raise RuntimeError('所选测试组需要 Git')
    if classes.intersection(PROFILES['lua']):
        _required('MPVNET_TEST_LUA51')
        from lua_runtime import load_lua51
        try:
            load_lua51()  # Reject incompatible libraries before helper fixtures run.
        except (OSError, AttributeError) as error:
            raise RuntimeError('无法加载指定的 Lua 5.1 库：' + str(error)) from error
    if 'test_user_shortcuts.UserShortcuts' in classes:
        _optional_file('MPVNET_NATIVE_INPUT_HELP')
    # The isolated libmpv probe runs through Python without the Windows helpers.
    windows_helpers = helpers - {'test_playback_core.PlaybackCore'}
    if windows_helpers or legacy:
        powershell_path()
    if windows_helpers - standard and not shutil.which('powershell.exe'):
        raise RuntimeError('所选 helper 测试需要 PATH 中可用的 powershell.exe')
    helper_root = _required('MPVNET_TEST_PLAYLIST_ARTIFACTS') if playlist_artifacts else None
    if helpers.intersection(('test_playlist_files.PlaylistFiles', 'test_playback_core.PlaybackCore')):
        _required('MPVNET_TEST_LIBMPV')
        _optional_file('MPVNET_TEST_LIBMPV')
    if 'test_capture_single_format.CaptureOutputs' in helpers:
        _optional_file('MPVNET_TEST_FFMPEG')
    if 'test_media_info_data.MediaInfoDataTests' in helpers:
        _optional_file('MPVNET_TEST_MEDIAINFO')
    if 'test_settings_window.SettingsWindow' in helpers:
        _optional_file('MPVNET_TEST_SETTINGS_EXECUTABLE')
    if legacy:
        _preflight_legacy(helper_root)
    elif helper_root:
        checked_fixture_root(helper_root, ROOT, mode='unique')
    if 'test_install_launcher.InstallLauncher' in helpers:
        launcher_compiler()
    if 'test_playlist_input.PlaylistInput' in helpers:
        from support.playlist_compiler import playlist_compiler
        playlist_compiler()
    if standard:
        _preflight_standard()


def _preflight_standard():
    # StandardLifecycle uses the fixed historical config in three WPF migration
    # scenarios, independently of the older PowerShell installer fixtures.
    import managed_build
    from standard_package import FRAMEWORK, REFERENCES
    from support.legacy_fixtures import RELEASES

    checked_fixture_root(tempfile.gettempdir(), ROOT, mode='unique')
    managed_build.compiler()
    managed_build.reference_snapshot(FRAMEWORK, REFERENCES)
    repo = Path(os.environ.get('MPVNET_LEGACY_RELEASE_REPO', ROOT))
    for _, commit, _ in RELEASES.values():
        result = subprocess.run(['git', '-C', str(repo), 'cat-file', '-e', commit + '^{commit}'],
                                capture_output=True)
        if result.returncode:
            raise RuntimeError('缺少固定发行历史：' + commit + '（MPVNET_LEGACY_RELEASE_REPO）')


def _preflight_legacy(helper_root):
    packages = {name: package_directory(_required(name)) for name in (
        'MPVNET_LEGACY_PACKAGE', 'MPVNET_MAINTENANCE_PACKAGE',
        'MPVNET_USER_UPGRADE_OLD_PACKAGE', 'MPVNET_USER_UPGRADE_NEW_PACKAGE')}
    inputs = tuple(packages.values())
    roots = [checked_fixture_root(_required(name), ROOT, packages=inputs) for name in (
        'MPVNET_INSTALL_TARGET_ROOT', 'MPVNET_LEGACY_ROOT',
        'MPVNET_MAINTENANCE_ROOT', 'MPVNET_USER_UPGRADE_ROOT')]
    for i, root in enumerate(roots):
        if any(root == other or root in other.parents or other in root.parents for other in roots[i + 1:]):
            raise RuntimeError('各安装测试组必须使用独立的新目录')
    if helper_root:
        helper_root = checked_fixture_root(helper_root, ROOT, packages=inputs, mode='unique')
        if any(helper_root == root or root in helper_root.parents for root in roots):
            raise RuntimeError('helpers 证据目录不能位于安装测试目录内')
    for prefix in ('MPVNET_LEGACY', 'MPVNET_MAINTENANCE'):
        package = packages[prefix + '_PACKAGE']
        catalog = json.loads((package / 'tools/legacy-releases.json').read_text(encoding='utf-8-sig'))
        releases = catalog['releases']
        if prefix == 'MPVNET_MAINTENANCE':
            releases = [next(release for release in releases if release['version'] == '0.2.0')]
        repo = Path(os.environ.get('MPVNET_LEGACY_RELEASE_REPO', ROOT))
        for release in releases:
            load_release_files(repo, release)
    before = runtime_hashes(packages['MPVNET_USER_UPGRADE_OLD_PACKAGE'])
    after = runtime_hashes(packages['MPVNET_USER_UPGRADE_NEW_PACKAGE'])
    if not before or not set(before) < set(after) or 'mpvnet-user.json' in after:
        raise RuntimeError('用户设置回归需要保留旧运行文件并新增文件的新包')


def unexpected_skips(result):
    unexpected = []
    for test, reason in result.skipped:
        variable = OPTIONAL_SKIPS.get(test.id())
        enabled = (os.environ.get(variable) == '1' if variable == 'MPVNET_TEST_PLAYLIST_WINDOWS'
                   else bool(os.environ.get(variable))) if variable else False
        if not variable or enabled:
            unexpected.append((test.id(), reason))
    return unexpected


def run(profiles, tests, *, suites=(), stream=None):
    classes = selected_classes(profiles, suites)
    selected = [test for test in tests if test.__class__.__module__ + '.' + test.__class__.__name__ in classes]
    if not selected:
        raise RuntimeError('所选测试组为空')
    result = unittest.TextTestRunner(stream=stream, verbosity=2).run(unittest.TestSuite(selected))
    extra_skips = unexpected_skips(result)
    summary = {'profiles': list(profiles), 'suites': list(suites), 'run': result.testsRun, 'failures': len(result.failures),
               'errors': len(result.errors), 'skipped': len(result.skipped),
               'skipReasons': [{'test': test.id(), 'reason': reason} for test, reason in result.skipped],
               'unexpectedSkips': extra_skips}
    print(json.dumps(summary, ensure_ascii=False))
    return 0 if result.wasSuccessful() and not extra_skips else 1


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--profile', action='append', choices=PROFILES, help='可重复指定测试组')
    parser.add_argument('--suite', action='append', choices=SUITES, help='可重复指定按改动领域选择的场景组合')
    parser.add_argument('--list', action='store_true', help='仅列出测试类与前置条件')
    args = parser.parse_args(argv)
    if not args.profile and not args.suite and not args.list:
        parser.print_help()
        return 0
    try:
        tests = inventory()
        profiles = list(dict.fromkeys(args.profile or ()))
        suites = list(dict.fromkeys(args.suite or ()))
        if args.list:
            default_list = not profiles and not suites
            for registry, names in ((PROFILES, list(PROFILES) if default_list else profiles), (SUITES, suites)):
                for name in names:
                    print(name + '：' + REQUIREMENTS[name])
                    for cls in registry[name]:
                        print('  ' + cls)
            if default_list:
                print('场景组合（使用 --list --suite <名称> 查看覆盖范围）：')
                for name in SUITES:
                    print('  ' + name + '：' + REQUIREMENTS[name])
            print('可选检查仅在对应环境变量显式配置后执行；结果不代表完整人工验收。')
            return 0
        preflight(profiles, suites=suites)
        return run(profiles, tests, suites=suites)
    except (RuntimeError, OSError, ValueError, KeyError, StopIteration, subprocess.CalledProcessError) as error:
        print('测试未启动：' + str(error), file=sys.stderr)
        return 2
