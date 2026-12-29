# 开发与打包

本仓库直接维护运行配置、安装器、用户文档、测试和构建工具。用户安装请按对应版本的[安装指南](docs/installation.md)获取完整发行包。

## 开始与完成一个工作包

分支、验收和授权规则以 [AGENTS.md](AGENTS.md#branches-and-integration) 为准。日常操作顺序如下：

1. 用 `git status --short`、`git branch --show-current` 和 `git log -1 --oneline` 核对现场。同一工作包继续使用已有分支；新工作包从本地 `main` 建立 `codex/` 分支。存在无关改动或并行任务时，使用独立 worktree 保留现场。
2. 在工作分支实施，按改动运行必要检查。向用户说明实际验证结果；需要用户验收的部分完成后，再进入合并步骤。
3. 仅暂存本批文件，用 Conventional Commit 创建本地提交；提交应是可独立理解和验证的完整成果。
4. 工作区适合切换且满足合并条件后，切回 `main` 并优先快进合并。例如：

   ```powershell
   git switch main
   git merge --ff-only codex/task-name
   ```

   无法快进时先检查分歧，在已批准范围内处理并保留已有提交；不要通过丢弃改动或擅自重写历史来强行合并。合并引入新的变化时补做相应检查。
5. 报告提交、合并和验证结果。推送及正式发行按对应授权另行执行；分支清理也应保留仍有用途的提交和工作树。

## 目录与环境

- `config/`：通用运行配置、脚本及其依赖。
- `tools/` 和 `Install.cmd`：随安装包交付的安装与维护入口。
- `dev-tools/`：仅供开发者使用的测试入口、清单构建和 ZIP 打包工具。
- `tests/`：回归测试及合成夹具，使用 Python 标准库；部分测试需要 Windows PowerShell 或已有的 Lua 5.1 共享库。
- `docs/`、`assets/`、`licenses/`：文档、演示图片和许可材料；开发架构说明仅在源码仓库提供。

构建需要 Python 3；安装测试使用 Windows 自带的 Windows PowerShell。无需下载新的开发框架。具体测试依赖与跳过条件见 [测试说明](tests/README.md)。

修改模块接口、状态归属或进程生命周期前，先读[架构说明](docs/architecture.md)。面向用户的安装、更新和还原步骤统一维护在[安装指南](docs/installation.md)，配置参数与功能操作分别维护在对应指南中。

## 右键菜单扩展构建

普通打包直接使用已提交的菜单 DLL，不要求安装者或打包者安装 SDK。修改 `src/context-menu/` 的构建输入时，需用本地 .NET 10 SDK 和兼容宿主重新生成运行资产；源码与 DLL 必须一起提交。完整命令、输入摘要及无网络构建说明见[扩展说明](src/context-menu/README.md)。构建输出仍放在全新的仓外目录，不在源码树生成 bin/obj；宿主程序集仅作编译引用，不随包分发。

## 独立弹幕扩展构建

普通打包直接使用 `config/extensions/KitDanmaku/` 下的一对 DLL。修改 `src/danmaku/` 后，在 Windows x64 上使用本地 .NET 10 SDK、Visual Studio 2022 C++ 工具和 Windows 10 或 11 SDK 离线重建。宿主与[菜单扩展](src/context-menu/README.md)相同，只读取程序集引用。

```powershell
python -B dev-tools/build-danmaku.py --host D:/Players/mpvnet.exe --output D:/Builds/danmaku-check
python -B dev-tools/build-danmaku.py --host D:/Players/mpvnet.exe --output D:/Builds/danmaku-check --apply
```

第一条预览输入，第二条写入全新的仓外目录。核对 `build-evidence.json` 后将两份 DLL 一起复制到受管位置，与源码一并提交。托管入口记录全部构建输入及原生 DLL 的摘要，构包时核对两者。源码摘要只能检查版本是否一致。排布、时序、兼容回退与实播的检查见[测试说明](tests/README.md#独立弹幕)。

## 生成测试包

### 设置窗口预编译

普通包携带`config/helpers/KitSettings.exe`，使用Windows现有.NET Framework/WPF，用户无需安装SDK。设置窗口的C#或`src/settings-window/app.manifest`变更后，使用本机.NET 10 SDK及.NET Framework 4.7.2引用程序集离线重建；构建不下载或还原依赖。

```powershell
python -B dev-tools/build-settings-window.py --output D:/Builds/settings-window-check
python -B dev-tools/build-settings-window.py --output D:/Builds/settings-window-check --apply
```

默认只校验源码和全新仓外输出位置；`--apply`才构建EXE及`build-evidence.json`。验证后将输出EXE复制到`config/helpers/KitSettings.exe`，与源码一同提交。构建记录源码、编译器及引用程序集摘要；相同输入可确定性重建。打包会拒绝缺少源码或源码摘要不匹配的EXE；普通打包不调用SDK。旧PowerShell窗口入口保留为源码开发及EXE缺失时的兼容路径，不用于正式包的常规打开。

### 文件输入 helper 预编译

文件选择、输入预检及列表文件读写使用随包的 `config/helpers/KitPlaylistInput.exe`，源码是同目录 `playlist-input.cs` 与 `playlist-files.cs`，应用声明在 `src/playlist-input/app.manifest`。修改输入后执行：

```powershell
python -B dev-tools/build-playlist-input.py --output D:/Builds/playlist-input-check --apply
```

省略 `--apply` 仅预览。与设置窗口相同，使用本机 .NET 10 SDK 和 .NET Framework 4.7.2 引用，不下载依赖；公共构建步骤位于 `dev-tools/managed_build.py`。核对仓外输出的 `build-evidence.json` 后将 EXE 复制回受管位置，源码和运行资产一起交付。普通打包校验源码摘要，不启动编译器。

### 播放列表窗口控件预编译

`playlist-window.ps1`加载随包`config/helpers/KitPlaylistWindow.dll`；固定输入为同目录`playlist-window-controls.cs`、`playlist-context-menu.cs`和`shortcut-key-names.cs`。修改这些输入后执行：

```powershell
python -B dev-tools/build-playlist-window.py --output D:/Builds/playlist-window-check --apply
```

构建和源码摘要校验沿用上述本地托管程序工具，目标是DLL，不附带独立应用清单。核对仓外证据后将DLL与源码一起交付；日常启动不再调用C#编译器，普通构包也不启动SDK。

### 更新检查窗口预编译

更新检查使用随包`config/helpers/KitUpdate.exe`，目标为Windows现有.NET Framework/WPF。修改`update-check.cs`、`update-window.cs`、`update-host.cs`或`src/update-window/app.manifest`后，用现有离线构建环境执行：

```powershell
python -B dev-tools/build-update-window.py --output D:/Builds/update-window-check --apply
```

省略`--apply`仅预览。核对仓外构建证据后将EXE复制回`config/helpers/KitUpdate.exe`，与源码一起交付；普通构包验证源码摘要，不调用SDK。检查器只提供版本查询与浏览器发行页入口，安装事务仍归`tools/`。

### 安装向导的试用交接

交付试用前，从本次生成的 EXE 分别走一次首次安装和上一试用版的原位更新。在隔离目标中打开向导上的每个入口，覆盖浏览目录、组件调整、返回、取消、网页关联、维护确认、完成页和浏览器指南。补装、还原、冲突和报错等分支按本次可达行为建夹具。给每一步及弹窗留一张实际截图，逐张检查默认选择、文字是否完整、按钮与实际动作是否一致，以及关窗后用户从哪里继续。构建者亲自看图并验证操作结果，另一位审查者独立检查构建输入、生成包与用户流程。修正后在最终 EXE 上重走受影响路径，再向用户交付安装包和截图索引。

### 构建安装包

在仓库根目录执行。将示例输出位置换成一个全新的仓外目录；不要指向播放器、源码检出或其他 Git 仓库。

```powershell
python -B dev-tools/build-package.py --source . --destination C:/Temp/mpvnet-kit-trial/package --map dev-tools/package-map.json
python -B dev-tools/build-package.py --source . --destination C:/Temp/mpvnet-kit-trial/package --map dev-tools/package-map.json --apply
```

第一条仅预览，显式 `--dry-run` 与默认行为相同；第二条才写入清单文件及生成的 `manifest.json`。已有受管文件遭外部修改、未知文件碰撞或清单退役项会停止构建，保留现场处理，不整目录覆盖。

源目录与输出目录按规范路径检查隔离，拒绝符号链接和Windows重解析点（包括junction）。源码构包时若清单含菜单DLL，其构建输入必须完整且摘要匹配；已有生成包压ZIP仍从清单校验，不需要SDK。私有配置／维护状态文件及超过4096字节的升级告知会在写入前被拒绝。

构建清单中的版本号表示候选包版本，不代表已经公开发行。正式发行前须确认版本、发行说明及下载入口；当前公开版本以 README 的发布状态说明为准。

运行生成目录中的 `Install.cmd` 可试用完整安装器；自动测试使用各自的合成目标。`--apply` 仅授权构建输出，不安装到播放器。

## 测试

在仓库根目录使用统一入口。无参数时显示帮助；`--list` 只列出测试类与前置条件，不运行测试。允许跳过的项目见下方测试说明。

```powershell
python -B dev-tools/run-tests.py
python -B dev-tools/run-tests.py --list
python -B dev-tools/run-tests.py --profile core
```

按改动选择 `core`、`lua`、`helpers` 或 `install`，需要组合时重复 `--profile`，例如：

```powershell
python -B dev-tools/run-tests.py --profile core --profile lua
```

入口检查所选测试组的前置条件，并保留原有测试环境变量。缺少必要条件或出现未列入允许范围的跳过时，整次运行失败；报告中应区分通过、失败和允许跳过的项目。测试组范围、环境变量、夹具准备及具体用例说明统一见[测试说明](tests/README.md)。历史发行夹具默认读取本仓库保留的提交，不需要另一个代码仓库。测试使用 Python 标准库，本地运行无需安装 pytest 或 GitHub Actions 工具。

### Windows CI

推送到 `main`、新建或更新 PR 时，GitHub Actions 会运行 [Windows CI](.github/workflows/ci.yml)。也可在 **Actions → Windows CI → Run workflow** 手动运行。要在本地复现，按[测试说明](tests/README.md)准备安装器所需的工具和历史提交，将 `MPVNET_TEST_LUA51` 指向已有的 Lua 5.1 共享库，再运行以下命令。

```powershell
python -B dev-tools/run-tests.py --profile core --profile lua --suite installer
```

工作流检出完整历史，使用 Windows 镜像中的 .NET 10 SDK 和 .NET Framework 4.7.2 引用程序集。它核对 [Lua 5.1.5 官方源码](https://www.lua.org/ftp/)的 SHA-256 后，用 MSVC 临时编译测试 DLL。编译时用 `/MT` 静态链接 C 运行库，避免 Python 的区域设置影响 Lua 对 UTF-8 字节的分类。本地若遇到中文被误判为控制字符，可按工作流中的命令重建测试 DLL。

日常 CI 会检查仓库内的命令快照、默认按键和快捷键映射，允许跳过需要上游 `InputHelp.cs` 的源码对照。升级 mpv.net、调整快捷键动作目录或修改命令快照时，合并前必须另行完成[上游快捷键对照](tests/README.md#上游快捷键对照)，记录上游提交号和检查结果。

CI 只运行上述回归，不构建或发布正式发行件。涉及真实播放、系统登记或窗口交互的改动仍需按场景另行验收。

## 界面入口清单

界面改造前后，可执行 `python -B dev-tools/inventory-ui.py`，只读输出菜单、稳定动作 ID、窗口和反馈相关源码引用，并记录输入文件摘要。需要留证时，将标准输出保存到本批新的仓外证据目录。

此工具只读取源码，不读取个人播放器配置、不启动窗口，也不判断入口是否实际可见。动态菜单、间接调用、异常状态及实际键鼠路径仍需人工核对；引用数量不代表界面覆盖率。它不随安装包分发。

## 打包与发行

### 完整离线安装程序

构建使用本地保存的官方 mpv.net Windows x64 portable ZIP、yt-dlp、Deno、Python 嵌入式发行版、URL Scheme Handler、FFmpeg 及其对应源码。[附件记录](tools/portable-release.json) 固定每个文件的 SHA-256。默认从播放器 ZIP 所在目录取其余附件。可用 `--yt-dlp` 单独指定解析器，用 `--component-dir` 指定其他附件所在的目录。

### 默认安装器与维护入口（WPF）

同一份离线 EXE 支持[独立标准安装](docs/standard-installation.md)、[已有播放器加装](docs/addon-installation.md)和[便携安装](docs/portable-installation.md)。新 EXE 默认使用 WPF。旧版配置可按[接续指南](docs/legacy-installation.md)核对后加装。ZIP 夹具及旧版收据维护命令沿用原流程。两种图形安装程序的参数和可管理范围不同。

复用上方固定附件与源文件清单，使用本地 .NET 10 SDK 和 .NET Framework 4.7.2 引用程序集。使用全新的仓外位置，不需要 `--iscc`。

```powershell
python -B dev-tools/build-portable-release.py --upstream D:/Inputs/mpv.net-v7.1.2.0-portable-x64.zip --destination D:/Builds/standard/package --output D:/Builds/standard/mpvnet-kit-0.9.0.exe
```

先核对预览，追加 `--apply` 才写入。构建报告记录输入、SDK、引用、维护程序、ZIP 和 EXE 摘要。程序编译文件逐项列在 [standard_package.py](dev-tools/standard_package.py)。标准版和便携版的播放入口均为原版 `mpvnet.exe`。旧启动器仅用于历史格式兼容。

- `--extract <新目录>` 将内置离线包解到已有父目录下的全新本地目录，不进行安装。展开包内的旧维护脚本不读取新安装的归属清单。
- `--manage` 和 `--uninstall` 打开当前用户的管理或卸载确认窗口。无人值守入口为 `--quiet status` 和 `--quiet <动作> --dir <标准安装根目录>`。后者支持 `install`、`modify`、`repair`、`update`、`rollback`、`recover`、`uninstall`。加 `--preview` 仅检查。未指定预览时先检查再执行，错误返回非零。GUI 子系统程序需要等待进程结束并重定向标准输出才能可靠取得 JSON。
- `install` 可传 `--features`，省略时沿用首页推荐选项。调整组件时，`modify` 必须传完整的最终选择。可选项为 `ffmpeg,python,online,bilibili,youtube,video,audio,playlists,desktop,start`，单独用 `none` 表示不选可选功能。`modify` 和 `repair` 可用 `--source` 提供匹配的完整离线包。`uninstall` 默认保留个人数据，`--purge` 才清理可确认的个人数据。
- 加装以 `--quiet status --player <mpvnet.exe 的绝对路径>` 查询。写入命令以 `--player <mpvnet.exe 的绝对路径>` 替代 `--dir`。加装的可选项为 `ffmpeg,python,online,bilibili,youtube,register`，最后一项同时控制 Windows 登记和离线缓存。禁止 `--purge`。执行前使用 `--preview` 核对目录、原件和警告，尤其注意多份播放器共享 Roaming 配置的情况。
- 便携版使用 `--quiet status --portable <便携版根目录>`，其他动作也以 `--portable <便携版根目录>` 替代 `--dir`。可选项为 `ffmpeg,python,online,bilibili,youtube,desktop,start`。没有离线缓存，补充文件时传入匹配的完整安装包。已选网页组件的便携版移动后，可单独执行 `--quiet modify --portable <新目录> --rebind-web` 重新关联，不能同时更改其他选项。核对旧目录和副本的文件、协议与快捷方式，确认未误接管其他实例。
- `rollback` 撤回上次已完成的套件更新。先用 `--preview` 核对，`NeedsSource` 为真时用 `--source` 提供上版原包。保留当前维护程序和组件选择。恢复未完成的事务仍使用 `recover`。
- 首装或添加网页组件前用 `--preview` 检查 `WebSwitchFrom`。有值时必须核对来源播放器，明确切换才追加 `--switch-web`。已经装有网页组件时，单独运行 `--quiet modify --dir <标准版根目录> --switch-web`，不传 `--features`。其他安装方式换用 `--player` 或 `--portable`。移动便携版后用 `--rebind-web`，若需从别的安装切换再同时传 `--switch-web`。无法核实原程序及登记时拒绝切换。
- 实际登记、默认应用和卸载验收只在专用隔离环境进行。命令行调用与真窗口要分别核验，并保留前后文件集合、登记、进程和缓存证据。对外发布前仍需按发行流程单独确认签名、版本和回归范围。

FFmpeg 命令行程序由 [构建脚本](dev-tools/build-ffmpeg.sh) 从固定的 FFmpeg、x264、libwebp、dav1d 和 zlib 源码在 Linux 上交叉编译。将记录中的五个源码压缩包放在同一目录，准备 x86_64 MinGW-w64 GCC、NASM、Meson、Ninja、pkg-config 和 make 后，运行 `bash dev-tools/build-ffmpeg.sh <源码目录> <全新输出目录>`。脚本不下载依赖。将产出的 `ffmpeg.exe` 放到附件目录。更新脚本或附件后，应核对本地 H.264、HEVC、AV1 输入、MP4 和动图输出及字幕转 LRC，再同步版本、摘要及原文许可。

更换播放器版本时，核对宿主及其内置依赖的版本，用目标版本的 `InputHelp.cs` 完成[上游快捷键对照](tests/README.md#上游快捷键对照)，并人工复核默认按键的变化。在 `licenses/` 保存对应版本的许可和第三方声明，在 `dev-tools/package-map.json` 的 `portable.files` 中登记随完整 EXE 交付的原文及来源。

网页播放适配器的源码在 `src/web-player/WebPlayer.cs`。播放器版本或适配器源码改变时，用 `python -B dev-tools/web_player_build.py --output D:/Builds/web-player-check` 在全新目录重建，把输出的 `KitWebPlayer.exe` 复制到 `tools/`。完整包构建会同时校验源码与目标播放器的摘要。

旧 Inno 向导的桌面快捷方式和完成页仍使用[兼容启动器](src/player-launch/PlayerLaunch.cs)。修改 `src/player-launch/PlayerLaunch.cs` 或更新播放器版本后，运行 `python -B dev-tools/player_launch_build.py --output D:/Builds/player-launch-check`，在全新目录构建并将 `KitPlayerLaunch.exe` 复制到 `tools/`。完整包构建会核对启动器源码及目标播放器的摘要。

### 构建可直接运行的便携 ZIP

用本次构建的完整 EXE 创建全新、未启动的便携实例。只选 FFmpeg、Python 和网络视频解析，不创建本机入口。按示例替换工作目录和文件名，先预览，检查通过后再写入。请保留同次构建输出的 JSON 报告。

```powershell
$work = 'D:\Builds\kit-090'
$exe = "$work\mpvnet-kit-0.9.0.exe"
$seed = "$work\seed"
$zip = "$work\mpvnet-kit-0.9.0-portable.zip"
$playerZip = 'D:\Inputs\mpv.net-v7.1.2.0-portable-x64.zip'
New-Item -Type Directory -Path $work -ErrorAction Stop
python -B dev-tools/build-portable-release.py --upstream $playerZip --destination "$work\package" --output $exe --apply | Set-Content -Encoding utf8 "$work\build.json"
if ($LASTEXITCODE) { throw 'EXE build failed' }
$cmd = '--quiet install --portable "' + $seed + '" --features ffmpeg,python,online'
foreach ($suffix in ' --preview','') {
    $p = Start-Process $exe -ArgumentList ($cmd + $suffix) -WindowStyle Hidden -PassThru -Wait -RedirectStandardOutput "$work\plan.json"
    if ($p.ExitCode -or (Get-Content "$work\plan.json" -Raw | ConvertFrom-Json).Warnings) { throw 'Check the portable plan' }
}
$inputs = @('--installer',$exe,'--build-report',"$work\build.json",'--portable',$seed,'--output',$zip)
python -B dev-tools/build-portable-zip.py @inputs --dry-run
if ($LASTEXITCODE) { throw 'ZIP check failed' }
python -B dev-tools/build-portable-zip.py @inputs --apply
```

[ZIP 工具](dev-tools/build-portable-zip.py)只读取可信构建输入及上述实例，拒绝多余文件、链接和不匹配的组件、收据或摘要。将结果解压到另一个空目录，验证原生启动、移动、两份副本的独立维护、同版修复和旧版原位升级。用户只能用新版完整 EXE 更新已有目录。直接给 `build-portable-release.py` 传 `--output *.zip` 得到的是旧的安装测试夹具。

### 兼容构建（Inno Setup）

需要复现旧向导时明确指定 `--backend inno`。旧向导及展开目录内的 PowerShell 工具只能维护旧版记录，详见[旧向导说明](docs/inno-installation.md)。

使用 [Inno Setup 6.7.4 官方发行](https://github.com/jrsoftware/issrc/releases/tag/is-6_7_4)中的 `innosetup-6.7.4.exe`。将官方文件的 SHA-256 与 [工具链记录](dev-tools/inno-toolchain.json) 比对，并按 [上游验证说明](https://jrsoftware.org/inno-setup/downloads/verify)校验签名或发行证明。若希望将编译器放在单独的仓外目录，可用上游安装程序的便携模式。

```powershell
.\innosetup-6.7.4.exe /CURRENTUSER /LANG=English /PORTABLE=1 /NOICONS /TASKS="" /DIR="D:\BuildTools\Inno-6.7.4" /SILENT
python -B dev-tools/build-portable-release.py --upstream D:/Inputs/mpv.net-v7.1.2.0-portable-x64.zip --backend inno --iscc D:/BuildTools/Inno-6.7.4/ISCC.exe --destination D:/Builds/mpvnet-kit/package --output D:/Builds/mpvnet-kit/mpvnet-kit-0.9.0.exe
```

默认只预检，核对附件、宿主、核心、网页启动程序和简中资源。提供 `--iscc` 时一并核对工具链。追加 `--apply` 后才启动经过校验的编译器。构建在临时目录内生成完整的包树和一份确定性 ZIP，并把同一份 ZIP 及其 SHA-256 传给 [Inno Setup 脚本](src/inno-installer/setup.iss)。展开目录、EXE 和 SHA-256 校验文件写入全新的仓外位置。构建报告记录脚本、工具链、ZIP、EXE 和 manifest 的摘要，供发行核对。

双击 EXE 打开图形向导。开发调试可以检查展开的包目录，或把 `--output` 指向 `.zip`，生成同样内容的 ZIP 夹具。生成 ZIP 不需要 Inno Setup。原始附件位于包内的 `upstream/`，FFmpeg 对应源码位于 `upstream/sources/`。简体中文消息来自上游标明兼容 Inno Setup 6.5.0+ 的 [官方译本](https://github.com/jrsoftware/issrc/blob/is-7_1_1/Files/Languages/ChineseSimplified.isl)，以 [工具链记录](dev-tools/inno-toolchain.json) 中的摘要校验。保留译者署名及 [Inno Setup 许可](licenses/inno-6.7.4/LICENSE.txt)。

### 配置包测试夹具

```powershell
python -B dev-tools/prepare-release.py --source C:/Temp/mpvnet-kit-trial/package --output C:/Temp/mpvnet-kit-trial/mpvnet-kit-migration-test.zip
python -B dev-tools/prepare-release.py --source C:/Temp/mpvnet-kit-trial/package --output C:/Temp/mpvnet-kit-trial/mpvnet-kit-migration-test.zip --apply
```

默认检查文件摘要、许可和包内文档链接，`--apply` 才生成 ZIP 及同名 `.sha256` 校验文件。包内容只来自白名单；开发工具、测试、协作说明和本地资料均不交付。

每个工作包使用新的仓外输出目录。已用于交付或留证的候选包、ZIP 和测试目录应保留原样，不将历史证据目录复用为下一次构建目标。

正式发行应从已确认、干净的源码提交生成新包，记录源码提交、EXE、内嵌包和 manifest 的摘要。核对内嵌文件与白名单源码、上游附件的字节对应关系。README 与 Release 正文经用户确认后再生成正式发行件。

发行授权后，在确认的源码提交创建 Tag。GitHub Release 只上传完整离线安装 EXE 和便携 ZIP。上传后，将 GitHub 显示的两份附件的 SHA-256 分别与本地构建摘要比对，并将核对结果保存在发行记录中。保留旧发行及恢复资料。
