# 开发架构与状态边界

本文帮助维护者定位模块、接口和状态归属，仅随源码仓库提供。开发与验证命令见 [CONTRIBUTING](../CONTRIBUTING.md)，用户操作和参数分别见[功能指南](features.md)与[配置说明](configuration.md)。模块接口以链接中的源码为准。

## 模块与入口

mpv.net 承载播放器窗口、原生菜单和 libmpv；`config/` 安装到播放器实际读取的配置根目录。Lua 脚本通过 mpv 属性、`script-binding` 和 `script-message-to` 协作，Windows 辅助窗口通过当前实例的 IPC 通道与 Lua 控制层通信。

| 模块 | 入口与接口 | 状态归属及主要回归 |
| --- | --- | --- |
| 默认配置与菜单 | [mpv.conf](../config/mpv.conf)、[mpvnet.conf](../config/mpvnet.conf)、[input.conf](../config/input.conf)；菜单和键位调用宿主命令或脚本动作 | 文件保存项目默认，运行时属性由播放器持有；[菜单与默认键检查](../tests/test_context_menu.py) |
| 控制栏 | [modernz.lua](../config/scripts/modernz.lua)；读取 `user-data/mpvnet/capture`、`enhancement`，向对应脚本发送动作 | ModernZ 管理布局、浮层、输入区域和字幕避让，不保存用户长期偏好；[响应式布局](../tests/test_responsive_osc.py)、[提示](../tests/test_control_tooltips.py)、[区间标记](../tests/test_seekbar_markers.py) |
| 播放与字幕 | [playback-feedback.lua](../config/scripts/playback-feedback.lua)、[subtitle-controls.lua](../config/scripts/subtitle-controls.lua)；键盘与菜单调用已注册动作，必要时调用媒体信息或路径辅助程序 | 临时加速、Mark 和字幕调整由所属脚本管理；媒体切换时按各自规则恢复或清理；[失败反馈](../tests/test_failure_feedback.py)、[字幕](../tests/test_subtitle_controls.py) |
| 用户快捷键 | [模型](../config/script-modules/user-shortcuts.lua)定义动作和覆盖规则；[控制层](../config/scripts/user-shortcuts.lua)加载、应用并发布 `user-data/mpvnet/shortcuts`；[设置页](../config/helpers/settings-shortcuts.cs)编辑草稿，[保存helper](../config/helpers/shortcuts-window.ps1)以 `-Operation Save -RequestPath` 写入 | `mpvnet-user.json` 保存长期覆盖，稳定动作 ID 对应键位，不接收任意命令；[模型与运行层](../tests/test_user_shortcuts.py)、[原子保存](../tests/test_user_preferences.py)、[内嵌设置页](../tests/test_settings_shortcuts.py) |
| 播放列表 | [playlist-controls.lua](../config/scripts/playlist-controls.lua)通过 `-PayloadPath` 启动 [playlist-window.ps1](../config/helpers/playlist-window.ps1)，以 token 校验回传动作，并读取快捷键映射 | 真实队列和条目 ID 属于 mpv，窗口只维护搜索、选择和布局；[队列控制](../tests/test_playlist_controls.py)、[窗口与几何](../tests/test_playlist_window.py) |
| 截图与片段 | [capture-controls.lua](../config/scripts/capture-controls.lua)以 `-PayloadPath` 调用 [capture-media.ps1](../config/helpers/capture-media.ps1)，将结果发布给控制栏 | Lua 持有 A/B、媒体代次、忙状态、所选格式和最近结果；helper 管理本次输出、FFmpeg 及临时文件；[单格式导出](../tests/test_capture_single_format.py) |
| 画面增强 | [enhancement-controls.lua](../config/scripts/enhancement-controls.lua)接收 `set-preset`，发布 `user-data/mpvnet/enhancement` | 实例保留选择，每个媒体重新捕获基准；写入受控属性失败时尝试回滚；[增强回归](../tests/test_enhancement_controls.py) |
| 外部组件与本机路径 | [mpvnet-paths.lua](../config/script-modules/mpvnet-paths.lua)读取可选路径；[thumbfast.lua](../config/scripts/thumbfast.lua)管理缩略图子进程；[弹幕入口](../config/scripts/bilibiliAssert/main.lua)调用随包转换器 | 本机路径文件属于用户；缩略图及弹幕任务由各自组件清理，普通弹幕使用独立合成层，ASS 按需借用空闲次字幕轨；[弹幕转换](../tests/test_danmaku.py)，第三方边界见 [LICENSES](../LICENSES.md) |
| 标准安装、加装与便携安装 | 默认 WPF 窗口与命令行共用 [SetupEngine](../src/installer/Core/SetupEngine.cs)。[Operation](../src/installer/Core/Operation.cs) 核对计划，[Transaction](../src/installer/Core/Transaction.cs) 提交或恢复 | [安装记录](../src/installer/Core/Installation.cs)保存实例和文件归属。检查更新、撤回、外壳及旧版加装，用 [`--suite installer`](../tests/README.md#标准安装加装与便携安装) |
| 旧版配置维护 | [Inno Setup 向导](../src/inno-installer/setup.iss)、[展开包窗口](../tools/installer.ps1)和 [maintain.ps1](../tools/maintain.ps1) 共用 [maintenance.psm1](../tools/maintenance.psm1) | 旧收据、备份和未完成操作由原维护程序处理。用 [`--suite installer-legacy`](../tests/README.md#安装维护条件) 检查目标识别、旧版备份、维护事务和用户设置保留 |
| 构建与发行准备 | [build-portable-release.py](../dev-tools/build-portable-release.py) 生成完整离线 EXE。[build-portable-zip.py](../dev-tools/build-portable-zip.py) 从同次安装生成的便携版创建可直接运行的 ZIP。[build-package.py](../dev-tools/build-package.py) 和 [prepare-release.py](../dev-tools/prepare-release.py) 用于配置包及测试 ZIP | [package-map.json](../dev-tools/package-map.json) 列出随包文件，[package_lib.py](../dev-tools/package_lib.py) 校验路径、预编译资产和文档。上游附件另按固定摘要校验，见[安装与恢复](#安装与恢复)和[构建回归](../tests/test_package_build.py) |

## 配置与状态所有权

### 网络播放

mpv 持有真实队列、轨道和缓存。yt-dlp 与 mpv 内置的 ytdl_hook 负责取流。套件识别分享来源，在当前队列项上应用用户选择，并通过现有播放列表和反馈入口报告结果。

默认 ModernZ 控制栏观察两个独立的实例属性。`user-data/mpvnet/web-resume-available` 由网页续看模块根据已加载的点播来源发布，分 P 或分集目录仍在点击时查询。在线选轨模块通过 `user-data/mpvnet/online-quality` 一次发布当前解码档位、可选高度和修订号。当前解码高度须匹配所选版本，且至少有两个档位可重新取流。控制栏悬停浮层和“更多”子页共用这份列表，通过 `track_selection` 的 `set-online-quality` 消息提交修订号和目标高度。选轨模块核对当前队列项与档位后执行原有切换流程。媒体结束时两项状态清空。

| 职责 | 维护位置与约定 |
| --- | --- |
| 识别网址 | [web-source.lua](../config/script-modules/web-source.lua) 解析 HTTP(S) 输入，返回站点、内容 ID 和适用的规范页、分 P、起点。B 站投稿保留 BV 或 av 身份，分 P 目录按对应的 bvid 或 aid 查询。直接粘贴带简繁中文路径的观看页时，仅从本次取流地址去除语言前缀，原队列网址和查询参数保留。短链参数逐项优先于跳转目标。YouTube 直播分享链接可用于取流，只有观看页或单视频短链提供网页接续目标。此模块不读播放器状态，也不联网。 |
| 准备本次取流 | [network-open.lua](../config/script-modules/network-open.lua) 在 `on_load 5` 准备地址与选项，`on_load 7` 发布片单来源。B 站短链用系统 curl 限时四秒读取一次跳转，确认目标后只改本次取流地址。普通投稿和具体分集可设置条目起点，已有起点或显式设置优先。YouTube 按原网址[查询系统 HTTP 代理](../config/helpers/system-http-proxy.ps1)，限时四秒，仅设置本条的 `http-proxy` 与 `ytdl-raw-options.proxy`，尊重显式代理。 |
| 从网页接手 | [随包预配置脚本](../config/browser/external-player.user.js)生成观看页地址，按站点携带当前分 P、分集、YouTube 片单和进度。安装器新建的 Handler 映射通过 [KitWebPlayer](../src/web-player/WebPlayer.cs) 打开播放器。原版 External Player 的[手工播放事件](../config/browser/youtube-play-event.txt)单独维护。 |
| 页面偏好 | 脚本声明 `@sandbox DOM`，独立 iframe 隔开网页快捷键，设置控件放在其封闭的 Shadow DOM 中。拖动只写 `buttonPosition`，读取坐标时兼容原 `preferences`。面板保存时以打开时的快照为基准，将改动与最新偏好按字段合并，同一字段冲突时提示重新核对。内置预设按 `presetId` 识别，自定义预设按 `eventId` 识别。 |
| 自动接手 | 每个标签页只绑定一次常驻事件。自动接手按观看项等待正片就绪，最多 60 秒，换片或主动点击时撤销待发请求。优先核对 YouTube 视频 ID，无法获取时参考媒体元素、来源、重新加载和进度变化。如果先加载新媒体，脚本会把随后 2.5 秒内的地址变化视为同一次换片。 |
| 自定义播放事件 | 只从管理面板编写的 `playEvent:<预设 ID>` 字符串或只读的旧版 `config` 中取出。旧预设按原始位置生成 ID，新预设创建时分配 UUID，改名保留该 ID。运行时显式传入播放上下文，代码在保存偏好的词法作用域之外执行。 |
| 回到网页 | [web-resume.lua](../config/script-modules/web-resume.lua) 在点击时记录队列 ID、路径和位置。菜单、快捷键与控制栏共用本条加载后确认的点播状态。系统接受打开请求且仍在原条目时才暂停。B 站 CDN 来源只采信与本条关联的来源页和 CID。分 P 不明时查投稿目录，季页按 CID 在正片和附加分集中唯一匹配 EP。换片或退出即取消。 |
| 粘贴和展开队列 | [输入 helper](../config/helpers/playlist-input.cs)逐行识别分享文案、HTTP(S) 网址和完整 BV 号，在去重前标记多条粘贴。[队列输入模块](../config/script-modules/playlist-input.lua)复核快照后提交。“粘贴网址”单条替换，多条在空队列开始播放或向已有队列追加。多条粘贴和从剪贴板显式追加的 HTTP(S) 网址均用 M3U 片段导入，靠 mpv 的 `playlist-path` 保留片单来源，去重或移除后只剩一条仍按片单处理。 |
| 选择在线版本 | [online-tracks.lua](../config/script-modules/online-tracks.lua) 从[当前取流结果](../config/script-modules/ytdl-result.lua)提取格式说明，按高度、语言和用途供原轨道面板选择。它只记成功手选的维度，下一项独立匹配画质和配音，缺少时回到该项默认。记录手选时所在队列的条目 ID，队列数量变化或加载新的条目时核对。只要保留一个原条目，移除当前集也能沿用偏好。整张队列被替换或进入空闲即清除偏好。 |
| 断点与直播重进 | [network-resume.lua](../config/script-modules/network-resume.lua)只保留本实例一个恢复目标，绑定原队列 ID 和网址。可定位且时长已知的直链保留中断位置，B 站普通投稿还需核对同一 BV 和分 P 的单视频提取结果。直播只保留队列身份，重进时由来源决定起点。 |
| 直播诊断 | [live-playback.lua](../config/script-modules/live-playback.lua)为每次中断最多查询一次。[B 站房间](../config/script-modules/bilibili-live.lua)按房间号核对。YouTube 须由同一视频的 `is_live` 结果确认正在直播，查询复用本条的解析器和代理，最多等十二秒。恢复、换片或退出时取消查询。预定开播、未开播和回放不可用的错误行在卸载时按提取器和内容 ID 匹配。 |

**显式重载。** [播放控制器](../config/scripts/playback-feedback.lua)只在核心接受重载命令后请求继续播放，后续暂停优先。非空闲时，命令发出前和 `file-loaded` 时都核对队列当前位置、实际播放位置与条目 ID。原队列 ID 和路径匹配时只恢复一次 Mark 和 A/B。第一帧前若再次重开同项，只有 [在线选轨](../config/script-modules/online-tracks.lua) 在 `on_load 9` 确认自动沿用或其单次回退时，才允许标记继续传递。它每次加载都将 `user-data/mpvnet/online-reopen` 设为该 ID 或 false，播放控制器在 `on_load 50` 核对。手动选轨、普通重播、进入空闲或换片都会终止传递。网络断点独立处理选轨引起的额外重开。停止并进入空闲时，撤销尚未启动的重载，保留失败后可主动重试的断点。若用户从空闲发起重试，收到迟到的空闲通知时还要回读核心的当前状态，避免误撤销已经开始的重试。

**来源关联。** [播放控制器](../config/scripts/playback-feedback.lua)绑定一次网络加载模块。该模块用 `capture` 在取流和加载完成时辨认来源，向复制地址、网页接续和断点恢复分别提供 `address`、`web_target` 和 `resume_source`。短链和代理结果必须同时匹配本次加载和输入地址。即使下一条网址相同，迟到的结果也不改动其选项。网络加载模块在单文件选项生效前记录进程继承的 CID。初始输入可使用启动时传入的值，后续输入须有本条提供的 CID，或仍与先前确认的媒体和来源相符。只保存当前来源关联，不保留请求头。

**队列展开。** 加载前用 `user-data/mpvnet/web-queue-source` 标记独立打开的单条输入。队列层在 `on_preloaded` 读取[B 站目录](../config/script-modules/bilibili-catalog.lua)或 [YouTube 目录](../config/script-modules/youtube-catalog.lua)。BV 按分 P 排列，EP 只取顶层正片并唯一匹配当前集，YouTube 普通公开列表先核对索引处的视频 ID，否则要求 ID 唯一。确认队列快照仍有效，才在原项前后插入带标题的 M3U 片段。原项保留地址、暂停状态和文件选项。已有片单沿用指定顺序，目录不可用时继续原项。

**片段导出。** 在 B 点读取当前选轨和生效的 HTTP 代理。普通输入及外挂轨使用各自的源文件和流编号。对于 yt-dlp 的分离音视频，核对本次提取的两路直链与播放器实际打开的并行 EDL，按各输入内唯一的视频或音频流交给 FFmpeg。带剪辑时间线或轨道对应不明时保留 A 点。代理和请求头仅应用于 HTTP(S) 输入。

**FFmpeg 代理。** 字幕行提取和片段导出共用 [mpvnet-paths.lua](../config/script-modules/mpvnet-paths.lua) 的 `ffmpeg_proxy`。按 libmpv 生效顺序，`stream-lavf-o` 中的 `http_proxy` 优先于 `http-proxy`。前者显式置空时也将空值传给 FFmpeg。没有指定代理时沿用 FFmpeg 默认行为。仅转交无需认证的 HTTP 代理，其他显式代理会中止本次提取或导出并提示用户，导出时保留 A 点。

**重载顺序。** 选轨在内置 ytdl_hook 前设置本条格式，预加载时恢复位置，播放开始后核对实际格式和解码结果，失败最多回退一次。手动添加的外挂轨道会阻止此次切换。弹幕脚本只为随媒体自动加载的轨道发布 `user-data/mpvnet/danmaku/reloadable-track`，销毁时清除。点播断点在 `on_preloaded` 的选轨钩子之后复核身份并设置起点。若选轨在第一帧前再次重开同一条目，断点可传到这次加载。切换条目、停止后进入空闲或恢复播放会结束这次传递。媒体已卸载时，点播保留提前结束的末项供显式重试。距片尾约两秒、限时、限帧或倒放沿用普通重载。

**反馈。** 网络错误只在结束事件与加载的条目 ID 匹配时使用该条的提示。正时长的网络媒体开始播放后，`paused-for-cache` 持续约一秒且用户未暂停时发布缓冲状态。恢复供数、暂停、条目结束或退出时清除。YouTube 直播停止后使用 `user-data/mpvnet/feedback/live` 持续显示复核结果，指定播放终点、时长或帧数时略过复核。缓存与播放进度仍归 mpv。

### 显式文件输入

[playlist-input.lua](../config/script-modules/playlist-input.lua)由playlist-controls持有，集中受管菜单、稳定快捷键动作、剪贴板文件和侧窗拖入的打开／追加请求。真实队列仍归mpv；请求开始记录条目ID／路径、当前项、媒体路径和工作目录，异步结果提交前重查，变化则要求重新选择。新请求先退休旧请求；旧结果、关停和提交期间的重入不能继续写新队列。追加不重建原队列、不改暂停状态，空队列也不自动播放。

按需启动的[playlist-input.cs](../config/helpers/playlist-input.cs)编译为`KitPlaylistInput.exe`，读取本次JSON请求和用户明确选择的输入，显式保存时才写用户确认的目标。它负责Windows文件对话框、显式剪贴板读取、完整路径规范化、文件存在检查和按路径去重；读取／选择通过stdout返回带请求ID的结果。对话框绑定父PID的主窗；持有父Process，父退出时关闭读取／选择进程，保存阶段则在提交前检查取消并完成清理。结果或诊断不输出原始异常、路径日志；它不读个人配置、不写剪贴板、不持有独立队列或跨实例会话。

受管打开单个普通音视频保留当前`autocreate-playlist`偏好；明确多选、文件夹展开及追加媒体通过loadfile的单文件选项设置`autocreate-playlist=no`，不改全局默认。字幕使用sub-add；其它核心来源沿用loadfile。直接选择ISO、AviSynth及Windows快捷方式需要宿主特定预处理，整批拒绝并提示拖入主窗，避免将其当普通文件误加载。原生光盘入口、主窗拖入、资源管理器调起及原生近期文件仍由宿主处理，不承诺新规则覆盖这些路径。

`operation=folder`使用系统现代目录选择器，以原生复选框提供本次`include_subdirectories`，每次默认false。文件、剪贴板和侧窗paths输入仍默认单层。helper逐层枚举，每层文件自然排序后先加入，再按目录名自然排序深度遍历子目录；所有条目在原输入位置展开，共用本地路径去重。图片按本次`include_images`决定是否纳入，字幕和列表不自动加入，目录reparse point不展开；即使最终只有一个文件也不设置single_media。`unreadable_directories`及`skipped_links`分别记录不可读目录和目录链接跳过数量，与原skipped／duplicates分开。候选数量、扫描总量和输出字节均有界，超限整次拒绝，不能返回部分结果冒充完整列表。目录选择、扫描与取消不改变实际队列，只有控制层通过旧请求检查后提交。

输入选择仍在STA主线程；选择后的读取与目录扫描通过`IScanTaskRunner`放入本次helper的后台线程，保存对话框及写入不走此路径。400ms内完成不显示进度窗；较慢时显示属于父播放器的可取消窗口。取消立即返回`cancelled`和空条目，不等待阻塞的文件系统调用；后台线程不阻止helper退出，父进程退出仍沿既有生命周期结束helper。控制层继续用请求代次和队列快照决定最终提交。

`playlist.include-images`由playlist-controls持有，默认false、next-task时机；共享设置owner在有效保存快照变化时更新该偏好，不发预览或操作队列。输入模块通过只读回调在每个请求开始捕获`include_images`，后续设置变化不改在途请求。helper使用本次core `image-exts`，图片分类优先于AV扩展重叠；显式图片关闭时计入`skipped_images`，目录图片关闭时静默排除。M3U/M3U8本地图片仍保留并标记`kind=image`，不做逐图解码预检。

普通图片条目以loadfile的单文件选项附带`autocreate-playlist=no`、`image-display-duration=inf`；mpv只对单帧图片采用该时长，动画仍由核心处理。列表导入按新条目真实ID、来源清单和本地路径关联图片策略，在on_load设置同样的局部选项；重排保留策略，移除／同ID路径替换退休策略。后续音视频恢复自己的选项，不改全局时长；关闭图片管理不回收已有条目或其播放策略。M3U8仅写路径／标题，不导出这些播放器选项。

构建工具通过源码摘要校验受管EXE，普通构包不编译、不下载依赖；与设置构建共用本地托管程序构建基础。验证分别覆盖实际C#输入规则、完整Lua控制层和隔离核心；真实选择对话框与键鼠体验仍需用户验收。

### 播放列表文件读写

[playlist-files.cs](../config/helpers/playlist-files.cs)分离列表读取和保存职责。读取只针对用户明确选中的本地M3U／M3U8；从父Process.Modules定位已加载的libmpv，通过绝对路径加载同一库，为本请求惰性建立隔离core。不读个人配置、不播放、不写历史，使用loadlist append取得顺序、标题和重复项，每份列表前stop／clear，完成后释放实例及库。继承当前metadata-codepage值，不自建编码猜测。先识别UTF-8／BOM／UTF-16的HLS标记并返回单一来源；网络条目不预检，嵌套列表不自行递归。直接本地引用缺失计入missing_files；任何列表读取失败或超限拒绝整个准备结果，队列不受影响。

列表来源条目标记from_playlist，不参与普通文件去重，但加入已见路径集合，供其后的普通文件去重。Lua在修改队列前将连续列表段准备成短名临时M3U8，路径均已绝对化；loadlist使真实队列保存标题和重复项，解析后移除临时源。不能以memory://完整清单作源，避免每个条目的playlist-path重复整段正文。若用户强制非UTF-8的metadata-codepage，仅在同步解析内部UTF-8清单期间借用UTF-8，返回时在值仍归本次操作所有的条件下恢复；源列表仍按用户原值解码，不二次错解码。控制层只标记新增且playlist-path匹配本段源的真实ID／媒体路径；on_load为匹配条目设置file-local-options/autocreate-playlist=no，队列通知即时重读并清退失效ID。此表只持有加载策略，不复制队列或标题；原生新输入不继承该策略。

保存使用save-dialog与save两阶段：选择及覆盖确认后取得目标存在状态／SHA256；Lua此时读取最新完整真实队列，将路径与可用标题冻结为写请求。每次显示对话框，最近成功路径只在本实例内记忆。输出UTF-8无BOM的M3U8，标题控制符转为空格，同目录／子目录写相对路径，其余本地源写绝对路径，URI原文保留；本地相对文件名以#开头时加路径前缀，避免被当注释。只导出队列基础字段，不承诺外部扩展标签无损回写。

已确认写入通过detach=true启动专用-DetachedSave进程：普通mpv subprocess即使playback_only=false也会在退出时被强杀，不能用于需要收尾的写入。结果原子发布到自有请求旁的.result，Lua每100ms读身份匹配的结果；30秒未确认或shutdown写.cancel，停止等待而不杀writer。后续打开／追加不撤销已开始保存，保存期间第二次保存只提示忙。worker在提交前核验父进程和取消标记，结束清理自有请求／标记／临时文件；未知.result不覆盖或删除。清理所有权要求合法顶层身份及精确的mpvnet-input-<request_id>.json文件名，非法请求不触及其它文件。

写入先完成同目录临时文件并Flush，再在每目标命名mutex内复核确认时的存在状态和摘要，使用Replace或无覆盖Move提交。取消、已检测到的目标变化、锁定与已验证写入失败保留旧内容；保存结果无法确认时只提示检查目标，不冒充回滚。外部程序不使用此mutex，最终核对与Replace之间的外部rename存在窄窗口，Windows没有文件内容CAS；不宣称对任意外部并发更改提供事务保证。原生来源、源码导出与个人部署仍是不同边界。

### 操作反馈与持续状态

[feedback.lua](../config/script-modules/feedback.lua)提供`new(mp)`客户端，各控制器用`show(text, kind)`发送已有文案；`action`为1.5秒，`success`和普通`notice`为2秒，`error`为4秒。发送、就绪判断和原生回退集中在该Module，控制器仍拥有动作结果、文案和任务生命周期；弹幕加载用`is_ready()`决定是否需要无协调器时的短暂回退。

[feedback-osd.lua](../config/scripts/feedback-osd.lua)继续通过既有`feedback_osd/show(text, seconds)`接收短消息，先暂时撤下自身持续文字，再交给原生`mp.osd_message`；秒数校验与持续槽顺序取自同一反馈Module。尚未发布`user-data/mpvnet/feedback/ready=true`时，客户端直接用原生短消息回退。原有未纳入该协议的3秒错误和20秒属性详情不变，不增加通用事件总线或动态槽注册。

持续状态分别由Capture写`user-data/mpvnet/feedback/capture`、字幕控制器写`subtitle`，只包含固定中文及字幕数值，不含媒体路径。导出开始／终止更新Capture槽；换媒体不取消已有导出。字幕进入／调整更新字幕槽，退出／还原／媒体结束清除；模式外单次调整只显示短消息。显式进入或调整也发送短反馈以即时替换上一条，随后同一状态保留。弹幕控制器另写`danmaku`槽，沿已有请求代次从加载持续到成功／失败；换媒体、主动替换或退出取消时清除，旧回调只清理其自己的输出，不能清掉新状态。加载成功提示不等于存在可见弹幕。短消息有效时发布 `user-data/mpvnet/feedback/message-lines` 供合成层让出顶部，取消或到期只清除本代行数。各槽按直播、缓冲、导出、弹幕、字幕顺序组合，真实任务与媒体状态仍属于原模块。

协调器借用原生`osd-msg1`承载持续文字，保留并拼接用户原值；临时隐藏时恢复原值。只在当前值仍等于自己上次写入的值时恢复，外部改动后本轮停止写入，所有持续槽清空后才允许新一轮借用。`osd-level`不为1、控制台或自有选择器打开时只让出自身持续文字，不改用户OSD等级。重复短消息使旧计时回调失效；任务结束后计时器不得恢复已清除状态；退出仅清理自有计时和选项借用。

当前固定核心把`osd-msg1`与其他原生短消息分行组合，未公开原生消息正文／剩余时长。协调器到期只恢复持续选项，不重发或清空原生消息；未纳入反馈协议的提示、20秒属性详情及stats可能与持续文字分行并存，保持原时长和关闭方式。不拦截任意用户命令，不靠轮询`show-text`抢占其他脚本。真实呈现与跨DPI需在目标环境分别验证，逻辑回归见[反馈协调](../tests/test_feedback_osd.py)。

### 轨道、章节与音频设备选择器

[track-selector.lua](../config/script-modules/track-selector.lua) 负责 Lua/ASS 绘制、搜索与临时输入。[track-selection.lua](../config/scripts/track-selection.lua) 统一管理屏幕内选择器。每次打开都由 `begin_session` 先使旧回调失效，再清理旧面板并释放输入。快照、轨道与设备的 ID 映射、刷新和清理回调都属于本次会话。`open_selector` 核对会话身份后才打开面板。打开失败只清理本次请求，重试、提交和刷新也只接受当前面板的回调。

主菜单、快捷键、属性和播放列表要先释放输入再执行动作。`close_selector` 为这次关闭保留独立身份，后续用 `still_idle` 确认期间没有其他面板接手。即使新面板随即关闭，旧动作也不能继续。`start-file`、`end-file` 和 `shutdown` 会关闭面板，并使待执行的动作失效。各面板自行决定如何结束后台工作。已发出的历史清空请求继续执行，字幕行面板则取消自己启动的提取任务。

独立轨道面板与“全部轨道”共用当前轨道的判断。选轨属性为 `auto` 时，从 `current-tracks` 取实际轨道 ID，显示和提交时使用同一规则。音轨只读 audio 轨，普通字幕排除弹幕；提交前重新验证轨道ID，id=0或再次选中当前轨都写对应属性no，不改mute、volume、audio-device、secondary-sid或配置文件。

`track_selection/select-chapter`复用同一面板实例和输入，章节采用38高单行与右对齐起始时间，不显示关闭轨道项。UI条目id为原chapter-list索引+1，提交写0基chapter，重复选择当前章仍写入以回到章首。控制层保留章节time/title顺序快照，列表通知不自动把新条目映射给旧输入；提交发现任何变化时先刷新快照和面板、返回重选提示，下一次明确选择才可提交。chapter观察更新当前标记，duration只改变时间格式，媒体切换使旧回调失效；不改变原上一／下一章或时间轴预览行为。

`track_selection/select-device`复用单行布局，只展示设备名称，完整name按需显示。控制层以audio-device-list的name为真实身份，为本次会话分配不复用的正整数UI id；重排保持映射，提交前重查name存在。description优先用于显示、缺失时显示name，auto明确显示自动选择；同名描述用唯一后缀区分。只写本实例audio-device，重复选择不切no；setter与回读校验不等于实际输出声音已验证。设备列表及配置属性变化刷新，已选name缺失时显示notice，不自动选择替代设备，不合成列表中不存在的auto。全局默认输出及用户配置不归该控制器所有。

`track_selection/select-audio` 与 `select-subtitle` 共用一个按需加载的面板实例。`subtitle_controls/select`保留为转发入口，原循环／显隐／调整逻辑不变。`track-list` 及当前类型对应的 `aid` 或 `sid` 变化时刷新面板。音轨仅增加数据展示，不复制输入编辑器；四列元信息整组靠左，首尾列左对齐、位于两条竖线之间的格式／声道列居中，与字幕格式列对齐规则一致。按完整轨道集合确定有上限的紧凑列宽，搜索／滚动不改变列位置，竖线两侧使用统一留白，不均分或撑满整行。完整标题／采样率／码率／标记可停留或键盘聚焦查看。

现有mp.input.select由console固定渲染并强制单行，不能承接已确认双行条目；经能力检查和用户明确同意后采用独立渲染。面板只在打开期间启用自己的exclusive输入section，临时借用input-ime、cursor-autohide与window-dragging，关闭时仅在属性仍为自己的值时恢复。控制台打开时立即释放面板输入与绘制，IME旧值延后到控制台关闭再按所有权条件恢复，避免跨脚本观察次序覆盖控制台输入。

面板发布`user-data/mpvnet/track-selector/open`及无搜索内容的status诊断（类型／阶段／尺寸）。ModernZ只在此期间暂停自己的鼠标section与绘制，后续mouse／resize事件不能重新抢输入；关闭后按原visibility偏好重建显示与输入区域。快捷键目录保留既有动作ID及对应的旧命令别名。ModernZ将已替换选择器的旧精确`select`命令转到相应的新入口；从控制台直接调用的原生命令仍由核心处理。mock与无界面输入检查的证据和真实输入法组合、宿主拖窗、鼠标焦点及跨DPI试用分别记录。

视频轨选择同样由`track_selection/select-video`复用面板：过滤video轨，保留真实ID、图像／封面与已知尺寸／帧率；选择当前轨或关闭项写vid=no，其他写目标vid。双行布局沿用音轨，元信息为分辨率／格式／帧率或图像类型／来源，未知值不补造，细节按需显示。成功提交后递增`user-data/mpvnet/video-selection-revision`；playback-feedback的audio-only恢复记录绑定这一代次，明确新选轨使旧记录失效，避免异步清理消息误删较新的恢复记录。audio-only以当前可见视频为优先，关闭后恢复其自身记录；显式选择器关闭后无有效记录时仍按既有auto恢复。此修正不改aid、音量、设备或长期配置。

媒体版本由`track_selection/select-edition`复用单行面板，展示edition-list标题／编号，以current-edition标记实际当前版本，不以edition请求值代替。控制层持有原列表id/title顺序快照，提交前重读验证，变化时刷新并拒绝旧索引；提交写0基edition，同项重选不写no。少于两个版本不提供可提交行。设置edition可能触发start-file／end-file等重新加载事件，旧会话先失效；渲染层允许提交回调重入关闭，不重新激活旧面板。不承诺切换后播放位置不变。

高级字幕由`track_selection/select-primary`／`select-secondary`复用双行面板，包含全部sub轨；普通subtitle继续过滤Bilibili Danmaku。主／次字幕当前值由sid／secondary-sid决定，auto时回落current-tracks/sub或sub2的id，不使用跨槽track.selected判断目标槽。高级列表复制轨道展示数据并附另一槽占用原因，不修改原始track-list；占用项可聚焦但不提交，控制层在提交时再次读取另一槽并防竞态误选，成功后校验目标槽回读。当前目标轨重选或0关闭仅作用于目标槽。

两个槽及显隐变化刷新高级列表，普通列表保持原布局，仅增加被次槽占用时的明确失败反馈。次槽指向Bilibili Danmaku时提示可能影响弹幕；原生字幕隐藏时说明选轨不自动开启显示。选择器不写sub-visibility、secondary-sub-visibility、secondary-sub-ass-override或弹幕renderer，不把选轨配置接受当作已可见。此为用户确认的占用保护，替代原生select_track对另一槽selected项关闭目标槽的行为。

`track_selection/select-tracks`在同一面板实例中按视频／音轨／主字幕分组。控制层以类型＋真实ID建立会话内不复用的正整数UI身份，展示数据另外携带`display_kind`、真实`number_text`及各组独立的`current`，不把同编号跨类型轨道混为一项。提交重新核验真实类型和ID，只写白名单vid／aid／sid；当前项重选只关闭目标类型，主槽仍检查次槽占用并回读，视频成功提交沿用恢复代次。媒体或会话退休后映射及旧回调同时失效。

全部轨道绘制复用各类型原有双行布局及元信息列宽。分类与搜索组合过滤，组标题不参与选择；一块有高度上限的列表按逻辑像素滚动，绘制及鼠标命中裁切到视口，当前组标题置顶并由下一组推出。键盘移动跳过标题且保持目标行可见，Tab进入分类后左右键切换。筛选或搜索变化回到顶部，重新打开清空查询并恢复全部；普通单类型选择器保持原有行索引滚动。稳定动作`tools.selector-tracks`转到新入口，原生旧命令保留语义别名。

`track_selection/select-history` 在异步读取期间显示加载状态。关闭、切媒体或切换选择器后，旧读取回调不得更新新面板。稳定动作`file.history`与文件菜单转向该入口，ModernZ中旧精确`select/select-watch-history`选项同样兼容；受管标题右键仍打开媒体路径，保留原原生命令的语义别名。历史不是轨道当前状态，不按最新条目伪造当前标记；选择仍提交原始路径的plain loadfile，由播放器决定加载与进度恢复。

[history-data.lua](../config/script-modules/history-data.lua)读取当前`watch-history-path`及`select`的日期／去重选项，按文件逆序解析JSON行并按完整路径去重（可由已有选项关闭）。展示使用会话内不复用的正整数ID，完整路径保留给查找和延迟提示，同名条目增加父目录短名。提交前重新核对配置路径和原始字节快照；变化则刷新并要求重选，不把旧ID指向新行。坏行跳过并提示，非法时间格式回落默认格式；缺失、未启用和读取失败分别展示，不自动开启记录。

[history-store.ps1](../config/helpers/history-store.ps1)仅通过参数数组调用，读取结果在子进程stdout传回，不额外落盘历史副本或记录其内容。Read短暂拒绝写入以取得一致的UTF-8字节与SHA256；Clear在独占句柄中再次核对摘要，随后截断并刷新同一文件，保留空文件而不删除后重建。清空二次确认默认取消，针对完整文件，与搜索子集无关；不涉及媒体文件或watch-later进度。锁冲突、摘要变化及写入前失败不修改内容；开始截断后遇异常返回结果不确定并重读，不虚称记录已保留。两个操作限2 MiB，超限明确拒绝，不截断读取。已开始的Clear不因关闭面板中途撤销，迟到结果不能重新打开或改变新面板。

`track_selection/select-watch-later`复用历史行显示但不提供清空，只读取`current-watch-later-dir`中的保存记录。[watch-later-data.lua](../config/script-modules/watch-later-data.lua)保留首行媒体原路径及文件字节快照，排除redirect entry，按mtime倒序且同时间按叶名稳定排序；同名文件附父目录，保存日期不是观看时间。提交重查目录与被选文件字节，改变/删除则刷新且旧ID不复用。恢复与记录消费均由plain loadfile交回核心，不解析start来seek，也不写resume-playback或保存选项；恢复关闭时只提示，选项通知刷新不重映射行ID。

[watch-later-store.ps1](../config/helpers/watch-later-store.ps1)以异步只读子进程扫描一层目录，不落盘副本；单文件读锁取得UTF-8字节与mtime，结果经stdout传回。目录缺失、空目录、没有媒体路径、读取失败分别展示；部分文件失败保留可读项并提示。限制2048文件、单文件64KiB与总读取2MiB，超限明确拒绝或部分提示，不截断成可提交内容；跳过文件重解析点。目录改变、工作目录改变和会话退休防止旧读取结果覆盖当前面板；无法确定的跨盘相对目录拒绝读取。选择器不直接删改保存文件，恢复后由核心正常消费不属于选择器的清理动作。

`track_selection/select-subtitle-line`承接Alt+S、菜单与稳定动作subtitle.select-line，复用章节式单行布局。新增[subtitle-lines.lua](../config/script-modules/subtitle-lines.lua)读取当前主字幕来源，按本机指定路径、配置目录专用副本、PATH 的顺序查找 FFmpeg，异步提取 LRC；内嵌/外挂优先使用真实ff-index，缺失时按内嵌字幕顺序或外挂首字幕流回落，不假设sid-1就是流序号。来源签名包含媒体/轨道/格式/映射/外挂路径及可取得的本地文件元数据；不写字幕文件，不把FFmpeg诊断中的地址或字幕内容写入日志。

LRC沿原生按整数秒定位，清理HTML/ASS文本格式及绘图，按时间排序，同秒不同文本保留出现顺序、相同文本去重，逐行绑定时间防错配。列表当前标记是time-pos减当前sub-delay之前的参考行，不承诺字幕此刻可见；首批定位到参考附近，后续标记更新保留搜索/滚动/提示。提交重查来源，使用最新延迟；纯音频或静态画面沿原生加0.1秒，负目标夹到0以避免mpv从片尾倒算。取消不seek，不改字幕轨或显隐。

提取最多30秒、8MiB输出和10000行，超限拒绝不把截断内容作为完整列表。无主字幕、图形字幕、空文本、缺FFmpeg、读取失败分别反馈；不增加OCR。关闭、切主字幕/媒体或新面板取消自有任务和计时器，同时校验会话和任务身份以屏蔽过期回调；time-pos/sub-delay观察只在面板期存在。可观察的本地文件元数据变化会刷新，远端同地址内容变化及同元数据本地替换无法可靠识别；HTTP(S) 输入沿用当前条目不含凭据的 HTTP 代理。本地字幕文件不传代理，不追加转发凭据。

`track_selection/select-binding`替代执行式快捷键选择器，与设置中心的绑定编辑用途分开。[bindings-data.lua](../config/script-modules/bindings-data.lua)读取本实例input-bindings，按原生规则在priority>=0的条目中，每键优先强绑定、同强弱时取较高优先级；胜出ignore或非法命令遮住弱项而不提供可执行行。快照按键排序，行ID只在本次面板有效，名称可使用快捷键模型的静态中文标签，未知动作显示原命令；标签不重写执行目标，命令与键名均可查找。

打开前先关闭旧选择器取得正常输入快照，面板期间不观察自己的临时input-bindings。提交先校验会话，再关闭面板恢复输入，重读所选键当前生效命令并要求与快照完全相同，随后原样交给mp.command；保留引号、前缀及多命令序列，不模拟按键或拆分为shell。改绑/消失/无法复核时不执行，反馈只含中文原因，不回显原生诊断中的私有内容。动作可打开另一个选择器、设置或退出；旧提交回调不关闭新界面。恢复期间其他脚本的动态键变化可能使本次选择被保守拒绝，重新打开后取新快照，不额外引入跨脚本确认协议。

`track_selection/show-properties`承接只读属性选择器。[properties-data.lua](../config/script-modules/properties-data.lua)在打开时枚举property-list并递归取一次快照，补current-tracks四槽且去重，按路径排序；不连续观察值或把采集结果发布到userdata/磁盘。false、0、空字符串、空表和nil保持各自表示。仅mp.ARRAY元表的整数索引转换为mpv的0基路径，普通map数字/字符串键保持；特殊map键中的斜线、百分号等转义以避免显示路径冲突，这类转义名不是直接可调用的mpv属性路径。

读取期间沿原生短暂借用msg-level抑制过时属性日志，预先保存其原值及包含它的options/file-local-options树；结束或异常时仅在当前仍为借用值时恢复，不覆盖外部修改。递归32层、20000节点、单项64KiB/合计8MiB为上限，循环/超限整次失败并明确提示，不把部分快照当完整。属性不因显示而写回播放器；日志借用是唯一临时设置例外。

属性行沿既有双行布局，长预览和提示有可见省略，但搜索与选中目标保留完整快照。选择先释放输入，再按原有20秒屏幕文字显示该项；长值保留原生小字号，无VO时仅将用户明确选中的项写info日志。值内OSD控制字符先转为可见转义，ASS用escape-ass，属性展开以$>截止；值中的脚本样式/变量表达式不得改变显示或执行命令。选中仍显示打开时的值，重开才刷新；旧会话/切媒体/重试的回调不能显示旧结果。完整快照不等于任意长值都能在屏幕内一次排完，未新增编辑、复制或滚动详情页。

`track_selection/menu`替代屏幕内主菜单。[selector-menu.lua](../config/script-modules/selector-menu.lua)仅从当前媒体条件决定固定17个动作的可见性，动作ID和目标binding不来自媒体数据。主/次字幕、字幕行、音视频轨、章节、版本、设备、历史、稍后继续、执行式快捷键转到自有选择器；保持多轨/多版本/多队列等条件，字幕行额外确认主槽在当前轨列表且可提取文字。菜单提交前重新核对同ID目标仍可用，失效刷新并提示，不把可见索引当动作身份。

动态通知仅在可见ID/标题/错误状态变化时更新，保留查询与仍有效的焦点；键盘目标移位后保持在视口内，鼠标按下/抬起跨不同ID不触发。所有选择器忽略Enter/Esc的repeat事件，防止主菜单打开子面板后按住的按键立即激活新项，方向键重复保留。执行固定binding前退休旧会话并释放输入，新面板不会被旧回调关闭。

主菜单原“编辑配置/编辑快捷键”依既定入口去重合并为常用设置，原文件编辑仍在高级页。统计第1/5/4页、在线文档保持原目标，不把统计文件信息替换成MediaInfo；屏幕内队列现转到自有select-playlist入口，侧窗管理用途保持。此处不全局劫持原生select、修改stats/console或实现右键级联菜单。菜单、OSC旧精确主菜单命令及tools.selector-menu动作转到新入口，原命令为用户快捷键保留语义别名。

`track_selection/select-playlist`替代屏幕内队列选择器，保留全屏内选片用途；playlist-controls与侧窗仍负责队列管理，真实队列仍属于mpv。[playlist-selector-data.lua](../config/script-modules/playlist-selector-data.lua)为唯一有效的原生entry.id分配会话内不复用的正整数UI身份，真实ID0可用，重排保留身份；删除、同ID替换路径或身份歧义会退休旧UIid。名称遵从osd-playlist-entry，序号随真实队列顺序更新，完整路径用于搜索/提示，playing标记不以current或playlist-pos猜测。

打开时定位当前播放项，零OSD等待尺寸有效后再定位；playlist与标题选项观察仅在面板期间存在，有意义的更新保留查询和有效焦点，后续不强制跳回当前项。提交读取最新队列核验ID/路径，释放输入后再次解析最接近执行时的0基索引，才调用playlist-play-index；重选当前项仍执行原生重播。mpv没有按ID播放的原子命令，最后读取与原生命令之间仍不保证其他脚本并发修改的原子性。未新增删除、排序、入队、暂停或持久化写入。

屏幕内主菜单、工具菜单、ModernZ原精确队列命令和tools.selector-playlist均指向新入口；P侧窗切换与管理API不变。共用ASS转义前将媒体文本中的OSD C1控制码显示为可见转义，避免它们改变转义模式；后台播放仍使用控制层原始身份与路径。

### 原生播放统计外观

[stats.conf](../config/script-opts/stats.conf)只设置原生stats脚本支持的字体/等宽数字字体、文字颜色/透明度、描边/阴影和图表颜色/边框。使用Microsoft YaHei UI与Consolas，字号20沿原生默认；ASS颜色为BGR，图表BB8712对应套件强调色#1287BB。统计仍叠加画面，不增加外层窗口或固定背景面板，深色图表底色与文字描边用于可读性。

原生stats.lua仍由宿主核心提供，页面0–5、字段/顺序、图表开关、采样、分页/滚动/搜索和Tab/数字键/Esc均保持。没有设置custom_header、persistent_overlay、vidscale或任何功能选项，不改变其他OSD样式。已有同名个人stats.conf按安装器的未知/修改文件保护处理。样式配置加载与原生输出对照、实际窗口验收分别记录。

### 常用设置基础

[user-settings 模型](../config/script-modules/user-settings.lua)、[控制层](../config/scripts/user-settings.lua)和 [WPF 窗口](../config/helpers/settings-window.cs)提供十类常用设置及工具入口，完整清单和生效规则见[配置说明](configuration.md#常用设置)。`user_settings/open` 对应“工具与设置 > 常用设置…”及稳定动作 `tools.settings-editor`，不新增默认按键。高级配置编辑器和原生快捷键编辑器仍由宿主承载。

`mpvnet-user.json` 继续使用 schema 1 和平面 `settings` 对象。字段类型、数值范围、选项、搜索词、分组和时机由 Lua 模型定义；窗口按元数据构造控件并持各页草稿和载入 revision。模型复用原文 JSON 解析器，只替换本页字段，其他域和未知值保留原文。false、0、空字符串是显式值，保存请求中的 null 表示删除覆盖；新字段即使等于当前默认也保留显式选择，只有原有两项缩放继续沿用等默认省略的兼容行为。恢复默认先改草稿，保存后删除覆盖，不写受管配置。

[settings-options.lua](../config/scripts/settings-options.lua)持有播放选项的应用边界。语言、默认字幕显隐与硬解只在 `on_load` 写 `file-local-options`，位于当前文件选轨／创建解码器之前；保存和轮询不写当前解码器。全屏与置顶仅初始化一次。音量／静音为避免 mpv.net `Player_Initialized` 记忆值与 Lua 初始化竞争，冻结控制层第一次加载的启动快照，到本实例首次 `on_load` 读取宿主最终基线并应用一次；继承不写，之后的保存、轮询和换媒体不改变这一启动目标。首次损坏配置也冻结无覆盖，之后修复留待下一实例。

同一功能脚本内的多个 owner 共用分发器，内部 preview/cancel/commit 追加稳定字段 ID，避免消息注册互相覆盖。owner 支持数字、布尔和字符串；字幕位置与 ModernZ 自动避让、临时字幕调整共享基线，控制栏各选项由 ModernZ 自己同步内部布局／暂停／时间格式状态。高级工具只接受稳定白名单动作，复用宿主原有文件编辑与目录命令；不接受任意文件路径或命令。

控制层发布 `user-data/mpvnet/settings`，包含已保存值、实际值、默认来源、待生效及错误状态。功能模块通过 `user-settings.owner` 管理预览所有者、媒体代次、应用版本及条件恢复；字幕由 subtitle-controls 写属性，控制栏由 ModernZ 改自己的选项和几何。保存值总线 `settings-values` 只同步长期值；其他实例在下一媒体应用，保存实例显式 commit。提交处理主动读取最新总线，避免消息先于属性通知到达时漏应用。保存成功与运行应用失败分别报告。

切媒体结束预览而保留窗口草稿；再次预览需用户操作。后续手动变化使旧预览失去恢复权，自有字幕动作会显式失效预览。mpv 未通知的外部同值赋值无法观测，不能据此判断操作所有权。预览恢复失败保留恢复点并报错，可重开设置重试撤销。运行态标识不写入用户 JSON。

路径仍只写 `script-opts/mpvnet-local.conf`，使用独立 revision，不提供双文件事务。[settings-storage.ps1](../config/helpers/settings-storage.ps1) 的 `SaveLocal` 只接受四个已知路径键，保留未知行、注释及未改行；空值删除覆盖，重复已知键或非法新路径拒绝保存。Capture 新任务重读输出根，已开始任务的 payload 保持；程序路径在实例启动时读取。

窗口绑定父 PID、IPC 和每次打开的新 token，旧窗口消息失效。[settings-chrome.cs](../config/helpers/settings-chrome.cs)通过WindowChrome提供同底色标题栏、系统拖动／缩放和最大化／关闭按钮，ShowInTaskbar=false；按父PID枚举可见、无owner且非子窗／工具窗／不激活弹窗的窗口，选择最大有效窗口作为原生owner，不直接相信MainWindowHandle。显示前设置owner，读回GW_OWNER后才缓存；成功绑定及显式唤回时，只有原生置顶层与父窗不同时才同步，SetWindowPos不激活、不抬升owner、不移动缩放，不设置独立WPF Topmost或循环抢前台。父窗取消置顶时由Windows同步退出置顶层。控制栏DWM预览使用同一已确认句柄，并再次核对有效性与PID，避免将输入提示窗当成播放器画面。验证和NoShow模式不创建窗口句柄。IPC中断保留草稿并禁保存，父进程退出时关闭窗口。窗口消失后控制层结束其预览，仅清理自己的临时请求。回归分别见[运行层](../tests/test_user_settings.py)、[存储](../tests/test_settings_storage.py)、[窗口](../tests/test_settings_window.py)及[标题栏](../tests/test_settings_chrome.py)。

窗口创建前的IPC或请求文件失败会退休本次token，保留原状态错误并显示4秒中文提示；helper异常退出只在会话仍有效时提示，不回显其stdout诊断。用户已关闭窗口或播放器退出后的迟到结果保持静默，重试创建新会话时清除上一轮错误。正常打开、保存和关闭的接口保持。

设置控制层优先直接启动`helpers/KitSettings.exe -RequestPath <临时请求>`，避免在每次打开时启动PowerShell并编译窗口。入口[settings-host.cs](../config/helpers/settings-host.cs)运行同一`SettingsEditor`，保持STA、会话校验、JSON错误与退出码。EXE缺失时仍可使用`settings-window.ps1`源码入口；源码入口不自动预备，已经启动后的失败不盲目再开第二个窗口。保存仍交给原控制层和storage helper。

EXE存在时，控制层在初始化后延迟250ms预备一个新会话，使用`start_hidden=true`请求，保持`editor_visible=false`。窗口先载入匹配token的实时设置，在Hidden状态关联原生HWND、视觉树并完成布局，随后一次性发送`editor-prepared`；`editor-ready`只说明IPC已连接。预备期间不显示或激活窗口，也不取得预览租期。显式打开通过`editor_visible=true`快照及show消息传递意图，订阅前的点击也不丢失；首次Show前按鼠标所在屏幕工作区和原生窗口尺寸复现原居中位置，再绑定主窗并同步窗口层级，避免提前绑owner改变WPF所选屏幕。每个播放器最多一个此类进程。

正常关闭仍退休旧token并结束旧进程，再预备全新的进程和模型，草稿不跨关闭保留。旧进程退出前的显式重开继续排队，不并发新窗口。预备失败静默且不自动循环重试，用户明确打开可重新尝试；已请求打开时的异常沿原中文反馈。父播放器退出取消待预备计时器，并清理对应进程及请求文件。

IPC异步读取完成后唤醒WPF Dispatcher，每批最多64条，串行应用状态、导航和关闭后才决定显示；Run前完成的读取在Application就绪后处理，已退休会话不继续读取或显示。原100ms维护Timer仅处理父退出、超时和预览续期。导航内容仅随草稿标记变化更新，固定配色画刷冻结并在窗口内复用，避免状态通知重建未变化控件。

EXE是以.NET Framework 4.7.2为目标的确定性WinExe，DPI manifest保留system-aware窗口行为。源码与运行资产由[构建工具](../dev-tools/build-settings-window.py)记录输入摘要，普通打包校验源同步而不运行编译器；摘要校验不充当数字签名。`-ValidateOnly`／`-NoShow`供隔离回归使用，界面模型、视图与实际IPC路径保持同源。

[settings-close.cs](../config/helpers/settings-close.cs)在关闭有草稿时提供等宽“保存／不保存／取消”。保存先校验已知冲突与输入，再依分类顺序执行现有独立保存，全部确认成功才关闭；不是跨文件事务。每页写入前发送该模块的editor-refresh(token, nonce)，等待发布状态中的refresh_id匹配，再从已更新基线发起save，避免同一窗口跨JSON域保存时被尚未轮询的旧revision误拒。两控制层仅在合法token且非保存／关闭中接受有限格式nonce，刷新不写盘或改变生命周期。

逐页完成后清除对应草稿；任一失败停止后续保存，保留窗口与未保存草稿，列出已成功保存分类。保存期间阻止重入关闭。结果超时则停止自动推进并禁止重复提交，保留“不保存／取消”的退出路径，明确先前请求仍可能完成；迟到回执只更新已确认状态，不重新启动关闭流程。“不保存”只放弃未提交草稿，不回滚已成功保存的分类；“取消”只返回编辑。关闭流程与跨域确认回归见[SettingsCloseTests](../tests/test_settings_close.py)。

窗口展示由 [settings-window.cs](../config/helpers/settings-window.cs)协调，[settings-controls.cs](../config/helpers/settings-controls.cs)提供语言排序、字体选择器、固定字幕示例、路径浏览和窗口内确认层。这些控件只修改草稿，仍由原控制层保存和预览。字幕示例使用本机字体和草稿比例，不依赖媒体字幕，不保证与ASS／位图字幕排版一致。关闭确认同时统计设置和快捷键草稿；模态层禁用底层输入，关闭时恢复焦点。

控制栏窗口内画面由 [settings-preview.cs](../config/helpers/settings-preview.cs) 注册所属播放器的 DWM 实时缩略图，校验源窗口 PID，将客户区等比例显示在固定预览区域。它复用当前播放器的 ModernZ 渲染，不另起解码器、不保存截图、不转发预览区域输入。切到其他页、搜索结果或打开窗口内模态层时隐藏缩略图；设置关闭释放 DWM 句柄，源窗口最小化／不可用时隐藏画面并提示。布局按 WPF 逻辑单位转换到目标客户区，真实跨 DPI、特殊渲染器及最小化恢复仍需各自验证。

[settings-shortcuts.cs](../config/helpers/settings-shortcuts.cs)提供内嵌动作目录，窗口通过同一IPC连接额外观察`user-data/mpvnet/shortcuts`，面板沿用该模块的token／revision／save契约，不通过设置保存入口改写键位。面板持有快捷键草稿与录键状态，向窗口公开保存状态和全局搜索条目；父窗口统一底部操作和关闭确认。局部搜索、分类或失焦取消录键，全局搜索不修改草稿。两类保存串行；同一JSON的其他域修改导致revision更新时，只有本页所有保存值／覆盖标记或快捷键基线完全未变、且此前未发生冲突才跟进revision；实际本页变化仍保留草稿并禁止覆盖，最终写入继续做原文比较。

菜单只保留常用设置入口，移除重复的用户快捷键项；稳定动作`tools.shortcuts-editor`及`user_shortcuts/open`仍兼容已有用户绑定，显示名改为“打开快捷键设置…”。该入口转发固定消息`user_settings/open-shortcuts`，由设置控制层持有唯一日常编辑窗口，不再从此入口启动旧独立Editor。控制层在初始请求和设置总线发布会话内`open_page`／`open_serial`，只接受快捷键目标，启动期间的重复请求不会因窗口尚未开始观察而丢失。窗口按序号消费一次，清除全局搜索并定位快捷键，保留各页草稿；普通设置入口只唤回已有窗口。保存、内部确认层、原生路径选择器或关闭流程期间保留待跳转请求，由后续Tick在安全时机处理，不改变快捷键保存token。

关闭通知携带最后收到的导航序号。Lua仅将窗口尚未见过的新请求留到旧helper退出后重开；关闭确认中已收到并随关闭放弃的请求不重放。token退休后到进程退出之间的请求同样排队，禁止并存两个设置helper。缺少关闭序号的旧通知仍按原关闭语义处理。快捷键helper继续提供保存接口及旧独立Editor兼容代码，日常编辑由设置窗口负责。

缩放编辑使用百分比滑块；模型发布常用滑块范围和步长，底层存储合法范围保持。窗口载入时仅夹紧滑块手柄，不夹紧草稿或保存值；超范围配置继续显示原百分比，用户主动操作才换成常用范围内值。字幕标签使用“字幕缩放”，保留“字号”等搜索别名。正式设置页仅使用controlbar模式显示源客户区底部35%区域，保留全宽；几何模块的旧subtitles/full模式保留回归兼容，不再作为字幕页的日常预览。几何只依赖容器、源尺寸、模式与位置，OSC缩放值不参与自动适配。实际客户区裁切经窗口外框、客户区原点及 DWM 源纹理尺寸映射到rcSource。纯几何检查见 [SettingsPreviewGeometry](../tests/test_settings_preview.py)。

控制栏页通过 `preview-display(token, controlbar|none|renew)` 请求临时显示。控制层校验当前会话后转发 ModernZ 的 `settings-display-preview(token, begin|end|renew)`；ModernZ 持有3秒显示期限，窗口约每秒续期，续期不能重新创建已撤销的显示状态。此机制不写 visibility 偏好，也不改数值预览所有权。离页、关闭、失联超时、切媒体和显式手动显隐结束临时显示，按当前显隐／暂停策略恢复。只有预览期间的手动显隐会使旧暂停恢复点失效；未使用预览时沿用原行为。显隐回归见 [SettingsDisplay](../tests/test_settings_display.py)。

### 共享保存与既有模块

项目默认由受管配置文件提供。`mpvnet-user.json` 保存用户快捷键与常用设置覆盖，`script-opts/mpvnet-local.conf` 保存本机路径；两者都不属于安装器的受管文件集合。保存使用互斥锁、原内容比较和原子替换；Lua 保存成功后重新读取，其他实例约每秒检查同一文件。未知字段继续保留，损坏文件或不支持的 schema 保持原样。

周期检查仍读取用户配置。设置控制器在两份文件的内容、存在状态、读取错误和字幕预览位置均未变化时跳过重复快照。显式刷新、保存回执和预览仍主动发布。发布失败时下轮重试。

快捷键控制器独立维护生效映射和修订号。上一次成功且无配置错误时，若新计划的命令均未变化，只更新设置状态。真实改键先释放受影响的按键，再应用完整计划。失败时尝试恢复原映射，单独记录未恢复的键，在下次有效应用时一并处理，避免只在失败方案中出现的键被遗漏。

JSON 请求校验、路径检查及原子写入由 [user-preferences-storage.cs](../config/helpers/user-preferences-storage.cs) 的 `UserPreferencesStorage` 提供，不依赖 WPF。快捷键原 `Save` 请求及 `{ok, error, conflict}` 回执保持。settings helper 额外请求 `return_written_text`，成功回执包含实际写入文本，回读时精确比对，避免把随后外部保存误认成本次结果。JSON 存储允许缺少域，但出现的 `shortcuts`、`settings` 必须为对象；字段校验由各自模型负责。

设置和快捷键控制器与截图目录热读共用 [mpvnet-paths.lua](../config/script-modules/mpvnet-paths.lua) 的 `read_config`。限读 256 KiB，分别返回原文、是否存在及错误。删除最后一个路径覆盖后，零字节的 `mpvnet-local.conf` 仍是存在的有效配置，下一次截图使用默认目录。空的用户 JSON 仍按损坏处理。读写失败不能视为恢复默认。回执只在文件仍存在且回读原文匹配时关联本次写入的版本。

本机路径整页请求先按原文解析值计算实际变更，只校验新写入的非空值；未改的UNC／空值行和未知行保留原字节。此规则不放宽配置目标或新路径的安全检查。窗口的IPC命令采集只在ValidateOnly模式分配，正常模式直接发送，避免预览续期累积测试数据。

播放实例的临时状态与这些长期配置分开。增强临时选择和导出格式可跨媒体保留，但不自动跨重启；字幕调整和标记遵从媒体生命周期。观看记录、未知文件和第三方组件数据也不因配置包更新而自动纳管。

画面页的`enhancement.default-preset`复用schema 1用户设置，只有现有五档稳定ID。增强模块通过`initialize_on_ready`消费设置控制层不可变的首次读取快照，持有本实例启动选择；保存、修复首次失败的配置和其他实例同步均只影响后续实例。启动快照晚于首媒体时可应用一次，但不覆盖已经成功的手动选择。设置的有效值表示本实例启动选择，播放中的实际效果仍由`user-data/mpvnet/enhancement`的desired、applied与available表示；HDR禁用、媒体基准和错误恢复沿既有实现。

## 安装与恢复

### 运行文件与旧版接续

[构包清单](../dev-tools/package-map.json)定义本版文件。[历史路径基线](../dev-tools/legacy_runtime.py)记录 0.7.0 的 84 项和 M5 的 13 项增量，供配置包和完整包在写入前核对。改名也可能使旧路径失去覆盖。新增文件只需更新本版清单。个人设置、本机路径、默认播放历史 `watch_history.jsonl`、播放进度和运行缓存不随包导出。

[旧版接续](../src/installer/Core/LegacyInstallation.cs)要求加装期间持续覆盖原有运行文件，以免旧脚本与新脚本同时加载。退役文件前要明确何时恢复被接管的原件。历史集合由[真实旧版夹具](../tests/support/legacy_fixtures.py)复核。已生成的旧包仍按自身清单校验。

### 标准安装与维护

WPF 安装器是独立的 Windows x64 程序，也是完整 EXE 的默认构建入口，支持标准、加装与便携三种方式。用户操作见[安装指南](installation.md)，构建与参数见[开发说明](../CONTRIBUTING.md)。以下分工也适用于再次运行离线安装包和 Windows 应用列表调起的维护程序。

- [构建器](../dev-tools/standard_package.py)复用完整包白名单、上游摘要和确定性 ZIP。先生成不含载荷的维护程序，再将其原始字节嵌入同源安装器，后附 ZIP 和定位字段。[包读取器](../src/installer/Package/PackageBundle.cs)持有只读文件句柄，默认按编译时固定的完整 ZIP 摘要、清单及路径规则核对内容。撤回更新及后续补件可按已经记录的上版大小、完整 ZIP 摘要和版本核对另一份载荷。手选的匹配安装包只提供数据，不运行其中的程序。摘要用于一致性检查，不能替代发行签名。
- [应用入口](../src/installer/Program.cs)将窗口与无人值守请求都交给 [SetupEngine](../src/installer/Core/SetupEngine.cs)。[窗口](../src/installer/UI/SetupWindow.cs)持有草稿、对话框、进度和导航。[Operation](../src/installer/Core/Operation.cs)核对当前安装、目标、归属、缓存和所选范围，产生可展示的计划。执行前取得当前用户的标准安装锁，重算并比较计划。单项修改不代替修复，不补写与用户选择无关的登记。
- `Operation.RecordChange` 标记实际需要执行的动作。`ChangeDescriptions` 提供预览说明，补充说明本身不触发执行。锁内复核仍按计划身份进行，未完成操作走原有的恢复判断。
- [安装记录](../src/installer/Core/Installation.cs)中的 `Part` 数值也写入原件及撤回记录。Base、Ffmpeg、Python、Online、Web、Desktop、StartMenu 的编号固定为 0 至 6。[便携 ZIP 校验器](../dev-tools/portable_zip.py)独立核对公开便携版使用的前四项。
- [%LOCALAPPDATA% 下的状态](../src/installer/Core/Storage.cs)放在 `mpvnet-kit/standard/`。独立的 `installation.json` 记录实例、位置、文件摘要、组件选择及可清理的目录和登记键。安装根下 `player/portable_config/.mpvnet-kit-install.json` 只向旧版“关于”和更新检查提供身份信息，包含标准实例编号，不具备旧维护脚本需要的备份链。标准安装每次维护核对两处身份，移动、重用旧目录或缺失标记时停止。保留配置卸载后，`retained.json` 只用于核实先前位置与可继承的空目录归属。
- [Payload](../src/installer/Core/Payload.cs)把原版播放器放入 `player/`，运行配置放入旁边的 `portable_config/`，排除示例。FFmpeg、Python 和 Deno 使用配置目录中的 `kit-tools/`，选装网络解析时专用 `yt-dlp.exe` 始终放在配置目录。标准版不会接管 PATH 中的独立工具。未变更的归档仅在归档摘要和现有成员均通过核对时复用。当前版本 ZIP 按摘要保存在 `packages/`，提交新版本后才释放旧缓存。卸载可在缺少完整包时完成。
- [WindowsShell](../src/installer/Shell/WindowsShell.cs)生成当前用户的应用登记、文件类型候选入口和快捷方式。只添加可选处理程序，不写入 Windows 的 UserChoice。标准版用专属 ProgID、Capabilities 与 OpenWithProgids 登记候选，命令为带引号的播放器绝对路径和单个带引号的 `"%1"`。不占用上游同名的 `Applications\mpvnet.exe`。标准版和便携版的快捷方式直接指向播放器。安装完成页启动时仍检查播放器和核心摘要。原生进程按 mpv.net 规则读取环境和配置，安装或更新预览检测到其他 `MPVNET_HOME` 时提示，不修改变量。自愿启用网页功能时，官方 Handler、运行库和专用映射放在标准安装的 `web/`，按所选站点生成指南。已有网页关联时默认保留当前指向，切换另行核实。
- [Transaction](../src/installer/Core/Transaction.cs)把文件和登记放在同一个恢复流程中。[Stage](../src/installer/Core/Stage.cs)只记录本次生成的临时文件。[FileStep](../src/installer/Core/FileStep.cs)在目标同卷保留原件，创建或替换前重验目标。待处理日志更名为已提交日志前，恢复按相反顺序撤回。此后仅接续清理。恢复只接受记录中的状态，不能把相符摘要当作任意目录的授权。正常完成后释放临时原件。已提交更新的差异备份由版本撤回逻辑单独维护。
- [RegistryPlan](../src/installer/Core/RegistryPlan.cs)按标准安装格式生成可变更的值，逐项核验，仅移除仍归本实例及已经为空的自建键。登记和快捷方式依据安装记录格式选择模板。从早期 0.8.0（standard/1）更新时核对并移除受管旧启动器，保留相同 ProgID，撤回时按差异备份重新生成旧入口。已改动的外部文件和登记按归属规则处理。卸载提交前保留原维护程序和 Windows 入口。安装包从外部卸载时可直接移除维护程序。维护程序自行卸载时，[ExitCleanup](../src/installer/Shell/ExitCleanup.cs)将自身改名为唯一的临时文件，[退出脚本](../src/installer/Shell/Retire.ps1)在父进程退出后按摘要清理这份临时文件及脚本自身。它不负责安装写入、注册表、缓存或用户数据。Windows PowerShell 5.1 子进程使用 RemoteSigned，不修改账户或计算机策略。启动清理受限时，界面说明待清理位置。
- 卸载不会递归删除安装目录。主动清理只面向[可识别的本地个人数据](../src/installer/Core/Installation.cs)，包含个人设置、快捷键、本机选项、默认历史、播放进度与已知着色器缓存。未知文件、截图、下载、导出和外部历史位置保留。其他播放器显式指向同一配置时不执行个人数据清理。

### 已有播放器加装

- [InstallStore](../src/installer/Core/InstallStore.cs) 按所选播放器父目录的绝对路径（大写、不含结尾分隔符）计算 UTF-8 SHA-256，以 `%LOCALAPPDATA%/mpvnet-kit/addons/<摘要>/` 为维护目录。每份加装有自己的实例编号、维护 EXE、记录、事务、原件和可选缓存。标准安装沿用原目录及记录格式。完整包可以切换目标，维护程序只能读取和操作自己目录中的实例。操作前同时验证路径、实例编号、身份文件及预览摘要。
- [AddonTarget](../src/installer/Core/Addon.cs) 解析已有 `portable_config` 或当前用户的 Roaming 配置。已设置 `MPVNET_HOME` 时拒绝接管。标准安装与其他加装的有效记录、未完成日志都保留原路径占用，即使操作已经移走身份文件。无法穷举未登记的独立播放器，使用 Roaming 时必须向用户说明共用风险。旧版安装记录必须通过专门核验，未完成的旧操作阻止接管。写入和恢复期间沿用 `tools/common.psm1` 的目标配置互斥量，并保留标准版的当前用户互斥量。
- 文件清单沿用标准包的逻辑名称。加装时配置映射到核实过的目录，网页适配器可选地放在播放器旁边，许可、维护程序及网页协议处理器进入独立维护目录。原播放器和核心不属于可写入的清单。加装不登记文件类型、不创建快捷方式，不允许清理个人数据。选择 Windows 维护入口时按实例登记并保留该版本的 ZIP，取消时释放对应登记与缓存。每份登记实例独立保存缓存，不与其他实例共用。网页关联单独选择并保护尚在恢复的协议更改。
- [Original](../src/installer/Core/Originals.cs) 区分首次接管时有原件和原本不存在两种情况。预览枚举与执行使用同一个包读取器，确认后把原件作为文件事务的一部分写入 `originals/`，记录只存逻辑名称、类别和原始摘要。更新不重置这份清单。撤下组件时还原它的原件，保留初始摘要以核对后续再添加时的文件。已撤下的组件不再参与移除时的还原。若受管文件或备份被更改，停止涉及这些文件的操作。最后一次移除恢复仍在接管的原件，未提交操作可以撤销，提交后才清理临时文件和备份。
- [加装试用指南](addon-installation.md) 说明配置选择、维护和移除步骤。[旧版接续](../src/installer/Core/LegacyInstallation.cs)按已知版本的受管文件集合指纹、实际目录和逐文件摘要识别公开版 0.7.0 与 M5。加装时保存原配置与旧收据，原备份不搬动。禁止用旧收据推导播放器或外部工具的所有权，也不沿其备份路径读写。

### 便携安装

- [便携目录](../src/installer/Core/Portable.cs)使用所选目录下的 `.mpvnet-kit`，不进入本机安装目录索引，不保存 ZIP。安装记录的根是 `.`。每次打开时由完整安装包选择的目录或本地维护程序的实际位置绑定到当前路径。新便携格式 `portable/2` 将逻辑清单的 `player/` 映射到根目录，和播放器同级的 `portable_config/` 保留相对收据。旧版 `portable/1` 更新到 `portable/nested/2` 后保留 `player/` 层级。两种布局都直接启动上游 `mpvnet.exe`。旧维护工具拒绝接管这种身份。
- 预览、提交、恢复沿用同一事务。暂存、待恢复文件和提交记录都与目录同行。便携记录不提供可供写入的外部绝对路径。目录不得与标准安装、加装目标或其他便携目录重叠。独立副本各自更新，默认保留个人数据，移除时不依赖安装包。
- Windows 集成限于显式选择的快捷方式和网页关联。绑定摘要区分电脑、用户目录和安装位置，旧布局用安装实例标明入口归属。新布局的 ZIP 副本可共享初始收据，不能仅靠该收据区分本机入口。首次启用快捷方式或网页关联时，为这份副本分配本机标识，和位置摘要一起写入绑定字段。预览和执行复用同一标识。快捷方式说明、网页归属和切换核验均使用该标识。位置变化后旧快捷方式不参与管理，站点选择保留。仅在主动重新关联时重写网页映射，旧位置取自本机登记，整组值匹配且旧目录已离线或不存在时才转移。网页处理器使用的 `web/config.json` 含绝对路径，不能用来选择维护目标。
- 改动网页登记期间，本机原值临时保存在 `%LOCALAPPDATA%\mpvnet-kit\portable-pending`，目录内日志仅存校验摘要。恢复必须匹配本机副本、事务和原位置，完成后清理。涉及快捷方式的中断也要求原位置。详见[便携安装指南](portable-installation.md)。
- [便携 ZIP 构建器](../dev-tools/portable_zip.py)从同版 EXE、构建报告和固定附件推导文件清单，核对未运行过的干净便携安装。ZIP 保存维护记录、许可、工具和相应源码，默认不携带本机入口或用户状态。ZIP 只用于新目录，增量维护继续使用匹配的 EXE。

### 版本撤回与网页切换

- [UndoUpdate](../src/installer/Core/UndoUpdate.cs) 只保存上一份不同载荷的版本、组件清单及所需摘要。更新时复用未变文件，把被替换和退役文件按摘要去重保存到维护目录的 `undo/`。这些文件和安装记录在同一事务内更新。只变更维护程序时保留原撤回点。撤回时保留当前组件、个人数据及较新的维护程序。缺少上版组件或文件时按旧版完整包摘要补齐。撤回后消耗该记录，不能来回跳转。临时事务、首次加装原件和安装包缓存分别管理。
- [网页关联](../src/installer/Core/WebAssociation.cs) 根据有效 USH 命令核对来源目录、身份、文件、播放器映射和登记归属。明确切换前展示两份播放器路径，命令行要求显式授权。目标映射先就绪，再切换协议。切出便携版时撤下其已核实的旧位置映射，恢复则按相反顺序执行。其他安装保留站点和网页组件，维护非当前实例时不主动抢回协议。未经核实的第三方入口不可替换。
- [当前用户适配器](../src/installer/Shell/CurrentUser.cs) 提供按 Windows 用户区分的全局写入互斥量名称，保留既有命名约定。测试替身按独立临时目录隔离锁，避免影响同一账户的其他安装和测试。

### 原有配置维护与完整安装包

以下为旧工具流程，图形向导由 `--backend inno` 显式生成。

安装计划绑定目标目录、包内容、受管文件和恢复记录。统一维护入口的 `Apply`、`Restore`、`Recover` 都要求本次预览的校验值，持锁后再次核对。写入前保存真实备份与日志；恢复只接受日志中记录的操作前后字节，额外修改会阻止恢复。哈希用于一致性检查，不提供对恶意重写整套本地记录的认证。

[完整离线包构建入口](../dev-tools/build-portable-release.py)将 kit 白名单、[上游版本记录](../tools/portable-release.json)和原版 ZIP 纳入同一 manifest。完整包另带固定摘要的 yt-dlp。配置收据只管理 `config/` 的运行文件。网页解析器由安装器在配置事务成功后按需独立补装，复用原子新建操作。已有副本、自行更新或还原配置均不转移其所有权。配置已就绪时补装只写解析器，不创建新收据；补装失败可重新检查并重试。已有播放器走统一维护流程，完整包在计划阶段和执行复检时核对宿主与核心。

[Windows 完整离线安装向导](../src/inno-installer/setup.iss)使用 Inno Setup 的目录、组件、进度和完成页。构建器将一份含 manifest 的 ZIP 和校验摘要编进 EXE；向导调用[维护入口](../tools/inno-maintenance.ps1)校验并展开到本次运行的独立目录。`--extract` 可把相同内容展开到尚不存在的本地绝对路径。标准安装窗口通过命名参数传递所选目录与组件，通过私有临时文件读取计划、令牌与执行结果。

完整包在 `installer-home.psm1` 将用户选择和既有维护计划组合。普通安装与更新直接执行，恢复仍复核原事务令牌。安装器在当前用户的 `%LOCALAPPDATA%/mpvnet-kit/installer.json` 中单独保存最近目录，按播放器路径与配置目录共同识别组件选择和确认保留的网页关联。旧记录兼容安装根目录和 `player` 子目录。多份记录优先匹配当前生效的站点指南，不能唯一确定时提示用户核对，在保存时合并。独立工具在 kit 配置事务后补齐，再运行安装包可以接续。便携构建的 `tools/portable-release.json` 和 manifest 共同校验随包附件。

Inno 完成页和可选的桌面快捷方式共用 [KitPlayerLaunch](../src/player-launch/PlayerLaunch.cs)。[快捷方式模块](../tools/installer-shortcuts.psm1)保存与维护目标匹配的播放器和配置路径。启动程序只在播放器子进程的环境中设置 `MPVNET_HOME`。

[网页关联模块](../tools/browser-connection.psm1)维护当前 Windows 用户的 `ush` 协议和 Handler 中的 `MPVNET` 映射。新建映射指向播放器旁的 `KitWebPlayer.exe`。安装器在 `HKCU\Software\mpvnet-kit\WebPlayer` 中按播放器完整路径记录配置目录。适配器校验观看页地址和同目录 `mpvnet.exe` 的摘要，再仅在适配器进程内设置 `MPVNET_HOME`，由播放器继承。这样无需把浏览器传来的环境变量复制到 .NET Framework 的字典中，可兼容 `Path` 与 `PATH` 同时存在的环境。原播放器仍在时可以保留映射与配置绑定，独立补齐 kit 私有目录中缺失的 Handler 和协议注册。目标消失后重新询问，用户明确改用本次播放器才切换关联。

安装或更改网页组件时，同一模块根据所选站点生成指南和用户脚本，存放在配置目录的 `kit-tools/browser/<摘要>/` 下。安装结果返回生成的指南路径。维护计划同时核对指南、脚本和 `kit-tools/browser/selected.txt`，补齐缺失文件后再更新站点指针。只补建桌面快捷方式时也沿用同一份指南。播放器帮助菜单通过站点指针查找配套文件，缺失时提示补装。没有生成站点目录时才打开配置目录的 `browser/guide.html`。

[新装模块](../tools/portable-install.psm1)校验空目录与附件，在暂存位置解压后将官方程序一次移动到最终的 `player/`。根目录的 `Play.cmd` 仅为启动的子进程指定便携配置。安装器识别此入口后也使用同一配置路径，再在最终目录执行普通 kit 安装事务。若此时 kit 安装中断，可选择已经就位的 `mpvnet.exe` 接续检查或恢复。还原按 kit 收据执行，原版播放器与启动入口保留。窗口与命令行均调用这些计划和事务。

统一维护与当前随包旧install／restore的写入共用`common.psm1`的目标互斥锁，目录句柄仍只负责防路径替换。旧入口在取得互斥后、目录保护后拒绝待恢复标记（包括no-op Apply）；不解析或清理新版日志。旧Restore在锁内读取状态摘要并复核活动收据和文件，写入前拒绝不得修改备份状态。CLI参数、收据格式和正常还原语义保持；用户仍须自行关闭受影响播放器。

## 辅助进程与生命周期

截图、播放列表侧窗、设置和快捷键控制层通过共享的 `mpvnet-paths.lua` 选择请求目录。它先取非空的 `TMP`，再取 `TEMP`，与 Windows helper 对请求文件的目录校验一致。请求文件的命名、读写和清理仍由各自的会话负责。

### 更新检查

[update-check.lua](../config/scripts/update-check.lua)在设置快照就绪后安排本实例的一次启动检查，并持有`KitUpdate.exe -RequestPath`子进程、不可变请求和独立唤回序号文件。自动序号从0开始，手动从1开始；同实例显式打开只递增序号，将正在检查的自动会话转为手动窗口。退出中止子进程并清理本会话文件，迟到的显式打开按helper返回的`last_seen_serial`重放；媒体切换和全屏不触发或延迟检查。`updates.auto-check`属于用户设置，关闭会停止未完成的纯自动任务，重新开启用于下次启动。

[update-check.cs](../config/helpers/update-check.cs)负责安装版本、固定官方Release响应、比较及跨实例检查状态；[update-host.cs](../config/helpers/update-host.cs)协调父进程、异步检查和激活序号，[update-window.cs](../config/helpers/update-window.cs)只展示结果及处理用户明确的浏览器操作。版本取实际配置目录的`.mpvnet-kit-install.json`，仅有界读取安装身份，不依赖历史备份存在，也不将此读取视为完整安装验证；开发／未知版本不自动提示或冒充最新。正式版本只接受数值三段，忽略草稿与预发布。

`.mpvnet-kit-update.json`保存自动检查节流、检查结果及已提示版本，由helper按配置目录互斥并原子更新。标准安装和加装使用本地配置绝对路径。便携版状态以当前配置目录和已核实的便携实例编号绑定，副本保留上次检查时间与提醒记录，各自独立写入。对于旧试用版留下的绝对路径，仅在便携收据有效且原路径符合便携配置布局时兼容读取，不访问旧位置，下次保存时写入相对标记和实例编号。损坏的状态仍需手动检查后重建。自动启动要求首次设置快照有效，检查进程在等待锁后也会核对磁盘偏好。自动请求最多每24小时一次，失败也节流。手动请求可绕过节流，仅复用等待期间实际完成的检查；自动请求转为手动时，若刚得到的是节流结果，则重新检查。自动弹窗仅在发现新版后显示一次，不主动激活、不暂停播放；父进程退出取消检查并关闭窗口。浏览器地址仅来自固定官方仓库及已验证的版本，既不下载包，也不调用安装器。

### 关于与其他窗口

关于窗口由[about-window.lua](../config/scripts/about-window.lua)持有单实例helper及两份自有临时文件：不可变JSON请求保存当前实例版本和父PID，独立序号文件传递重复打开请求。[启动器](../config/helpers/about-window.ps1)校验请求与序号路径配对，[WPF窗口](../config/helpers/about-window.cs)保留父Process对象、验证owner窗口PID，每250ms消费更大的序号并唤回；父进程退出时关闭。关闭回执携带最后处理序号，Lua仅重放窗口停止读取之后的新打开请求，清理仅限本会话文件；媒体切换不关闭窗口。菜单及稳定动作`help.about`转向新入口，原命令在快捷键模型中作为语义别名保留。

版本取当前实例的`user-data/frontend/version`、`mpv-version`与`ffmpeg-version`，MediaInfo版本及各文件最后修改日期读取父进程程序所在目录。读取失败明确显示“未能读取”，不使用固定版本；原mpv.net 7.1.2关于窗的版权和GPL v2信息完整保留。自有窗口属于父播放器但不禁用播放器，不发起联网或打开外部链接；高级用户直接调用宿主底层命令仍可用。验证模式不创建句柄、计时器或显示窗口。

展开包的 WinForms 兼容入口由`tools/installer.ps1`持有检查计划、后台runspace、忙状态及Apply／Restore／Recover调用；[installer-ui.cs](../tools/installer-ui.cs)仅提供WinForms窗口、按钮、可选择的深色文本框和确认窗。旧配置包主区显示目标、状态及一句说明，完整检查结果默认收起；右侧主按钮按状态选择播放器、执行、重新检查或完成关闭，还原独立位于左侧。安装器保留独立任务栏、双向缩放与最小化／最大化；确认窗归属于安装器，默认取消，Esc／关闭取消，摘要与可展开的完整详情分别滚动，按钮固定在右侧。确认期间禁止重入和重新检查，确认返回OK后仍走原计划token复核，核心维护模块未移入界面层。界面构建失败继续保留系统MessageBox兜底。

`KitInstallerTextBox`保留原生Edit的文本选择和复制，以自有细滚动条替代亮色系统条；滚动范围使用EM_GETRECT和实际视觉行间距，不能以Font.Height近似高DPI下的原生行高。确认文本只统一换行用于显示，不修改来源内容。安装计划的releaseNotice按字典成员读取并纳入确认正文；不能用PSObject.Properties判断字典键。此层继续采用现有system-aware DPI，不承诺真实跨屏缩放已验证。

发行包可包含`docs/upgrade-notice.txt`。包读取器只从已通过manifest摘要校验的字节读取该提示，最大4096字节；缺少提示的旧包保持兼容。独立配置包的确认窗口和命令行可读取旧包的 `releaseNotice`。Inno 向导只显示本次安装操作所需的信息。此展示字段不改变安装、备份、冲突保护或事务顺序。

`maintenance.psm1`的`Get-KitMaintenanceReason`统一给维护计划、图形失败摘要和CLI文本输出提供中文原因；含中文路径的英文诊断仍需转换。图形详情及CLI显式`-Details`保留必要的原始技术诊断，JSON错误字段保持原契约。此函数仅负责展示，不改变错误判断、写入或恢复流程。

Capture、Playlist、快捷键、标题路径和媒体信息使用各自拥有的 UTF-8 临时 JSON 文件传参，媒体地址等数据不拼成 shell 命令。

媒体信息的旧`playback_feedback/media-info`动作转发给[media-info.lua](../config/scripts/media-info.lua)，保留原键位与Info按钮。控制层保存打开时的媒体快照及自有请求／唤回序号文件；同一媒体重复打开唤回已有窗，切换媒体后显式打开会先结束旧helper、再生成当前快照，防止两窗并存。网络请求不传URL、请求头或外部轨道地址；标题为URL时使用通用名称。播放进度变化不刷新阅读中的报告。

[media-info-window.ps1](../config/helpers/media-info-window.ps1)校验请求与序号路径配对；[数据层](../config/helpers/media-info-data.cs)读取当前父播放器目录的MediaInfo.dll，以默认Complete=0取得完整原始报告，保留未知字段和行；网络仅使用播放器可取得属性，缺失不猜测。本地读取失败保留可用概览及中文原因。[WPF视图](../config/helpers/media-info-view.cs)负责概览／详情、名称值列、无法结构化的原行、查找及复制；复制详情保留原报告，不复制过滤后的子集。父Process、owner校验、Loaded后轮询、关闭序号及NoShow边界沿关于窗口约定。报告获取与展示分离，不把MediaInfo动态字段压缩成固定概览字段。

Playlist 和快捷键窗口绑定启动它们的播放器 PID、IPC 与 token，关闭时只通知或清理自己的窗口和请求。Capture 用任务 ID、父进程及 Job Object 管理 FFmpeg，失败只清理本任务产生的文件；打开输出目录使用独立请求，不占用导出状态。切换媒体可清除可见区间，但不取消已经开始的导出；媒体代次防止旧任务结果影响新媒体标记。

Playlist在父进程仍存活时遇IPC读取失败或EOF，沿已有helper失败回执退出，由控制层显示中文提示；匹配token的关闭消息、shutdown事件和父进程已退出仍正常结束，不误报连接失败。

Playlist跟随器保持已确认的主窗句柄，不因`Process.MainWindowHandle`在菜单打开期间指向另一个窗口而改绑。首次发现或原句柄失效后按父PID查找无owner的顶层窗口，并排除子窗口、工具窗口和不激活的弹出窗口；不排除普通`WS_POPUP`，以兼容无边框／全屏主窗。主窗隐藏或最小化时保留身份并隐藏侧窗，原主窗销毁后重新发现。

`playlist.open-on-startup`由playlist-controls持有，设置元数据位于窗口页，默认false、startup时机。共享owner通过可选`initialize_on_ready`消费设置控制层不可变的首次读取快照：无需等待首个媒体，提前on_load不消耗启动机会；首次读取失败后修复或后续保存只影响下一实例。它只设置初始显示意图并复用既有start_window，手动切换优先，换媒体／轮询／保存不重新显示，不恢复队列。

Playlist 的 WinForms 控件位于[playlist-window-controls.cs](../config/helpers/playlist-window-controls.cs)，与[侧窗菜单](../config/helpers/playlist-context-menu.cs)和共享键名代码编译为`KitPlaylistWindow.dll`。`playlist-window.ps1`继续负责IPC、视图数据和事件接线，按需加载DLL，不再现场编译；缺失或过期资产由构包检查阻止。未增加启动预热或改变首开后显示／隐藏生命周期。首次IPC快照在首秒使用15ms轮询，收到初始状态或到期后恢复原150ms间隔。

侧窗右键菜单沿用 `src/context-menu/MenuStyles.xaml` 的视觉规格：13 DIP 正文、12 DIP 快捷提示、32 DIP 行高、6 DIP 外圆角，以及相同的颜色、分隔、细线箭头和交互状态。WinForms 展示适配集中在 `playlist-context-menu.cs`，按所属窗口 DPI 换算，保留原生菜单键鼠处理；后续调整菜单视觉时须同步核对这两处。

`PlaylistStyle`集中配色，客户区标题栏沿用设置窗口的视觉；`WM_NCCALCSIZE`将绘制范围扩到整个窗口，`WM_NCPAINT`／`WM_NCACTIVATE`不再进入默认系统框绘制，普通`WM_ACTIVATE`仍由Form处理。保留sizing样式、水平命中映射和`PlaylistFollower`的可见边缘计算。标题栏／底栏尺寸按窗口DPI转为物理像素。关闭按钮仍隐藏窗口；搜索按钮位于底栏右侧，展开后排列输入框、计数和按钮。`PlaylistSearchDismiss`只过滤侧窗自己的鼠标消息，在搜索框外按下时调用既有搜索关闭流程并消费本次按下／抬起及关联双击，避免过滤恢复后误命中别的条目；不拦截其他窗口。失焦收起时不抢回焦点，销毁时移除过滤器。此层不持有真实队列；隐藏句柄、命中及离屏绘制不等同真实跨屏与跟随验收。

侧窗菜单只hook自己的列表WM_CONTEXTMENU，区分鼠标屏幕坐标与键盘调用；行Name保存真实队列ID，打开时捕获目标，执行仍交Lua现有token／ID校验。空白区隐藏条目操作，队列／当前项变化更新使能，已捕获条目消失则关闭菜单。打开／追加／保存转发既有input控制层，首末项使用原宿主指令，上下项复用step，打乱使用原核心命令；搜索只改变本地视图。清空菜单发送实例绑定的`clear-playlist`意图，由输入控制层退休pending请求、递增请求代次后执行核心`stop`（停止并清空，包含当前项）；已确认的独立保存不取消。只清真实队列，不改磁盘文件或来源列表，不绑定新全局快捷键。

菜单打开时释放已转发按键并设置MenuActive，阻断播放器按键转发；关闭时清除临时Delete／Ctrl+F原生ShortcutKeys，防止旧目标影响后续选择。导航、激活和上下文键的重复输入持续被抑制到抬起，新的按下恢复原行为。搜索框保留编辑菜单。全局动作提示读取已应用快捷键状态，本地Delete／Ctrl+F保持；打开对话框前沿原opening-key路径激活父窗。窗口隐藏／移动时关闭菜单，销毁时解除自己的NativeWindow hook和事件订阅。

`PlaylistHover`只管理悬停计时：同目标稳定停留550毫秒显示，5秒后到期，移动或换目标才重新计时；`PlaylistTip`持有并释放自己的WinForms Timer，按鼠标和工作区放置提示。隐藏、失焦、点击、搜索切换和实际原生滚动路径取消旧提示，队列内容只用于当次显示、不落盘。底部计数按钮按文字测量命中范围，不覆盖整条底栏。

Playlist普通侧窗通过`DWMWA_WINDOW_CORNER_PREFERENCE=DWMWCP_ROUND`请求Windows标准圆角，不使用自定义窗口Region或逐像素透明度。父播放器最大化／全屏时请求直角，恢复普通窗口后恢复标准圆角；句柄创建或DWM合成恢复时重新提交。属性不受支持时保留既有窗口，不阻断打开。具体裁切和半径由系统决定；隐藏句柄写入／回读只能证明属性已接受，不能替代实际圆角观感检查。

## 右键菜单展示扩展

[菜单扩展](../src/context-menu/README.md)使用宿主官方 `IExtension`；受管 DLL 位于 `config/extensions/KitContextMenu/KitContextMenu.dll`。宿主后台加载后，扩展转到现有 WPF Dispatcher，用公开的绑定目录、FindMenuItem 和 ItemsControl 所有者找到真实根菜单。仅向该根添加局部资源字典，不改全局样式，不复制菜单树，不访问私有字段，不替换点击处理。近期文件、蓝光标题、章节、轨道、配置方案、设备记忆及开关菜单的输入生命周期继续归宿主。

扩展只给精确命令增加展示标记；互斥项用圆点，开关用勾选。自有附加属性不修改宿主 IsChecked/IsCheckable 或 Tag。动态轨道和设备的 Items 集合变更时补上标记列，宿主新建的容器继续继承局部样式。静态路径存在歧义时不猜测命令映射。原快捷键提示为回退值；每次打开优先读取 `user-data/mpvnet/shortcuts` 的已应用 actions，空 keys 清空显示，未知命令和动态时长保留宿主原值。

公开 ShowMenu 事件在宿主实际打开前更新展示，Opened 为直接打开的补充。样式失败时移除自有资源和订阅并恢复原提示，父窗口开始关闭时停止访问播放器，释放时解除订阅。宿主在关闭阶段销毁原生句柄后仍可能保留非零值，排队中的菜单加载、刷新和诊断写入会复查窗口与播放器的关闭状态。`user-data/mpvnet/context-menu` 仅发布 schema、status、style_version、source 原因码和根数量，不含个人路径。当前兼容宿主固定为 `7.1.2.0+96afc62165b5a1df186fc79c58813f37061ace9a`（内嵌.NET 10.0.1）；其他版本保留原菜单。程序集尚不能加载的宿主由其原扩展加载器处理错误，不承诺此时可发布状态。

DLL 是可重建的受管运行资产，源码和源码摘要随变更一并校验；普通包构建不执行 SDK。更新它沿用安装器的播放器运行检查、摘要、备份和还原，不写个人设置。真实跨 DPI、边缘翻转与键鼠焦点须单独验收；读取显示器 DPI 并不等于通过这些验收。

## 独立弹幕合成

[弹幕入口](../config/scripts/bilibiliAssert/main.lua)持有本实例的临时显隐意图和当前媒体的加载任务。选择器和右键菜单不持有弹幕状态。优先使用随媒体出现的弹幕 XML 轨道标识，浏览器传入的 `cid` 仅供对应输入使用。显式 `load-danmaku` 继续接受单个数字 CID。首次加载遇到次字幕占用时，保留当前媒体的 CID，等到切换为可用的独立模式或按 D 重试才开始转换。一次仅保留一个任务，异步返回时同时核对任务、媒体和当前会话。退出、超时或换片后，旧回调只能清理自己的文件。

[转换器](../config/scripts/bilibiliAssert/Danmu2Ass.py)按 CID 读取公开 XML，校验来源、大小和内容。排序前先排除非有限时间，过滤关键词后写入每媒体独立的 UTF-8 临时事件表。表头为 `KitDanmaku/1`，其后每行依次是媒体秒、类型、RGB 整数、原始字号和正文，以制表符分隔。只保留普通和定位弹幕，不执行脚本。子进程只回传白色／彩色滚动、白色／彩色固定、定位及已写入 ASS 的数量。切换类型和样式优先更新独立层。确需重建 ASS 时，使用同一份事件表和新输出路径，禁止再次下载。旧预览的回调保留当前媒体共享的事件表。媒体卸载后，迟到的回调也会尝试清理对应的事件表。遇到 Windows 临时占用时，脚本在后台限次重试。

常用设置复用 `user-settings.owner`。自动显示读取实例首次快照。按 D 请求开启时，只有收到本次独立层的 `active` 回报或成功选中弹幕 ASS 轨才提示成功并记住开启状态。失败、取消和过期回报不改变跨集开关。预览期间最多额外保留一份与原设置匹配的 ASS 结果，撤销时可直接重新选用。恢复独立显示时，若不需要定位弹幕，直接使用已有事件表。普通弹幕的显示比例从顶部算起，防挡字幕启用时上限为 75%。滚动时间按 10 秒除以速度倍率计算。禁用的类型全部滤掉时不创建合成设备。旧配置的字体或字号自定义默认保留 ASS，原来的 `fps_vf` 只用于识别旧配置。弹幕控制器不再读写视频滤镜。

`danmaku.font` 与 `sub-font` 分别保存，共用设置窗口的本机字体选择器。没有覆盖时沿用 `bilibiliAssert.conf` 的 `fontname`。默认的 `sans-serif` 在独立层映射为 Microsoft YaHei，在兼容路径保留原值。已选字体通过请求中的 `font` 交给 DirectWrite，按本机字体族解析。字体变更与 DPI、字号变化一样触发重新测量和排布。缺少字体时独立层退回微软雅黑，保留保存值。需要 ASS 时把字体计入缓存键，复用事件表重建，保留定位弹幕自带的样式。

[次字幕适配](../config/scripts/bilibiliAssert/ass-track.lua)只为定位弹幕和兼容显示管理自有轨道。加入前后核对主字幕与次槽。选中弹幕轨之前先关闭次字幕样式覆盖，避免暂停时换字体漏掉已经开始的首条弹幕。次字幕选择变化、按 D 或卸载时，适配器重新核对实际轨道。用户改选后保留新选择，只归还仍保持弹幕临时值的显隐和样式选项。选轨失败也归还临时样式。`on_unload` 负责在轨道移除前释放状态，`end-file` 和 shutdown 兜底。自动加载产生的 ASS 轨才标记可随画质重载。独立层启动超时、组件缺失或图形失败可在本媒体改用 ASS。次槽已有其他字幕时保留原选择。若仅定位弹幕无法显示，普通弹幕可以继续播放。

[弹幕扩展](../src/danmaku/DanmakuExtension.cs)与菜单扩展使用同一宿主版本和公开的 `IExtension`。后台核对同目录原生模块与编译时摘要，在 UI 线程检查存活状态并传入宿主窗口和播放器句柄。[原生入口](../src/danmaku/Native.cpp)创建独立 libmpv 客户端，工作线程独占该客户端与图形资源，收到 shutdown 后退出。它只报告弹幕层状态，不写视频、音频、字幕或运动选项。

空闲时只订阅 `user-data/mpvnet/danmaku/request`。请求提供本进程临时事件文件的受限名称、递增序号、样式和过滤值。扩展拒绝任意路径，按序号报告 `surface` 的状态。启用时才观察播放时间、暂停、缓冲、窗口几何和遮挡。隐藏或卸载释放图层、事件表和活动订阅。错误时先撤层再报告，只有所属请求可以回退。

[时间与排布](../src/danmaku/Timeline.h)按媒体秒定位，稳态滚动由 Windows DirectComposition 连续执行，暂停、跳转、变速及明显漂移时重新对齐。[绘制](../src/danmaku/Composition.h)将逻辑字号按窗口 DPI 映射到物理像素，按实际视频区域和文字尺寸排布。常用中英文字形决定最小行距，字体回退使字形更高时按实测高度分配空间。滚动和固定弹幕共用碰撞检查，放不下整行时不跨出设置的显示范围。只为在场文字创建图面。面板打开时收起，控制栏和反馈按整行裁切。屏幕刷新、系统合成与播放负载共同决定用户实际看到的更新频率。

## 原生运动模式

`motion-controls.lua`持有`motion.default-mode`的启动快照和实例内临时选择，通过`set-mode OFF|DISPLAY|BLEND`接收意图，发布`user-data/mpvnet/motion`。仅管理每媒体的`video-sync`与`interpolation`，在`on_preloaded`记录基础值，应用时回读完整组合，失败尝试恢复；不修改硬解、刷新率、tscale或其他画质属性。OFF恢复该媒体基准；输出不适用时回到基准并保留意图，后续适用媒体重新应用。

保存只定义新实例的初始选择，首次读取失败后修复不改变本实例，已经成功的手动选择优先于迟到的首次快照。外部修改受控选项时撤销不再成立的applied状态并保留外部值；输出失效时先回读两项，避免输出通知先到而覆盖外部修改。下一媒体仍使用实例意图。`display_sync_active`直接回读核心并与applied分开，不能把选择模式等同于每帧实际混合。设置窗口仅增加元数据字段，沿用已编译的通用控件。

## 可选声音处理

`audio-controls.lua`以`set-mode OFF|NIGHT`接收当前实例意图，发布`user-data/mpvnet/audio`的desired、applied、available与原因；设置owner持有`audio.default-mode`首次读取快照，保存只影响新实例，成功手动选择优先于迟到快照。OFF即使无法确认清理也停止本实例的启用意图，后续恢复不会自行重新开启。新动作不绑定默认键。

声音模块只通过`af add/remove`管理保留标签`mpvnet-night-audio`，添加前检查不存在同名条目，添加后按完整原生条目核对；读取失败仍保留已成功命令的预期归属，便于之后精确清理。原始模式只移除此标签，不重写完整af链，也不将整个af选项标为file-local，避免撤回用户在播放期间添加的其他滤镜。外部删除、禁用或修改该条目后退出自动接管，直到本实例明确选择模式；同名不同内容不移除。跨客户端读取与命令之间不存在原子比较，不承诺覆盖任意并发改写。

同步`on_unload`在核心恢复文件局部选项和下一媒体配置前清理标签；异步end-file不承担清理。核心可能在卸载前将af写入续播记录，因此`on_before_start_file`先确认标签原本不存在，`on_load`仅回收此后新出现且完整匹配本模块固定配方的条目，再按本实例默认决定是否启用。模块不改历史文件、保存进度入口或watch-later-options，用户其他滤镜保持；预先存在、被改动或禁用的同名条目保留。保留标签和固定配方属于套件实现，逐文件配置不应主动使用该标签。

资格同时检查源轨的可用声道元数据、实际解码声道和输入／输出格式，双声道PCM可用，直通、其他声道和缺音频不应用，不强制下混。换轨先撤自有滤镜，待新解码格式就绪再应用；file-loaded、audio-reconfig及playback-restart消费当前属性。仅在等待格式时临时订阅time-pos，并为暂停换轨提供最多20次、每100ms一次的重查；格式明确、关闭意图或媒体卸载即取消，稳定播放不轮询。菜单圆点按applied标记，夜间项按available禁用并显示原因；扩展释放时恢复原有使能和Tooltip属性来源。

设置字段的choice可带可选tooltip，窗口在真正的ComboBoxItem上显示；声音选项使用已确认的短文案，不加常驻说明。侧栏显示“声音”“组件”，组件排在高级之前，稳定ID仍为audio／paths；关闭时原有设置与快捷键串行保存顺序不随导航排序改变。

## 验证层次

Python 回归使用标准库，Lua 回归执行实际脚本并提供 mpv 替身；Windows helper 检查覆盖真实存储、控件或合成安装目录。字体替身、控件事件、真实播放器运行和用户体验分别提供不同证据，不能互相替代。测试组、环境条件及允许跳过的项目统一见[测试说明](../tests/README.md)。
