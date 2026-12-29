# 回归检查

从代码仓库根目录运行。测试沿用 Python 标准库 unittest；播放器逻辑使用真实源码和合成输入，安装测试只写显式指定的仓外夹具，不读取个人播放器配置。

## 按改动选择验证

```powershell
python -B dev-tools/run-tests.py --list
python -B dev-tools/run-tests.py --profile core
```

无参数只显示帮助。原有四个 `--profile`（`core`、`lua`、`helpers`、`install`）是完整测试类归组。`--suite` 按改动领域选择跨组场景。两个参数均可重复指定或混用，同一测试只执行一次。无筛选的 `--list` 列出完整归组及场景组合，指定组合可查看其确切测试类和前置条件，均不执行测试。

```powershell
python -B dev-tools/run-tests.py --list --suite installer
python -B dev-tools/run-tests.py --suite settings
python -B dev-tools/run-tests.py --profile core --suite network
```

| 改动领域 | 建议入口 | 主要条件与证据边界 |
| --- | --- | --- |
| 开发工具、包清单、文档链接、菜单清单、弹幕转换 | `--profile core` | Python 标准库与 Git。不验证真实播放器界面 |
| WPF 安装器、便携 ZIP、标准安装、加装及便携维护事务、Windows 外壳 | `--suite installer` | Windows PowerShell、Git（含 0.7.0/M5 固定历史）、本地 .NET 10 SDK 与 Framework 4.7.2 引用程序集。合成附件和外壳计划 |
| 旧 PowerShell 安装路径、旧版备份、旧收据维护、兼容窗口及旧启动入口 | `--suite installer-legacy` | 原 `install` 组的全部条件（见下文），并需 PATH 中的 powershell.exe 与 .NET Framework（含系统 csc）以执行旧启动和隐藏窗口检查 |
| 常用设置、快捷键、用户配置保存及设置窗口 | `--suite settings` | Lua 5.1、Windows PowerShell（含 PATH）与 Framework/WPF 运行环境。合成存储和隐藏窗口 |
| 升级 mpv.net、调整快捷键动作目录或修改命令快照 | [上游快捷键对照](#上游快捷键对照) | 需对应版本的 `InputHelp.cs` 和 Lua 5.1。合并前必须确认对照用例实际通过 |
| 网页接手、粘贴输入和返回网页 | `--suite web-handoff` | Lua 5.1、Git、Windows PowerShell、系统 csc、本地 .NET 10 SDK 与 Framework 4.7.2 引用程序集。浏览器部分单独运行 |
| 网络选轨、回到网页、直播重进、点播恢复、在线队列及相关控制栏行为 | `--suite network` | 已有 Lua 5.1 共享库。使用合成站点响应与调用替身 |
| 重载时的媒体身份、暂停、标记和断点恢复 | `--suite playback-core` | 已有宿主的 libmpv。生成静音样片，断流用例只监听本机回环地址 |
| 控制栏、字幕、播放反馈、快捷键及队列的全部 Lua 回归 | `--profile lua` | Lua 5.1。真实 mpv 输入派发及视觉效果另行验收 |
| 截图导出、播放列表、设置及其他 Windows helper 的全部回归 | `--profile helpers` | Windows PowerShell、Git 与固定旧发行历史、本地 .NET 10 SDK、Framework 4.7.2 引用程序集。Playlist 专用 libmpv 和证据目录 |

执行器先预检所选测试需要的条件，再运行测试。缺少必要条件、失败或意外跳过都会返回非零。返回零只表示此次所选测试通过。末尾摘要列出本次组及场景组合、执行、失败、跳过数量及原因。新增测试类必须归入一组，发现遗漏、重复归组或场景组合引用无效测试类时入口会停止。

### 独立弹幕

`core` 检查本地转换与包内两份 DLL 的配对。在 x64 Native Tools 命令行的全新仓外测试目录里，可独立检查文字间距、混合字形的行高、极小窗口的保护区域、同向追尾、逆向滚动、固定弹幕、暂停、倍速、定位及输入校验。把示例源码路径换成本机检出。

```powershell
cl.exe /nologo /std:c++20 /utf-8 /EHsc /permissive- /W4 /WX /MT D:/src/mpvnet-kit/tests/danmaku/timeline.cpp /Fe:timeline.exe
./timeline.exe
```

图形与宿主兼容性需要单独验证。使用生成包和隔离播放器，核对窗口缩放、全屏、暂停、定位、变速、切集和关闭。用低帧率素材分别观察视频和弹幕的运动，比较开启前后的音画同步、处理选项与丢帧。用微软雅黑和楷体对照“来了！”和“来了！😀”，检查较高的字形能完整显示且不压住下一行。在显示区域放不下一整行时，检查普通弹幕不会挤入字幕预留区。遮挡、字幕共存、缺少原生组件与真实观看感受需另行记录。

### 上游快捷键对照

升级 mpv.net 时，取目标版本对应提交的 `src/MpvNet/InputHelp.cs`。只调整快捷键动作目录或命令快照时，使用当前锁定的播放器版本，可从[原生命令快照](fixtures/native-menu.json)的 `source` 字段找到对应源码。不要直接取上游默认分支的最新版。

将示例路径换成本机已有文件的绝对路径，在仓库根目录运行以下命令。

```powershell
$env:MPVNET_TEST_LUA51 = 'C:/path/to/lua51.dll'
$env:MPVNET_NATIVE_INPUT_HELP = 'C:/path/to/mpv.net/src/MpvNet/InputHelp.cs'
python -B dev-tools/run-tests.py --profile core --profile lua
```

确认整组通过，且 [`test_native_snapshot_matches_cached_upstream_getdefaults`](test_user_shortcuts.py) 显示 `ok`。日常 CI 允许该项跳过，但 `skipped` 不能作为本次维护的通过依据。在验收记录中写明 mpv.net 版本、上游提交号和对照结果。

这项测试比较上游默认命令集合与仓库记录的菜单命令及纯键盘命令。若有差异，先核实命令增删、改名或源码格式变化，再按需更新快照、来源和动作映射，重新运行检查。升级时还要人工比较新旧版本的默认按键，命令不变时仅改键位不会触发此项失败。

### 标准安装、加装与便携安装

安装器的默认维护回归使用以下组合。

```powershell
python -B dev-tools/run-tests.py --suite installer
```

该组合包含 [包清单与打包](test_package_build.py)、[WPF 构建输入与流程](test_standard_package.py)、[便携 ZIP](test_portable_zip.py)、[Windows 外壳](test_standard_shell.py) 和 [安装生命周期](test_standard_lifecycle.py)。构建测试模拟编译与打包的边界。外壳及生命周期测试实际编译相应 C# 核心。使用本地 Windows PowerShell、.NET 10 SDK、Framework 4.7.2 引用程序集以及含固定 0.7.0/M5 历史的 Git 仓库。测试在系统临时目录（须位于源码和个人播放器之外）自行创建合成资料，无需发行附件、预先生成包、libmpv 或 Playlist 证据目录。加装的嵌套维护夹具会核对实际路径长度。系统临时目录过长时，先将本次进程的 `TEMP`、`TMP` 指向一个较短的全新仓外目录。完整发行 EXE 构建及真实 WPF 窗口仍按开发说明验证。

外壳测试不登记应用。生命周期测试编译实际核心，使用全新的仓外临时目录、合成 ZIP 和进程内的模拟登记。它覆盖两次中断恢复、外部改动、移除和重装、缓存缺失、清理白名单及命令行预览。测试替身不在正式构建输入中。另按[开发说明](../CONTRIBUTING.md)使用隔离的 Windows 标准账户检查真实应用登记、实际双击、网页选择、修复、升级和卸载后的残留。

[加装场景](fixtures/addon_lifecycle.cs)复用相同引擎与模拟环境。检查两次更新后恢复首次原件、组件移除后再接管、单文件修复、登记与缓存开关、配置占用、旧版操作标记、过期窗口及中断恢复。所有路径均位于测试目录，用户的 Roaming、环境配置及登记由测试替身代替。

[便携版场景](fixtures/portable_lifecycle.cs)检查按所在目录管理、搬动和复制、原路径复用、无缓存修复与移除、跨实例占用、网页关联与快捷方式的归属，以及中断后的恢复。换盘用例用两个独立安装轮流使用同一目录模拟相同盘符。外壳测试另核验启动器从自身位置定位播放器和配置。实际移动介质、换电脑和 Windows 登记仍需在相应环境中验收。

[旧版接续](fixtures/legacy_lifecycle.cs)从 0.7.0 和 M5 对应提交生成真实配置。浅克隆可用 `MPVNET_LEGACY_RELEASE_REPO` 指向包含历史的本地仓库。统一入口在固定历史缺失时拒绝启动。[撤回更新](fixtures/undo_update.cs)检查版本差异备份、原件、缺失组件补件和恢复边界。[网页切换](fixtures/web_switch.cs)检查不同安装的指向、取消预览、来源变化和中断恢复。每个生命周期测试使用独立的 Windows 互斥量，真实协议、系统设置及界面操作另在隔离机验收。

### 真实核心重载回归

修改重载、选轨、断点传递或播放钩子顺序时，在 Lua 回归外另跑以下检查。

```powershell
$env:MPVNET_TEST_LIBMPV = 'C:/path/to/libmpv-2.dll'
python -B dev-tools/run-tests.py --suite playback-core
```

[PlaybackCore](test_playback_core.py) 每个场景在独立子进程中加载指定的播放核心，使用全新临时目录、合成 WAV 和空音视频输出。仅运行这一组合时无需额外的 Lua 库、SDK 或播放列表证据目录。使用与项目宿主一致的 64 位 Python 和带 Lua 支持的核心。

[核心夹具](fixtures/playback_core.py) 通过真实脚本绑定请求重载。它核对同项、同路径新项、其他路径、退到空闲和再次暂停时的队列身份、Mark 与 A/B。在线选轨由[探针](lua/playback_core.lua)提供合成的取流信息和视频高度，实际重开与失败回退由核心和生产脚本执行。两项断流检查通过 `127.0.0.1` 随机端口中断传输，核对额外重开或空闲重试后的恢复位置、播放前进及自然结束后的正常重播。这些场景不验证公网服务、真实画质或窗口效果。

### 网络播放回归

```powershell
$env:MPVNET_TEST_LUA51 = 'C:/path/to/lua51.dll'
python -B dev-tools/run-tests.py --suite network
```

分享链接、网页接续和断流重试见 [NetworkPlayback](test_network_playback.py) 与 [WebResume](test_web_resume.py)。前者也覆盖直播状态、过期回调及选轨再次重载时的断点。片单展开与队列身份见 [PlaylistInputController](test_playlist_input_controller.py)，在线选轨、回退和跨集沿用见 [OnlineTracks](test_online_tracks.py) 与 [TrackSelection](test_track_selection.py)，在线画质和网页返回入口见 [ResponsiveOsc](test_responsive_osc.py)。场景均在真实 Lua 源码上使用合成的站点返回值与播放器调用替身。

涉及剪贴板文案识别的改动另用实际 C# [PlaylistInput](test_playlist_input.py) 定向回归，需本地 .NET 10 SDK 与 Framework 4.7.2 引用程序集。

```powershell
python -B -m unittest discover -s tests -p test_playlist_input.py -v
```

### 网页接手与返回

修改站点规则时，先在[共同样例](fixtures/web_handoff.json)中写明页面原址、网页交给播放器的网址、协议能否直接接收原址、来源信息和返回目标。普通粘贴应保留原址，网页脚本可清理参数，协议只接收允许的格式。

```powershell
$env:MPVNET_TEST_LUA51 = 'C:/path/to/lua51.dll'
python -B dev-tools/run-tests.py --suite web-handoff
node tests/fixtures/browser_handoff.mjs 'C:/path/to/chrome.exe' 'D:/Builds/new-browser-evidence'
```

第一条测试命令复用 [InstallLauncher](test_install_launcher.py)、[PlaylistInput](test_playlist_input.py) 和 [WebResume](test_web_resume.py)，覆盖协议接收、两种粘贴入口、来源解析与返回网页。协议登记和接收进程均由夹具替代。

第二条命令需要已有 Node.js 22+、Chromium 和新的仓外证据目录。[浏览器夹具](fixtures/browser_handoff.mjs)在合成页面上执行实际用户脚本，核对点击后交出的参数以及应拒绝或不显示按钮的场景。修改指南时另用 [browser_guide.mjs](fixtures/browser_guide.mjs)，需 Windows PowerShell。真实站点、系统协议关联及实播效果仍按改动另行验收。

## 右键菜单扩展

core 检查包含扩展构建输入、单文件宿主提取边界、仓外输出保护、菜单能力和受管 DLL 的源码摘要；这些检查只需 Python。修改 WPF 扩展时另运行：

```powershell
python -B dev-tools/test-context-menu.py --assembly config/extensions/KitContextMenu/KitContextMenu.dll --output D:/Builds/menu-wpf-check
```

此入口需要 Windows 与本地 .NET 10 SDK，离线构建独立 STA 检查程序，通过 `Assembly.LoadFile` 读取真实运行 DLL。它验证模板、动态容器继承、原点击保留、状态标记、已应用快捷键/空绑定/回退、资源隔离及卸载恢复，不加载宿主程序集或打开可见窗口。缺少 SDK 时不能将该层写成通过；输出目录须全新且在仓外。

真实宿主验证仍须使用独立配置和合成媒体，核对扩展加载、动态菜单、设备记忆、近期文件及原命令；不得读取个人历史。原生鼠标/键盘、焦点、屏幕边缘与跨 DPI 的可见试用另记。

## Lua 与 helper 条件

`PlaylistWindowBuild`归入core，检查控件DLL与固定源码摘要、输出隔离及拒绝过期资产；`PlaylistWindowCompilation`归入helpers，用已有SDK构建并隐藏加载实际DLL。原几何／悬停／键位／父窗fixture直接读取`playlist-window-controls.cs`，不再从PS中截取inline C#。`PlaylistContextMenuTests`实际编译控件和菜单，验证分组、目标ID、使能、快捷提示及菜单重复键交接，离屏绘制不显示窗口。`PlaylistWindow`另覆盖真实PS事件接线、空态搜索和IPC退出；可见右键定位、键盘导航和首开体感由用户试用。

`PlaylistFiles`归入helpers，要求显式设置`MPVNET_TEST_LIBMPV`为已有宿主`libmpv-2.dll`的绝对路径，不下载或安装播放器。检查实际隔离core的列表读取、HLS／嵌套／网络边界、完整队列UTF-8导出、路径策略、目标冲突及原子保存；以本地监听器核对不联网，以真实进程核对detached结果、取消和父退出清理。Lua保存对话框／写入生命周期由`PlaylistInputController`覆盖；实际mpv退出时的独立writer另用仓外核心探针验证。UI选择器在自动检查中注入输入，真正的覆盖确认、焦点及键鼠需用户试用。

`PlaylistInputController`归入lua，执行完整文件输入模块，检查打开／追加、异步请求失效、取消、完整队列身份及不改变暂停状态。`PlaylistInput`归入helpers，需要已有本地.NET 10 SDK和.NET Framework 4.7.2引用，编译实际C#后用合成文件与注入输入源验证混排、路径去重、字幕、原生格式边界、stdout结果和父退出；不读写个人剪贴板、不打开桌面文件对话框。`PlaylistInputBuild`归入core，只用Python检查运行EXE摘要、输出隔离和构包拒绝过期资产；`PlaylistInputCompilation`归入helpers，实际运行构建工具与最终EXE。日常包构建不需要SDK。实际系统文件对话框的owner、焦点和键鼠体验由隔离试用另验。

`InstallLauncher` 归入 helpers，在全新仓外夹具调用实际 `Install.cmd`，以缺失或合成的 PowerShell 安装器检查中文输出、退出码和暂停路径。覆盖 437、936、65001 代码页及中文和空格路径，核对返回后恢复原代码页。网页启动用例用 .NET Framework 编译器编译实际适配器源码与[测试入口](fixtures/web_player_probe.cs)，模拟浏览器同时传入 `Path` 和 `PATH`，检查子进程收到的配置目录和完整网址。该用例不读写系统协议注册，不启动真实播放器。

`FeedbackOSD`归入lua，覆盖短消息替换与旧计时器失效、导出／字幕状态并存与终止、原生外部消息不被清除或重发、用户OSD原值和外部修改所有权、控制台／选择器／OSD等级让出及退出清理。字幕与Capture原有回归另检查状态发布；真实核心与合成任务检查不等同编码／剪贴板或实际屏幕观感验收。

`FeedbackClient`直接加载完整反馈Module，验证语义时长、每次发送的就绪／回退、原文字与返回值、不发送非法类别，以及原wire秒数和固定槽顺序。调用者夹具同样加载真实模块，不再从播放器脚本中截取私有发送函数。

`DanmakuFailureFeedback`另覆盖弹幕加载状态的成功／失败／取消、替换请求旧回调、完成前次字幕槽被占、赋值失败不报成功和可选日志OSD的路径隔离。另测次字幕换轨后归还临时设置、延迟启动与重试、跨集开关确认、预览撤销和临时文件被占用时的清理。转换与下载只使用合成结果，不联网。`ThumbnailFeedback`执行缩略图启动失败回调，核对协调器／原生回退及Windows兼容宿主提示完整性。ModernZ回归使用UTF-8边界验证中文省略、原因折行和原有命中几何，真实libass测宽与窗口观感分别留证。

`PlaylistSelectorData`归入lua，覆盖真实队列ID0/重复/替换、标题模式、重排定位、删除失效与释放输入后的再次索引解析；`SubtitleSelector`检查当前项初始可见、动态焦点、路径搜索与媒体OSD控制字符中和。真实核心另用合成文件验证重排后播放、当前项重播、长队列和空态，不读取个人播放列表。

`SelectorMenu`归入lua，覆盖17项固定目标、媒体动态条件、稳定ID、旧动作失效、子面板重入和失败重试；`SubtitleSelector`检查动态菜单焦点/命中与按住Enter交接。实际设置窗口、浏览器和原生队列不由此测试自动打开；真实核心只验证本批内部选择器交接。

`PropertiesData`归入lua，覆盖false/0/空值、原生数组/普通map、路径排序去重、循环/大小限制、日志级别借用与恢复、快照展示和OSD转义。`SubtitleSelector`验证属性名/值搜索、预览与大快照无多余编号测量。真实核心证据只采集合成环境与公开配置生成的属性，测试不导出个人完整属性集合。

`BindingsData`归入lua，执行数据模块与控制器，覆盖原生绑定优先级、ignore遮挡、改绑拒绝、输入恢复顺序和命令重入。真实核心检查只注册本批合成的音量/倍速/选择器命令，不执行个人绑定；`SubtitleSelector`另验证命令查找、提示和重复Enter防护。

`SubtitleLines`归入lua，同时执行字幕行数据模块和控制器源码，覆盖FFmpeg流映射、同秒文本/时间对应、延迟、异步取消/超时与旧回调；`SubtitleSelector`验证章节式布局、首次定位及参考标记更新不打断查找。真实FFmpeg提取和mpv跳转仍以隔离合成素材核心检查补充，mock不代表网络或所有字幕格式可读。

`WatchLaterData`归入lua，覆盖保存文件首行解析、mtime排序、目录及快照边界；`WatchLaterStore`归入helpers，使用合成目录验证只读扫描、部分失败、非法文本与数量／大小限制。控制层的目录变化、恢复关闭和旧回调由`TrackSelection`覆盖，真实进度恢复另用播放器核心及合成媒体验证。

播放历史的`HistoryData`归入lua，检查JSON行解析、去重和路径／日期边界；`TrackSelection`与`SubtitleSelector`分别验证会话、异步回调、快照重查和清空确认输入。`HistoryStore`归入helpers，使用仓外合成文件验证真实PowerShell文件锁、摘要冲突、清空和失败保留，不接触个人历史。

常用设置基础的 `UserSettings` 归入 lua，覆盖原文补丁、两实例生效、异步通知顺序、媒体代次、手动覆盖及失败恢复；`SettingsStorage`、`SettingsWindow` 归入 helpers，分别验证真实文件保存与 WPF 控件／草稿状态。窗口检查默认不显示，不等同于真实键鼠、观感或跨 DPI 验收。

`SettingsDisplay` 同属 lua，执行实际 ModernZ 的显隐、暂停及临时显示代码，覆盖续期、超时、手动显隐和媒体切换。`SettingsWindow` 另检查预览与保存区在宽窄窗口中不重叠。DWM 实际画面是否包含字幕与控制栏仍须用隔离播放器观察，不能由这些替身测试代替。

设置及快捷键的一次完整定向回归可使用 `--suite settings`，包括上述 Lua 控制层及用户偏好、存储、快捷键窗口、内嵌快捷键面板、关闭、标题栏和预览几何。预编译资产及用户文件排除项由 `SettingsBuild`、`UserPreferencesExport` 覆盖。该组合使用已有 Lua 库及 Windows PowerShell/WPF，无需本地 .NET SDK、libmpv 或 Playlist 证据目录。修改预编译资产时的实际重建仍按开发说明执行。

设置窗口预编译资产由core中的`SettingsBuild`检查源码摘要、过期／缺失输入、输出路径隔离及打包不调用SDK。设置Lua回归另检查直接EXE启动、重复打开共享会话、保存仍走原storage helper以及EXE缺失的源码回退。设置`MPVNET_TEST_SETTINGS_EXECUTABLE`为已构建EXE的绝对路径后，`SettingsWindow`同一组隐藏WPF断言直接运行该EXE；非法路径会失败，不静默退回源码。`window_ipc.ps1 -Editor Settings -SourcePath <EXE> -Mode ClientClose/ParentExit`验证预编译入口的实际就绪、关闭、错误token和父退出；源入口原有IPC检查保留。

预备回归覆盖单一隐藏会话、订阅前打开、正确／错误token、重建不复用草稿、静默且有界的失败以及退出清理。WPF验证模式不创建设置HWND，原生Hidden预备及真正显示另由隔离宿主验证。`window_ipc.ps1 -Editor Settings -SourcePath <settings-window.ps1> -Mode QueuedClientClose`只用于源码探针：停用维护Timer并在Run前写入多于64条消息，验证事件驱动读取、批次续跑及关闭序号；该测试开关不进入正式程序。

```powershell
# 使用本机已有的 Lua 5.1 库，不由测试下载或安装。
$env:MPVNET_TEST_LUA51 = 'C:/path/to/lua51.dll'
$env:MPVNET_TEST_LIBMPV = 'C:/path/to/libmpv-2.dll'
# 可以是已有仓外证据根；每轮自动建立新的唯一子目录。
$env:MPVNET_TEST_PLAYLIST_ARTIFACTS = 'C:/Temp/mpvnet-kit-checks/playlist'
python -B dev-tools/run-tests.py --profile lua --profile helpers
```

helpers 全组也需要 Git 的固定旧发行历史（见安装回归）、本地 .NET 10 SDK 与 Framework 4.7.2 引用程序集，以及 PATH 中的 Git 和 `powershell.exe`，与现有 helper 用例的实际调用一致。Lua 路径无效或库不兼容会在夹具创建前报错。

下表列出允许跳过的用例及其可选条件。运行结果会列出实际跳过的项目。

| 可选条件 | 用例／作用 |
| --- | --- |
| `MPVNET_TEST_MEDIAINFO` | `MediaInfoDataTests.test_native_report_matches_default_mediainfo_inform` 使用已有的 MediaInfo.dll 对照原生报告 |
| `MPVNET_NATIVE_INPUT_HELP` | 指定已有的 `InputHelp.cs`。日常可省略，升级 mpv.net、调整快捷键动作目录或修改命令快照时按[上游快捷键对照](#上游快捷键对照)执行 |
| `MPVNET_TEST_FFMPEG` | `CaptureOutputs.test_real_encoders_save_only_selected_file_and_remove_intermediate`、`test_commit_and_clipboard_failure_leave_existing_files_untouched`；指定已有 FFmpeg，执行短合成视频编码，使用 NoClipboard |
| `MPVNET_TEST_PLAYLIST_WINDOWS=1` | `PlaylistWindow.test_owned_window_visible_edges`；短暂显示自有窗口，检查跟随和边缘位置 |

修改 Capture 编码行为时应配置 FFmpeg 后运行。显式提供但无效的文件路径不会降为可选跳过。所有其他跳过（包括整组因缺依赖跳过）都不能作为成功。

## 安装维护条件

更新检查的`UpdateController`归入lua，覆盖启动设置、显式唤回、禁用、退出与迟到请求；`UpdateCheckTests`归入helpers，通过注入的传输验证版本／官方响应、跨实例节流和通知状态，并检查预编译窗口的只读构造与请求校验。网络夹具不使用个人配置，也不把替身响应当作真实GitHub连通性证据。正式的窗口焦点、全屏显示和观感仍需隔离宿主及用户体验确认。

`installer-legacy` 专门验证保留的旧版 PowerShell 安装、备份、维护事务和用户设置升级，并执行旧 `Install.cmd` 启动及 WinForms 隐藏窗口检查。原有 `--profile install` 仍只选择四个旧安装维护类。先按[开发说明](../CONTRIBUTING.md#生成测试包)用 `build-package.py` 生成新的仓外配置包。旧版备份、维护与用户设置升级测试使用占位播放器。完整离线 EXE 的展开目录会核对真实播放器，不能用于这三组测试。

用户设置升级要求新包保留旧包的运行文件并增加新文件。旧包可从 v0.3.0 的发行提交直接展开，或用 v0.4.0 提交中的构包工具和清单生成。分别验证两版时请更换夹具根目录，不能指向个人配置目录。

```powershell
# 四个 ROOT 都必须尚不存在，且彼此独立、与所有输入包分离。
$env:MPVNET_INSTALL_TARGET_ROOT = 'C:/Temp/mpvnet-kit-checks/run-01/targets'
$env:MPVNET_LEGACY_ROOT = 'C:/Temp/mpvnet-kit-checks/run-01/legacy'
$env:MPVNET_LEGACY_PACKAGE = 'C:/Temp/mpvnet-kit-trial/package'
$env:MPVNET_MAINTENANCE_ROOT = 'C:/Temp/mpvnet-kit-checks/run-01/maintenance'
$env:MPVNET_MAINTENANCE_PACKAGE = 'C:/Temp/mpvnet-kit-trial/package'
$env:MPVNET_USER_UPGRADE_ROOT = 'C:/Temp/mpvnet-kit-checks/run-01/user-upgrade'
$env:MPVNET_USER_UPGRADE_OLD_PACKAGE = 'C:/Temp/mpvnet-kit-old-package'
$env:MPVNET_USER_UPGRADE_NEW_PACKAGE = 'C:/Temp/mpvnet-kit-trial/package'
python -B dev-tools/run-tests.py --suite installer-legacy
```

`MPVNET_LEGACY_RELEASE_REPO` 默认当前仓库；仅在使用另一份完整历史副本时指定。测试按 `tools/legacy-releases.json` 中的固定提交读取并核对旧文件，不联网拉取历史。预检会确认输出目录不在本仓库及工作树内、不经过链接，也不与输入包重叠；各组保留自己的文件／目录快照断言及 stdout、stderr 证据。

重跑必须换用新的 ROOT，不能清空旧证据目录。硬中断测试只终止自身测试进程；用户播放器和真实配置不作为夹具。

`UserSettingsUpgrade`保留旧安装／还原命令的回归，另从旧包自己的安装记录出发，经候选包的`maintain.ps1`完成检查、更新、保存和还原。检查包内升级告知完整进入JSON及中文文本输出，缺少确认校验值或使用过期还原校验值时拒绝写入；实际调用已安装的保存helper，逐字核对个人JSON、未知字段、本机路径和其他未受管文件。还原恢复旧运行文件及原收据，同时保留更新后独立保存的偏好。运行中播放器枚举只在夹具进程内替换，不启动占位播放器。

## 窗口与完整发现

在 Windows 上运行 `python -B tests/fixtures/portable_resolver.py <候选安装程序.exe> <已有的仓外输出目录>`，可从实际 EXE 解包，在新建的隔离子目录验证 yt-dlp 的离线补装、已有副本保留、组件修复和配置还原。该夹具使用独立 PATH，成功或失败均保留测试现场。

`tests/fixtures/installer_window_cases.ps1` 是单独的原生窗口夹具，接收 `-SourceRoot`、`-PackageRoot` 和新的仓外 `-FixtureRoot`，需在 Windows PowerShell 的 STA 模式下显式运行。它模拟确认答案并触发真实控件事件，与物理键鼠、跨 DPI 和人工观感分别记录，不由默认测试组启动。

M6 完整候选的窗口夹具使用 `-NoShow -Portable`，`-PackageRoot` 指向解压后的完整包。它覆盖已有播放器发现和选择、冲突后换目录、取消、确认新装、复检和撤销 kit。实际安装使用独立目标和备份，只模拟原生选择器返回值与用户控件事件。

该夹具增加`-NoShow`后不显示窗口，仍通过真实安装器控件事件完成取消、新装、阻断、过期计划拒绝和还原；自有确认窗由实际按钮选择结果。`-UpgradeFrom <旧生成包>`可另测旧包更新、取消和还原，精确比较运行文件、收据（含隐藏文件）及用户JSON。更新／还原取消时同时核对备份没有变化；升级确认正文和首次安装详情须包含包内完整升级告知，还原确认不夹带升级告知。两种模式均使用新的合成目标，不执行占位mpvnet.exe；运行中播放器枚举仅在夹具进程内替换，不提供生产绕过开关。离屏图由隐藏控件逐层绘制，不是桌面截图。

`InstallerUI`归入helpers，编译真实`installer-ui.cs`并检查窗口能力、确认摘要／完整详情、收展高度与文字选区保持、取消默认、按钮布局和原生Edit滚底末行；不运行维护写入，不显示窗口。100%／150%／200%合成倍率检查不等同混合显示器DPI验收，真实选择文本／拖动及DWM像素仍需单独试用。

安装器失败夹具通过真实隐藏窗口检查含中文路径的英文诊断仍转换为中文原因，并保留详情及JSON错误契约。Playlist会话夹具使用实际命名管道及NoShow helper，区分首次数据前断连、就绪后断连、匹配token关闭、shutdown和父进程退出；不启动或关闭个人播放器。设置窗口另检查首份匹配会话状态前的连接提示及连接失败优先级。

Playlist主窗识别夹具在自建的非输入桌面创建原生主窗与弹出窗口，检查错误的首选句柄／较大工具窗口不能抢走跟随目标，已确认主窗隐藏后仍保留身份，侧窗位置／高度及主窗移动缩放保持。桌面从不切换为用户输入桌面；该检查不替代真实mpv.net级联菜单或混合DPI体验。

`AboutController`归入lua，检查关于窗口单helper、重复唤回、迟到打开重放、失败及退出清理；`AboutWindowTests`归入helpers，运行真实WPF启动器的ValidateOnly检查版本来源、完整信息、路径校验及无句柄／计时器。owner、实际激活和父播放器退出仍需隔离真窗试用。

媒体信息由`MediaInfoController`（lua）、`MediaInfoDataTests`和`MediaInfoViewTests`（helpers）分别验证会话及地址隔离、原始报告与概览数据、完整行保留及搜索／复制。可选`MPVNET_TEST_MEDIAINFO`指向已有MediaInfo.dll，使用临时父进程与合成音频对照默认Inform原报告；不读取个人配置，不安装DLL。无此依赖时仅允许对应真实DLL用例跳过，隐藏WPF不替代用户键鼠与owner验收。

`SubtitleSelector`归入lua，验证共用ASS面板的Unicode编辑、选中／取消、音轨紧凑列与竖线留白／按需详情、章节单行时间／无关闭项／原索引过滤、跨类型单一输入所有者、临时输入属性和控制台交接；`TrackSelection`验证媒体／会话代次、aid／sid独立提交、章节索引与快照校验、失效／失败与弹幕隔离，`SubtitleControls`保留旧选择入口转发及字幕调整回归，`SettingsDisplay`检查ModernZ临时让出鼠标section且不改变visibility。真实输入法候选、鼠标焦点、宿主拖窗与跨DPI需实际播放器试用；ASS离屏图和headless核心输入检查不替代这些验收。

设备选择也由`SubtitleSelector`／`TrackSelection`覆盖：单行／无关闭项、完整标识搜索与详情、缺失已选提示、会话内稳定name映射、重排／热移除／重插、同名与后缀碰撞、setter及回读失败、旧回调隔离和无关属性保持。真实核心的无声auto提交检查只验证配置接口，不代表物理输出设备、热插拔或实际发声验收。

视频轨复用上述两组，覆盖尺寸／帧率搜索、图像与封面不伪造fps、无标题回落、与音轨共用外框、类型过滤、vid提交／关闭及失败／旧回调不递增恢复代次。`VideoRestore`执行实际audio-only回调，覆盖明确选轨后旧恢复记录失效、当前可见视频优先和纯音频空操作。

媒体版本同样由`SubtitleSelector`／`TrackSelection`覆盖：原索引提交、current-edition实际标记、无标题回落、单一／空版本不可提交、列表变化／失败／媒体代次和提交时同步重新加载关闭。真实多Edition文件的切换与章节变化必须另用实际核心验证，不能用页面模拟或edition请求值代替成功证据。

高级主／次字幕复用两组检查：全量sub列表不污染原始轨道、另一槽占用行及提示、点击／键盘／搜索不提交占用项、提交时重查另一槽、auto当前轨解析、只写目标槽、显隐与ASS覆盖保持、普通字幕过滤和占用反馈、回读失败及旧会话隔离。合成Bilibili Danmaku命名轨的核心检查仅验证槽与属性，不等于真实插件ASS／overlay渲染或网络加载验证。

需要完整运行全部测试时，在依赖和各目录均准备好后执行四个原有组。

```powershell
python -B dev-tools/run-tests.py --profile core --profile lua --profile helpers --profile install
```

原有入口 `python -B -m unittest discover -s tests -v` 继续可用，但 unittest 自身可能在跳过整组测试后仍返回成功；用于验收时优先使用具名入口。单文件调试可用 `python -B -m unittest discover -s tests -p test_package_build.py -v`，并自行检查其依赖与跳过情况。

## 维护测试辅助

Lua 回归优先从完整模块或控制器入口驱动操作，检查公开状态、命令与反馈。[播放控制器夹具](lua/playback_host.lua)按注册顺序派发事件。[钩子夹具](lua/playback_hooks.lua)按优先级处理每个阶段，同优先级保留注册顺序，遇到 `defer()` 时等待对应的 `cont()`。[来源与取流准备](lua/network_open.lua)直接加载生产模块，模拟代理、短链和超时返回。在线选轨重开、错误回退与队列身份由完整控制器和选轨模块联动验证。真实时序另见[核心重载回归](#真实核心重载回归)。

ModernZ 测试通过 [modernz.py](support/modernz.py) 加载完整控制栏脚本，使用[模拟宿主](lua/modernz_host.lua)提供属性、输入、计时器和绘制接口。优先触发已注册回调，核对操作结果和提交给 OSD 的内容。部分用例在脚本作用域内调用初始化或绘制函数，重命名这些局部符号时需同步调整。普通注释、缩进和语句换行不再用于定位代码。通用配置注入和其他脚本的片段夹具见 [lua_source.py](support/lua_source.py)。[lua_runtime.py](lua_runtime.py) 负责调用已有 Lua 5.1 库。

`support/install_fixtures.py` 统一路径预检、PowerShell 定位、固定发行读取和子进程证据保存，不替各测试定义业务快照。开发工具通过 `support/dev_imports.py` 的单点路径配置普通导入，不执行 CLI 来获取函数。

使用 `--backend inno` 生成的旧版兼容 EXE 可运行 `python -B tests/fixtures/inno_install_flow.py <安装程序.exe> <全新仓外目录>`。该夹具在启动安装器前验证子进程使用独立用户目录，然后验证解包、首次安装、同版本补装 yt-dlp 和 Deno、保存选择及关闭。
