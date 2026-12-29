# mpvnet-kit

**一套基于 mpv.net 的界面与功能定制方案。追求播放质量，以及播放器本身好用、实用、易用。**

基于 mpv.net 和 ModernZ，对大量操作逻辑与反馈重新设计，开发大量实用功能。

当前公开版本为 **0.9.0**，见 [Releases](https://github.com/takkoury/mpvnet-kit/releases)。

当前验证的基线为 mpv.net 7.1.2 / libmpv 0.41。版本变化见[变更记录](CHANGELOG.md)。

![mpvnet-kit 主界面](assets/screenshots/overview.png)

## 主要特性

- **好用、实用、易用的控制栏设计**：基于 ModernZ 整理控制栏布局、图标与提示，将速度、音量、画面增强和截图格式放入悬停浮层；配合自动隐藏、本地缩略图、章节与时间预览，让常用操作集中在视频周围。
- **重做操作反馈体系，更符合逻辑**：梳理播放、定位、字幕和音频操作，提供长按空格临时加速、分级跳转、逐帧、标记与循环；用简短文字和按钮状态反馈显示操作结果。
- **更好用的快捷键编辑**：在常用设置的快捷键页，按类别浏览可绑定的功能，每项最多绑定两组按键；支持独立搜索、冲突提示和恢复默认。个人键位独立保存。
- **快速切换画面增强方案**：默认 Original，可恢复当前媒体的原生渲染基准；提供配置好的 Scaling 缩放、Deband 去色带和 Anime4K-L/S 增强预设方案，保持原帧率。
- **Bilibili 独立弹幕**　看 24 帧视频时，弹幕也能流畅滚动，视频保留原有帧率。在同一屏幕上缩小窗口，弹幕字号保持不变。普通滚动和固定弹幕可以与主、次字幕同时显示。
- **各种特色实用功能**：
    - **快速截取分享**：支持源 PNG 截图，以及按起止时间导出 MP4、WebP 或 GIF；结果可复制到剪贴板，输出按媒体标题整理。
    - **字幕调整模式**：支持快速调整延迟、位置和大小；支持快速复制当前字幕文本、按字幕时间定位。
    - **网络播放增强**：支持网络视频与直播的播放；支持从网页与播放器之间的互相接续观看，观看网络视频时，支持切换清晰度、音轨语言。
- **独立播放列表窗口**：播放列表以独立侧窗展示，跟随主窗口位置，支持搜索、拖动排序、追加文件和双击切换；右键菜单集中常用文件与队列操作。可自动补充同目录的同类媒体，也可设置启动时打开侧窗。
- **轻量文件组织**：支持音视频混排，打开或追加文件夹时可选择包含子文件夹；可载入 M3U／M3U8，也可将当前列表保存为 M3U8。图片可通过默认关闭的选项纳入列表。
- **常用设置集中管理**：从右键「工具与设置 → 常用设置…」调整字幕、弹幕、声音、窗口、控制栏、画面、解码、输出路径和快捷键。支持跨分类搜索、按页草稿、保存、撤销和恢复默认。
- **统一的界面与中文提示**：播放列表、安装器、媒体信息、右键菜单和屏幕内选择列表采用统一样式；常用设置提前在后台准备，减少打开等待。
- **字幕与控制栏预览**：字幕语言用列表排序，字体可搜索并查看示例，位置和缩放通过滑块调整；控制栏在设置窗口内实时预览，无需回到视频窗口手动呼出。
- **安装、更新与还原**：标准安装、便携安装和加装都可以单独管理组件。更新时备份有变化的文件，移除加装内容时恢复首次加装前的原件。

具体按钮、快捷键和使用条件见[功能与操作指南](docs/features.md)。

<details>
<summary><strong>OSC 控制栏</strong></summary>

![音量、倍速、画面增强、复制格式与本地缩略图](assets/screenshots/controls.png)

</details>

<details>
<summary><strong>右键菜单</strong></summary>

![右键菜单级联样式](assets/screenshots/context-menu.png)

</details>

<details>
<summary><strong>屏幕内选择器</strong></summary>

![音轨选择器界面示意](assets/screenshots/selector.png)

</details>

<details>
<summary><strong>Bilibili 弹幕设置</strong></summary>

![弹幕设置与字体示例](assets/screenshots/settings-danmaku.png)

右键打开「工具与设置 → 常用设置… → 弹幕」，可以搜索本机字体，调整字号、显示区域、不透明度和滚动速度，选择要显示的弹幕类型。播放时按 `D` 开关弹幕，切集时沿用当前窗口的选择。

独立弹幕无法启用时，播放器会尝试兼容模式（ASS）。兼容模式和指定位置的高级弹幕需要空闲的次字幕轨。详见[弹幕操作指南](docs/features.md#bilibili-弹幕)。

</details>

<details>
<summary><strong>常用设置</strong></summary>

![常用设置界面示意](assets/screenshots/settings.png)

字幕示例不依赖当前视频是否有字幕；实际字幕效果仍取决于字幕格式和自带样式。关闭时可保存所有未保存分类、不保存或取消。

</details>

<details>
<summary><strong>快捷键设置</strong></summary>

![快捷键设置界面示意](assets/screenshots/settings-shortcuts.png)

</details>

<details>
<summary><strong>更多演示：播放列表、字幕调整与片段截取</strong></summary>

![播放列表布局](assets/screenshots/playlist.png)

右侧空间不足时，播放列表采用实际覆盖布局。

![字幕调整反馈](assets/screenshots/subtitle.png)

![片段截取演示](assets/screenshots/capture.webp)

动图选取 3:00–8:00 的片段，展示 A、B 标记及导出时的区间染色；等待时间已压缩。

</details>

## 安装与更新

从 [Releases](https://github.com/takkoury/mpvnet-kit/releases) 下载完整安装包（EXE）或便携版（ZIP）。

- **[标准安装](docs/standard-installation.md)**：运行安装包。
- **[已有 mpv.net](docs/addon-installation.md)**：为现有播放器加装套件。
- **[便携版](docs/portable-installation.md)**：解压 ZIP，运行 `mpvnet.exe`。

**从 0.8.0 升级**：退出播放器，运行新版完整安装包并选择已有安装；便携版选「便携安装」并选择原目录，**请勿用 ZIP 覆盖**。手动修改过弹幕配置的用户请先看[更新与撤回](docs/installation.md#5-更新与撤回)。

**从 0.7.0 升级**：选择「给已有播放器加装套件」，详见[旧版接续指南](docs/legacy-installation.md)。

详细步骤和冲突处理见[安装指南](docs/installation.md)。

### 特色功能推荐组件

以下工具已经随安装器提供，安装后也可在「管理组件」中添加或移除。

- [FFmpeg](https://www.ffmpeg.org/download.html) 用于片段导出和字幕行提取。
- [Python](https://www.python.org/downloads/windows/) 用于加载和转换 B 站弹幕。
- [yt-dlp](https://github.com/yt-dlp/yt-dlp) 和 [Deno](https://deno.com/) 用于网络视频解析。

要从网页调起播放器，请勾选「从网页打开 mpv.net」，选择站点。安装完成后点「查看步骤…」，按提示在浏览器中安装扩展并导入脚本。

## 文档导航

| 指南 | 内容 |
| --- | --- |
| [安装与个人配置维护](docs/installation.md) | 安装准备、更新与还原、冲突处理 |
| [功能与操作](docs/features.md) | **快捷键**、控制栏、字幕、弹幕、Playlist、截图与增强 |
| [配置说明](docs/configuration.md) | 本机路径、外观、键位和个人参数 |

版本变化见[变更记录](CHANGELOG.md)。

## 本项目 Roadmap
- [x] **观看与操作体验**：基于 `mpv.net`，忠于片源，还原片源原本的色彩与质量；设计全新的鼠标、键盘快捷键逻辑，定制各种实用操作
- [x] **构建好用好看的控制栏**：基于 `ModernZ`，优化视觉设计，完全重做功能布局、操作逻辑、提示反馈
- [x] **配置安全安装/升级恢复**：图形安装器自动识别配置目录，更新前备份相关文件，并提供还原入口
- [x] **统一界面与常用设置**：对 OSC、右键菜单、设置中心、所有选择器等各类 mpv 界面进行统一
- [x] **轻量内容文件组织**：文件夹与可选递归入队、音视频混排、轻度图片管理、播放列表文件读写
- [x] **自动检查更新**：自动或手动检查正式版本，提示后由用户下载和安装
- [x] **完整播放器发行包**：一个离线安装程序支持已有播放器更新和新装
- [ ] （学习中，暂缓）评估视听体验的增强方案
- [x] **网络播放扩展**：支持分享链接与网页续看、片单连播、在线清晰度与配音切换、断流续播和直播重进等等多项功能。详见[网络播放指南](docs/features.md#9-网络播放)。
- [x] **Bilibili 弹幕体验升级**　支持独立滚动、固定字号、字幕避让和类型过滤，可在[常用设置](docs/configuration.md#弹幕组件)中调整并预览。
- [ ] 统一所有区域和界面的视觉设计语言
- [ ] 丰富播放器可配置性、多语言支持、更多外观美化……

## 致谢与许可

感谢以下项目的作者、维护者与贡献者：

- [mpv](https://github.com/mpv-player/mpv) / [mpv.net](https://github.com/mpvnet-player/mpv.net)：播放核心与 Windows 播放器。
- [ModernZ](https://github.com/Samillion/ModernZ)：控制栏及界面定制的基础。
- [thumbfast](https://github.com/po5/thumbfast)：进度条缩略图预览。
- [Anime4K](https://github.com/bloc97/Anime4K)：画面增强所用的 shader。
- [MPV-Play-BiliBili-Comments](https://github.com/itKelis/MPV-Play-BiliBili-Comments)：弹幕加载与转换组件的来源。

可选功能还使用 [External Player](https://greasyfork.org/zh-CN/scripts/518677-external-player)、[URL Scheme Handler](https://github.com/LuckyPuppy514/url-scheme-handler)、[FFmpeg](https://www.ffmpeg.org/)、[Python](https://www.python.org/)、[yt-dlp](https://github.com/yt-dlp/yt-dlp) 和 [Deno](https://deno.com/)。

独立自有代码、配置和文档采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)；第三方组件及其派生修改分别遵循各自许可。完整来源、归属和许可范围见[组件许可](LICENSES.md)。
