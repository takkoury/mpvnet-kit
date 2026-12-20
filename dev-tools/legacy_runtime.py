"""Preserve runtime paths required by the WPF legacy add-on migration.

Sources: 0.7.0 (034b2a2) and M5/0.7.1 (0dddf26), matching the receipt
fingerprints in src/installer/Core/LegacyInstallation.cs. Each path set
excludes .example files, as does the installer.

Current package membership remains in package-map.json. Ordinary new files
require no changes here. When adding legacy receipt support, record the new
historical set; dropping an old obligation requires a corresponding change to
the installer's accepted receipt versions or safe retirement behavior.
"""

_RELEASE = frozenset("""\
config/extensions/KitContextMenu/KitContextMenu.dll
config/fonts/modernz-icons.ttf
config/helpers/KitPlaylistInput.exe
config/helpers/KitPlaylistWindow.dll
config/helpers/KitSettings.exe
config/helpers/KitUpdate.exe
config/helpers/about-window.cs
config/helpers/about-window.ps1
config/helpers/capture-media.ps1
config/helpers/history-store.ps1
config/helpers/media-info-data.cs
config/helpers/media-info-view.cs
config/helpers/media-info-window.ps1
config/helpers/media-path-action.ps1
config/helpers/playlist-context-menu.cs
config/helpers/playlist-files.cs
config/helpers/playlist-input.cs
config/helpers/playlist-window-controls.cs
config/helpers/playlist-window.ps1
config/helpers/settings-chrome.cs
config/helpers/settings-close.cs
config/helpers/settings-controls.cs
config/helpers/settings-host.cs
config/helpers/settings-preview.cs
config/helpers/settings-shortcuts.cs
config/helpers/settings-storage.ps1
config/helpers/settings-window.cs
config/helpers/settings-window.ps1
config/helpers/shortcut-key-names.cs
config/helpers/shortcuts-window.ps1
config/helpers/update-check.cs
config/helpers/update-host.cs
config/helpers/update-window.cs
config/helpers/user-preferences-storage.cs
config/helpers/watch-later-store.ps1
config/input.conf
config/mpv.conf
config/mpvnet.conf
config/script-modules/bindings-data.lua
config/script-modules/feedback.lua
config/script-modules/history-data.lua
config/script-modules/mpvnet-paths.lua
config/script-modules/playlist-input.lua
config/script-modules/playlist-selector-data.lua
config/script-modules/properties-data.lua
config/script-modules/selector-menu.lua
config/script-modules/subtitle-lines.lua
config/script-modules/track-selector.lua
config/script-modules/user-settings.lua
config/script-modules/user-shortcuts.lua
config/script-modules/watch-later-data.lua
config/script-opts/bilibiliAssert.conf
config/script-opts/enhancement-controls.conf
config/script-opts/modernz.conf
config/script-opts/stats.conf
config/script-opts/thumbfast.conf
config/scripts/about-window.lua
config/scripts/audio-controls.lua
config/scripts/bilibiliAssert/Danmu2Ass.py
config/scripts/bilibiliAssert/LICENSE
config/scripts/bilibiliAssert/main.lua
config/scripts/capture-controls.lua
config/scripts/enhancement-controls.lua
config/scripts/feedback-osd.lua
config/scripts/media-info.lua
config/scripts/modernz.lua
config/scripts/motion-controls.lua
config/scripts/playback-feedback.lua
config/scripts/playlist-controls.lua
config/scripts/settings-options.lua
config/scripts/subtitle-controls.lua
config/scripts/thumbfast.lua
config/scripts/track-selection.lua
config/scripts/update-check.lua
config/scripts/user-settings.lua
config/scripts/user-shortcuts.lua
config/shaders/anime4k/Anime4K_AutoDownscalePre_x2.glsl
config/shaders/anime4k/Anime4K_AutoDownscalePre_x4.glsl
config/shaders/anime4k/Anime4K_Clamp_Highlights.glsl
config/shaders/anime4k/Anime4K_Restore_CNN_Soft_M.glsl
config/shaders/anime4k/Anime4K_Restore_CNN_VL.glsl
config/shaders/anime4k/Anime4K_Upscale_CNN_x2_M.glsl
config/shaders/anime4k/Anime4K_Upscale_CNN_x2_S.glsl
config/shaders/anime4k/Anime4K_Upscale_CNN_x2_VL.glsl
""".splitlines())

_M5_ADDITIONS = frozenset("""\
config/browser/external-player.user.js
config/browser/guide.html
config/browser/youtube-play-event.txt
config/helpers/system-http-proxy.ps1
config/script-modules/bilibili-catalog.lua
config/script-modules/bilibili-live.lua
config/script-modules/live-playback.lua
config/script-modules/network-resume.lua
config/script-modules/online-tracks.lua
config/script-modules/web-resume.lua
config/script-modules/web-source.lua
config/script-modules/youtube-catalog.lua
config/script-modules/ytdl-result.lua
""".splitlines())

LEGACY_RUNTIME_PATHS = {
    '0.7.0': _RELEASE,
    '0.7.1': _RELEASE | _M5_ADDITIONS,
}


def check_legacy_runtime_coverage(source, paths):
    """Require every accepted historical runtime path in a real source build."""
    # The module marks source trees carrying this compatibility contract. An
    # earlier WPF source tree also qualifies if it has the source build entry;
    # synthetic compiler fixtures may carry only installer input filenames.
    tools = source / 'dev-tools'
    earlier = ((source / 'src/installer/Core/LegacyInstallation.cs').exists() and
               (tools / 'build-package.py').exists())
    if not ((tools / 'legacy_runtime.py').exists() or earlier):
        return
    # Payload.BaseFiles consumes an ordinal config/ prefix; the selected asset
    # names use Windows case-insensitive matching. Legacy names are ASCII; use
    # ASCII case variants only, avoiding Unicode fold expansions like ß to ss.
    runtime = {name.lower() for name in paths if name.startswith('config/') and name.isascii()}
    missing = {}
    for version, required in LEGACY_RUNTIME_PATHS.items():
        for name in required:
            if name.lower() not in runtime:
                missing.setdefault(name, []).append(version)
    if missing:
        details = "; ".join(
            f"{name} ({', '.join(versions)})" for name, versions in sorted(missing.items()))
        raise ValueError('legacy add-on runtime coverage missing: ' + details)
