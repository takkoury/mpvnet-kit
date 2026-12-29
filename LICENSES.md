# Component licenses

本项目独立编写的代码、配置和公开文档采用根目录的 [MITNC-1.0 许可](LICENSE)。随包适用文件见下方清单。第三方组件及其派生修改遵循各自许可。菜单与弹幕扩展的源码分别位于源码仓库的 `src/context-menu/` 和 `src/danmaku/`，构建方法见 `CONTRIBUTING.md`。

| 组件 | 已保留的许可/说明 |
| --- | --- |
| 修改后的 ModernZ | 上游 LGPL-2.1；原导言与归属保留，见[许可](licenses/modernz/LICENSE)及[来源](licenses/modernz/NOTICE.md) |
| ModernZ 图标字体与上游图标 | [Material Symbols Apache-2.0](licenses/modernz/Material-Symbols-Apache-2.0.txt)、[Fluent MIT](licenses/modernz/Fluent-MIT.txt)，具体来源见 ModernZ notice |
| thumbfast | [MPL-2.0](licenses/thumbfast/LICENSE)及[来源](licenses/thumbfast/NOTICE.md) |
| Anime4K shader | 六份为 [MIT](licenses/anime4k/LICENSE)，两份 AutoDownscalePre 为 [Unlicense](licenses/anime4k/UNLICENSE)；文件头与[固定来源](licenses/anime4k/SOURCE.md)保留 |
| Bilibili 弹幕兼容组件 | 原[GPL许可证](config/scripts/bilibiliAssert/LICENSE)及文件头归属保留；本地兼容改动见源码 |
| 网络播放主界面 `assets/screenshots/overview.png` | 展示 [Pastel＊Palettes「TITLE IDOL」动画 MV](https://www.bilibili.com/video/BV1y34y1z7uu/) 的播放画面及 B 站弹幕。画面与弹幕归各自权利人所有，不在本项目 MITNC-1.0 适用清单内 |
| 含影视画面的界面演示图片 | `assets/screenshots/controls.png`、`assets/screenshots/playlist.png`、`assets/screenshots/subtitle.png`、`assets/screenshots/capture.webp` 包含 Ruri no Houseki 影视画面，源媒体权利归原权利人。这些图片不在本项目 MITNC-1.0 适用清单内 |
| 旧版快捷键窗口截图 `assets/screenshots/hotkey.png` | 由维护者提供，用于历史版本说明，未列入本项目 MITNC-1.0 适用清单 |
| 常用设置界面示意 `assets/screenshots/settings.png`、`assets/screenshots/settings-danmaku.png`、`assets/screenshots/settings-shortcuts.png` | 从本项目控件绘制，不含影视画面；采用本项目 MITNC-1.0 许可 |
| 音轨选择器示意 `assets/screenshots/selector.png` | 从本项目选择器 ASS 输出离屏渲染，使用合成轨道信息，不含影视画面；采用本项目 MITNC-1.0 许可 |
| 右键菜单示意 `assets/screenshots/context-menu.png` | 从真实宿主已打开的菜单控件离屏绘制，按实际屏幕坐标保留级联重叠；不含影视画面，采用本项目 MITNC-1.0 许可 |
| 下列独立自有文件 | [MITNC-1.0](LICENSE)；第三方文件与派生修改排除 |

离线安装 EXE 默认使用 WPF。安装器和维护程序的源码位于 `src/installer/`，旧版兼容启动器和网页播放适配器的源码分别位于 `src/player-launch/` 和 `src/web-player/`。这些自有代码和 `src/inno-installer/` 下的兼容向导脚本采用项目 MITNC-1.0 许可。兼容向导使用 Inno Setup，简体中文语言文件保留上游译者署名。完整包附有 `licenses/inno-6.7.4/LICENSE.txt`。

### 离线包中的上游材料

完整 EXE 随附 [mpv.net 官方 x64 portable ZIP](https://github.com/mpvnet-player/mpv.net/releases/tag/v7.1.2.0)。便携 ZIP 直接提供从同一上游归档展开的播放器。播放器及其内置组件由上游维护，原归属和适用许可保留。要单独查看许可和源码附件，可在命令行运行完整安装包，在文件名后加上 `--extract` 和一个尚不存在的本地目录绝对路径。上级目录须已存在。此操作只展开文件。

展开后的 `licenses/mpvnet-7.1.2.0/` 收录所选播放器源码的 License.txt、MediaInfo 25.10 的许可、.NET 10.0.1 的项目许可与 Windows 组件许可索引，以及 runtime 和 WPF 的第三方声明。各份原文的来源及摘要列在包内的 `manifest.json`。[mpv.net 对应源码](https://github.com/mpvnet-player/mpv.net/tree/96afc62165b5a1df186fc79c58813f37061ace9a) · [.NET Windows 组件许可索引](https://github.com/dotnet/core/blob/68f06e817742dfcce948f6c27233f6a0017525f5/license-information-windows.md)

同目录还收录了宿主内嵌的 CommunityToolkit.Mvvm 8.4.0、Microsoft.Xaml.Behaviors.Wpf 1.1.135 和 NGettext 0.6.7 的许可，以及 CommunityToolkit.Mvvm 随包提供的第三方声明。

宿主源码中的 NGettext.Wpf 声明为 LGPL-3.0-or-later。目录中附有该组件的版权归属、LGPLv3 和 GPLv3 正文。播放核心中可识别的 mpv 和 FFmpeg 源码版本见各自仓库。[NGettext.Wpf 项目记录](https://github.com/mpvnet-player/mpv.net/blob/96afc62165b5a1df186fc79c58813f37061ace9a/src/NGettext.Wpf/NGettext.Wpf.nuspec) · [mpv](https://github.com/mpv-player/mpv/tree/85bf9f4ff46cd45686cfe2fd22f49828877db5cb) · [FFmpeg](https://github.com/FFmpeg/FFmpeg/tree/272c273d30f737632e6630458ed36a0bdbfbc3fc)

完整离线包另含未修改的官方 Windows x64 程序 `yt-dlp.exe`（2026.11.23）。上游将 PyInstaller 打包的可执行文件按 GPL-3.0-or-later 分发。完整包的 `licenses/yt-dlp-2026.11.23/` 含项目 LICENSE 和完整第三方声明。源码、依赖说明与构建脚本可从对应版本取得。[发行附件及源码包](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.11.23) · [对应源码和构建说明](https://github.com/yt-dlp/yt-dlp/tree/2026.11.23) · [第三方许可](https://github.com/yt-dlp/yt-dlp/blob/2026.11.23/THIRD_PARTY_LICENSES.txt)

预配置版 External Player 基于上游 1.2.7（95f4502），保留 MIT 许可。kit 维护两站点的预设、安装范围与网页播放入口。内嵌的 pako 2.0.4 使用 MIT 和 zlib 许可。对应声明随包放在 `licenses/external-player-1.2.7/`。[External Player 上游](https://github.com/LuckyPuppy514/external-player/tree/95f4502b5b04af17d43a6cd864054e20870d660d)

完整离线包的 `licenses/optional-tools/` 另存以下组件的归属与许可。组件与源码附件的出处和 SHA-256 见包内的 `tools/portable-release.json`。

| 组件 | 分发材料 |
| --- | --- |
| FFmpeg 命令行程序 9.1 | GPL-2.0-or-later，静态链接 x264、libwebp、dav1d 和 zlib。包内 `upstream/sources/` 含五个项目的对应源码，许可目录保留各项目许可、libwebp 专利声明和交叉构建脚本。 |
| Python 3.13.15 嵌入式发行版 | Python Software Foundation 提供的原始 Windows amd64 ZIP，保留其中的 LICENSE.txt。 [Python 发行页面](https://www.python.org/downloads/release/python-31315/) |
| Deno 2.9.8 | 保留官方 Windows x64 ZIP、MIT 原文及依赖声明。Rust crate 声明取自该版本 Cargo.lock 所列的校验通过的源码包，另含所用 Rust 标准库、TypeScript、Node 和 Undici 声明。 [Deno 发行页面](https://github.com/denoland/deno/releases/tag/v2.9.8) |
| URL Scheme Handler 1.0.4 | 安装网页组件时，WPF 安装器从上述 Python 原始 ZIP 提取微软的 `vcruntime140.dll` 至 Handler 目录。该文件的 Microsoft Distributable Code 条款见 ZIP 内的 LICENSE.txt。保留官方原始 EXE、MIT 原文、Rust 标准库声明及从 EXE 中识别的版本化 crate 声明。 [URL Scheme Handler 发行页面](https://github.com/LuckyPuppy514/url-scheme-handler/releases/tag/v1.0.4) |

## MITNC-1.0 适用文件

以下清单对应完整离线包 `manifest.json` 中 `component` 为 `author` 的文件。第三方组件的归属见上文。后续新增或移植代码必须重新核对来源，不能仅凭路径推断许可。

- `.gitattributes`
- `config/scripts/update-check.lua`
- `config/helpers/update-check.cs`
- `config/helpers/update-window.cs`
- `config/helpers/update-host.cs`
- `config/helpers/KitUpdate.exe`
- `config/helpers/settings-host.cs`
- `config/helpers/KitSettings.exe`
- `config/helpers/playlist-input.cs`
- `config/helpers/playlist-files.cs`
- `config/helpers/playlist-window-controls.cs`
- `config/helpers/playlist-context-menu.cs`
- `config/helpers/KitPlaylistWindow.dll`
- `config/helpers/KitPlaylistInput.exe`
- `config/script-modules/playlist-input.lua`
- `config/script-modules/web-source.lua`
- `config/script-modules/web-resume.lua`
- `config/script-modules/bilibili-live.lua`
- `config/script-modules/live-playback.lua`
- `config/script-modules/online-tracks.lua`
- `config/script-modules/network-open.lua`
- `config/script-modules/network-resume.lua`
- `config/script-modules/ytdl-result.lua`
- `config/script-modules/bilibili-catalog.lua`
- `config/script-modules/youtube-catalog.lua`
- `.gitignore`
- `CHANGELOG.md`
- `Install.cmd`
- `LICENSE`
- `LICENSES.md`
- `README.md`
- `assets/screenshots/settings.png`
- `assets/screenshots/settings-danmaku.png`
- `assets/screenshots/settings-shortcuts.png`
- `assets/screenshots/selector.png`
- `assets/screenshots/context-menu.png`
- `config/script-opts/stats.conf`
- `config/script-modules/playlist-selector-data.lua`
- `config/script-modules/selector-menu.lua`
- `config/script-modules/properties-data.lua`
- `config/script-modules/bindings-data.lua`
- `config/script-modules/subtitle-lines.lua`
- `config/script-modules/watch-later-data.lua`
- `config/helpers/watch-later-store.ps1`
- `config/script-modules/history-data.lua`
- `config/helpers/history-store.ps1`
- `config/helpers/capture-media.ps1`
- `config/helpers/media-info-window.ps1`
- `config/extensions/KitContextMenu/KitContextMenu.dll`
- `config/extensions/KitDanmaku/KitDanmaku.dll`
- `config/extensions/KitDanmaku/KitDanmaku.Native.dll`
- `config/helpers/media-info-data.cs`
- `config/helpers/media-info-view.cs`
- `config/scripts/media-info.lua`
- `config/helpers/media-path-action.ps1`
- `config/helpers/system-http-proxy.ps1`
- `config/browser/guide.html`
- `config/browser/youtube-play-event.txt`
- `config/helpers/playlist-window.ps1`
- `config/scripts/user-shortcuts.lua`
- `config/script-modules/user-shortcuts.lua`
- `config/helpers/shortcuts-window.ps1`
- `config/helpers/shortcut-key-names.cs`
- `config/helpers/user-preferences-storage.cs`
- `config/script-modules/user-settings.lua`
- `config/scripts/user-settings.lua`
- `config/scripts/settings-options.lua`
- `config/helpers/settings-storage.ps1`
- `config/helpers/settings-window.ps1`
- `config/helpers/settings-window.cs`
- `config/helpers/about-window.cs`
- `config/helpers/about-window.ps1`
- `config/scripts/about-window.lua`
- `config/helpers/settings-controls.cs`
- `config/helpers/settings-shortcuts.cs`
- `config/helpers/settings-chrome.cs`
- `config/helpers/settings-close.cs`
- `config/helpers/settings-preview.cs`
- `config/input.conf`
- `config/mpv.conf`
- `config/mpvnet.conf`
- `config/script-modules/mpvnet-paths.lua`
- `config/script-opts/bilibiliAssert.conf`
- `config/script-opts/enhancement-controls.conf`
- `config/script-opts/modernz.conf`
- `config/script-opts/mpvnet-local.conf.example`
- `config/script-opts/thumbfast.conf`
- `config/scripts/capture-controls.lua`
- `config/scripts/enhancement-controls.lua`
- `config/scripts/motion-controls.lua`
- `config/scripts/audio-controls.lua`
- `config/scripts/feedback-osd.lua`
- `config/script-modules/feedback.lua`
- `config/scripts/playback-feedback.lua`
- `config/scripts/playlist-controls.lua`
- `config/scripts/subtitle-controls.lua`
- `config/script-modules/track-selector.lua`
- `config/scripts/track-selection.lua`
- `docs/configuration.md`
- `docs/features.md`
- `docs/installation.md`
- `docs/standard-installation.md`
- `docs/addon-installation.md`
- `docs/portable-installation.md`
- `docs/legacy-installation.md`
- `docs/inno-installation.md`
- `licenses/optional-tools/build-ffmpeg.sh`
- `tools/KitPlayerLaunch.exe`
- `tools/KitWebPlayer.exe`
- `tools/browser-connection.psm1`
- `tools/check-dependencies.ps1`
- `tools/clean-install.psm1`
- `tools/common.psm1`
- `tools/optional-tools.psm1`
- `tools/inno-maintenance.ps1`
- `tools/install.ps1`
- `tools/portable-install.psm1`
- `tools/portable-release.json`
- `tools/installer.ps1`
- `tools/installer-home.psm1`
- `tools/installer-location.ps1`
- `tools/installer-shortcuts.psm1`
- `tools/installer-ui.cs`
- `tools/restore.ps1`
- `tools/legacy-releases.json`
- `tools/legacy-install.psm1`
- `tools/prepare-legacy.ps1`
- `tools/maintenance.psm1`
- `tools/maintain.ps1`

## 源码仓库中的开发文件

自有的 `AGENTS.md`、`CONTRIBUTING.md`、`docs/architecture.md`、`dev-tools/` 中的开发脚本与清单、`tests/` 中的测试代码与说明采用 MIT。其中 `dev-tools/build-ffmpeg.sh` 同时作为 FFmpeg 的构建说明随包提供，路径见上方清单。

`tests/fixtures/native-menu.json` 是 mpv.net 原生命令名称的测试快照，来源保留在该文件的 `source` 字段中。快照未包含上游实现源码。第三方运行代码、许可及演示素材按本页前述范围处理。
