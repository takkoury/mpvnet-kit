using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MpvNetKit.Setup.Views;
using static MpvNetKit.Setup.WindowLayout;

namespace MpvNetKit.Setup
{
    internal sealed partial class SetupWindow
    {
        // One unsaved form per target. Switching players must not transplant a
        // draft into another player which happens to use the same configuration.
        sealed class InstallDraft
        {
            internal string Path;
            internal SetupOptions Options;
            internal bool Expanded, RememberBili, RememberYouTube;
        }

        readonly Dictionary<string, InstallDraft> drafts =
            new Dictionary<string, InstallDraft>(StringComparer.OrdinalIgnoreCase);
        string DraftKey
        {
            get
            {
                if (state.Portable) return "portable\0" + state.Root;
                return state.Addon ? state.Root + "\0" + state.ConfigPath : "";
            }
        }

        InstallDraft Draft(bool reset)
        {
            InstallDraft draft;
            if (!drafts.TryGetValue(DraftKey, out draft))
            {
                draft = new InstallDraft { Path = state.Root };
                drafts.Add(DraftKey, draft);
            }
            if (reset || draft.Options == null)
            {
                // The snapshot accounts for already registered web handlers.
                draft.Options = state.Options.Copy();
                draft.RememberBili = draft.Options.Bilibili;
                draft.RememberYouTube = draft.Options.YouTube;
            }
            return draft;
        }

        void StandardFolder(StackPanel body, InstallDraft draft, Button install)
        {
            var field = new TextBox {
                Text = draft.Path ?? "", TextWrapping = TextWrapping.Wrap,
                MaxLines = 4, MinLines = 1, VerticalContentAlignment = VerticalAlignment.Center,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Padding = new Thickness(0, 3, 0, 3), AcceptsReturn = false
            }.Identified("InstallPath", "安装位置");
            field.SetResourceReference(TextBox.ForegroundProperty, "Ink");
            field.SetResourceReference(TextBox.CaretBrushProperty, "Ink");
            var edit = new Border {
                Child = WithIcon(Glyph.Folder, field, 17), CornerRadius = new CornerRadius(4),
                MinHeight = 34, Padding = new Thickness(10, 1, 8, 1), BorderThickness = new Thickness(1)
            };
            edit.SetResourceReference(Border.BackgroundProperty, "Field");
            edit.SetResourceReference(Border.BorderBrushProperty, "Edge");
            field.IsKeyboardFocusWithinChanged += delegate {
                edit.SetResourceReference(Border.BorderBrushProperty, field.IsKeyboardFocusWithin ? "Focus" : "Edge");
            };
            var browse = Command("Browse", "浏览…", () => {
                try
                {
                    string folder = SetupPicker.Folder(this, field.Text);
                    if (folder != null) field.Text = folder;
                }
                catch (Exception ex) { Ask(this, "无法选择安装位置", Text(ex.Message)); }
            });
            browse.MinWidth = 88;
            body.Children.Add(Label("安装位置").Spaced(bottom: 7));
            body.Children.Add(Pair(edit, browse).Spaced(bottom: 16));
            field.TextChanged += delegate {
                string clean = field.Text.Replace("\r", "").Replace("\n", "");
                if (field.Text != clean) field.Text = clean;
                draft.Path = clean;
                install.IsEnabled = !string.IsNullOrWhiteSpace(clean);
            };
            install.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        }

        FrameworkElement PortableFolder()
        {
            var paths = Stack(PathLine("便携版目录", state.Root, "CurrentPath"),
                PathLine("配置目录", state.ConfigPath, "PortableConfig").Spaced(5));
            var browse = Command("Browse", "浏览…", PickPortable);
            browse.MinWidth = 88;
            return Stack(Surface(Pair(paths, browse, 405)),
                Hint("播放器、配置和维护程序放在一起。请移动或复制整个文件夹。").Spaced(6));
        }

        FrameworkElement AddonPreview(SetupPlan plan)
        {
            return Stack(Label("所选播放器"), Text(Location.Player, 13).Identified("AddonPlayer").Spaced(4, 12),
                Label("套件将写入此配置目录"), Text(state.ConfigPath, 13).Identified("AddonConfig").Spaced(4),
                Warnings(plan.Warnings),
                Hint("如果其他播放器也在使用此目录，请返回，改用独立的配置目录后再选择播放器。").Spaced(7),
                Label("本次将更改").Spaced(15), Bullets(plan.Changes),
                Hint("如有文件需要替换，移除套件时会恢复备份的原件。").Spaced(8));
        }

        void InstallSelection(InstallDraft draft)
        {
            var request = Request(SetupAction.Install);
            if (!state.Addon && !state.Portable) request.Root = draft.Path.Trim();
            request.Options = draft.Options.Copy();
            CheckPlan(request, plan => {
                if (state.Addon)
                {
                    if (!Ask(this, "核对加装内容", AddonPreview(plan), "加装套件", "返回")) return;
                }
                else if (plan.Warnings.Length > 0 && !Ask(this, "确认安装", Stack(Hint(plan.Request.Root),
                    Warnings(plan.Warnings)), "安装", "返回")) return;
                Apply(plan, state.Addon ? "正在加装套件" : state.Portable ? "正在安装 mpv.net 便携版" : "正在安装 mpv.net");
            });
        }

        void Installation(bool resetOptions = false)
        {
            var draft = Draft(resetOptions);
            var options = draft.Options;
            bool expanded = draft.Expanded;
            var top = new WrapPanel();
            top.Children.Add(Text(state.Addon ? "给现有 mpv.net 加装套件" :
                state.Portable ? "安装 mpv.net 便携版" : "安装 mpv.net", state.Addon ? 22 : 25,
                strong: true).Identified("PageTitle"));
            if (!state.Addon) top.Children.Add(Text(state.Portable ? PlayerVersion : PlayerVersion + "　·　标准安装",
                13, "Soft").Spaced(8, left: 10));
            var summary = Text("", 14, "Soft").Identified("FeatureSummary");
            var body = Stack(WithTargets(top), summary.Spaced(5, 18));
            if (!string.IsNullOrWhiteSpace(state.Notice))
                body.Children.Add(Text(state.Notice, 13, "Warn").Spaced(bottom: 12));
            var install = Command("Install", state.Addon ? "加装套件…" : "安装", () => InstallSelection(draft), "Primary");
            install.IsDefault = true;
            if (state.Addon) body.Children.Add(AddonPaths().Spaced(bottom: 16));
            else if (state.Portable) body.Children.Add(PortableFolder().Spaced(bottom: 16));
            else StandardFolder(body, draft, install);

            Action refresh = null;
            var web = Choice("OptWeb", "从网页打开 mpv.net", options.Web, enable => {
                if (!enable)
                {
                    draft.RememberBili = options.Bilibili;
                    draft.RememberYouTube = options.YouTube;
                }
                if (enable && !draft.RememberBili && !draft.RememberYouTube) draft.RememberBili = draft.RememberYouTube = true;
                options.Bilibili = enable && draft.RememberBili;
                options.YouTube = enable && draft.RememberYouTube;
                refresh();
            });
            Action syncSites = () => {
                if (!options.Web)
                {
                    draft.RememberBili = draft.RememberYouTube = true;
                    GiveFocus(web);
                }
                refresh();
            };
            var bili = Choice("OptBilibili", "B 站", options.Bilibili, on => { options.Bilibili = on; syncSites(); });
            var youtube = Choice("OptYouTube", "YouTube", options.YouTube, on => { options.YouTube = on; syncSites(); });
            var websites = new Border {
                Child = Flow(bili, youtube), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(17, 0, 0, 0)
            };
            websites.SetResourceReference(Border.BorderBrushProperty, "Edge");
            body.Children.Add(Flow(web, websites));
            body.Children.Add(Hint("勾选后将设置本机关联。要显示网页按钮，还需在浏览器里安装扩展并导入脚本。")
                .Spaced(4, left: 25));
            var webMove = state.Portable ? Text("网页关联仅在本机生效。移动后，请在“管理组件”中重新关联。", 13, "Warn")
                .Spaced(4, left: 25) : null;
            if (webMove != null) body.Children.Add(webMove);

            var ffmpeg = Choice("OptFfmpeg", "导出片段、提取字幕", options.Ffmpeg,
                on => { options.Ffmpeg = on; refresh(); }, "FFmpeg");
            var python = Choice("OptPython", "显示 B 站弹幕", options.Python,
                on => { options.Python = on; refresh(); }, "Python");
            var online = Choice("OptOnline", "网络视频解析", options.Online,
                on => { options.Online = on; refresh(); }, "yt-dlp、Deno");
            var enableOnline = Command("AddOnline", "勾选“网络视频解析”", () => {
                online.IsChecked = true;
                GiveFocus(web);
            }, "Link");
            var dependency = Stack(Text("从网页打开视频需要 yt-dlp。如已自行安装，可跳过。", 13, "Warn"), enableOnline)
                .Spaced(6, left: 25);
            body.Children.Add(dependency);
            body.Children.Add(Rule().Spaced(16, 5));

            var custom = new StackPanel();
            var fold = Command("ToggleOptions", "", () => {
                expanded = !expanded;
                refresh();
                if (expanded) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() => custom.BringIntoView()));
            }, "Plain");
            var collapsedHint = Hint("").Identified("SystemChanges");
            collapsedHint.TextAlignment = TextAlignment.Right;
            var reset = Command("Recommended", "恢复推荐选项", () => Installation(true), "Link");
            var toggleGroup = new Grid { Children = { collapsedHint, reset } };
            var tools = Stack(Label("附加功能").Spaced(bottom: 6), ffmpeg, python.Spaced(5), online.Spaced(5),
                Hint("粘贴链接或从网页打开视频时使用。").Spaced(2, left: 25));
            var shell = state.Addon ? RegistrationOptions(options, () => refresh()) :
                state.Portable ? Stack(Label("创建快捷方式").Spaced(bottom: 6), Shortcuts(options, () => refresh()),
                    Hint("仅在本机生效，移动后请重新创建。").Spaced(4)) :
                Stack(Label("右键“打开方式”").Spaced(bottom: 6), Associations(options, () => refresh()),
                Hint("添加 mpvnet-kit，保留已有默认应用。").Spaced(3),
                Label("创建快捷方式").Spaced(15, 6), Shortcuts(options, () => refresh()));
            var details = Pair(tools, shell, 502, 22, true).Spaced(11, 6);
            var disclosure = Pair(fold, toggleGroup, 440);
            disclosure.SizeChanged += (s, e) => collapsedHint.TextAlignment = e.NewSize.Width < 440 ?
                TextAlignment.Left : TextAlignment.Right;
            custom.Children.Add(disclosure);
            custom.Children.Add(details);
            body.Children.Add(custom);

            var size = Text("", 13).Identified("InstallSize");
            var cache = Text("", 12, "Soft").Identified("CacheSize");
            var note = Stack(size, cache);
            refresh = () => {
                draft.Expanded = expanded;
                web.Reflect(options.Web);
                bili.IsEnabled = youtube.IsEnabled = options.Web;
                bili.Reflect(options.Bilibili);
                youtube.Reflect(options.YouTube);
                webMove?.Visible(options.Web);
                dependency.Visible(options.Web && !options.Online);
                var features = Names(options.Ffmpeg ? "片段导出" : null, options.Python ? "B 站弹幕" : null,
                    options.Online ? "粘贴链接播放" : null);
                summary.Text = features == "" ? "未选择附加工具。" : "支持" + (features.StartsWith("B") ? " " : "") + features + "。";
                if (state.Addon) summary.Text = "保留 mpv.net " + PlayerVersion + "。" + summary.Text;
                string links = ShortcutNames(options);
                string shortcutSummary = links == "" ? "不创建快捷方式" : links + "快捷方式";
                string types = FileTypes(options);
                collapsedHint.Text = state.Addon ? (options.Register ? "在 Windows 设置中管理套件" : "不添加 Windows 维护入口") :
                    state.Portable ? "不关联文件类型  ·  " + shortcutSummary :
                    (types == "" ? "不添加“打开方式”入口" : "打开方式　" + types) +
                    "\n保留已有默认应用  ·  " + shortcutSummary;
                long estimate = state.EstimateBytes(options);
                string package = state.PackageBytes > 0 ? Math.Max(1, Math.Round(state.PackageBytes / 1048576d)) + " MB " : "";
                bool retainCache = KeepsPackage(options);
                size.Text = estimate > 0 ? (state.Portable ? "便携安装  ·  " : "") + "约需 " + Math.Ceiling(estimate / 1048576d) + " MB" :
                    state.Portable ? "便携安装" :
                    retainCache ? "保留" + (package == "" ? "" : "约 " + package) + "安装包缓存" : "仅加装套件";
                cache.Text = state.Portable ? "不登记应用，不缓存安装包" : !retainCache ? "不保留安装包缓存" :
                    estimate > 0 ? "含 " + package + "安装包缓存" : "用于离线修复和添加组件";
                string caption = expanded ? "收起安装选项" : "自定义安装选项";
                string color = expanded ? "Accent" : "Ink";
                fold.Content = WithIcon(expanded ? Glyph.Up : Glyph.Down, Text(caption, 14, color), 15, color, 8);
                fold.Identified("ToggleOptions", caption);
                collapsedHint.Visible(!expanded);
                reset.Visible(expanded);
                details.Visible(expanded);
            };
            refresh();
            ShowPage("InstallPage", body, note, Command("Cancel", "取消", Close), install);
            escape = () => {
                if (!expanded)
                {
                    if ((state.Addon || state.Portable) && state.CanSelect) BackToStandard();
                    else Close();
                    return;
                }
                expanded = false;
                refresh();
                GiveFocus(fold);
            };
            if (resetOptions) GiveFocus(reset);
        }

        StackPanel RegistrationOptions(SetupOptions options, Action changed)
        {
            var note = Hint("").Spaced(4, left: 25);
            Action explain = () => {
                string amount = state.PackageBytes > 0 ?
                    "约 " + Math.Max(1, Math.Round(state.PackageBytes / 1048576d)) + " MB " : "";
                note.Text = options.Register ? "在“已安装的应用”中添加套件，保留" + amount + "安装包缓存，方便离线维护。" :
                    state.Options.Register ? "移除 Windows 入口及安装包缓存，保留已加装的套件。" :
                    "不保留安装包缓存。以后修复或添加组件时，请准备原安装包。";
            };
            var register = Choice("OptRegister", "在 Windows 设置中管理套件", options.Register,
                value => { options.Register = value; explain(); changed(); });
            explain();
            return Stack(!state.Installed ? Label("套件维护").Spaced(bottom: 6) : null, register, note);
        }

        static FrameworkElement Associations(SetupOptions options, Action refresh)
        {
            return Flow(
                Choice("OptVideo", "视频", options.Video, b => { options.Video = b; refresh(); }),
                Choice("OptAudio", "音频", options.Audio, b => { options.Audio = b; refresh(); }),
                Choice("OptPlaylists", "播放列表", options.Playlists, b => { options.Playlists = b; refresh(); }));
        }

        static FrameworkElement Shortcuts(SetupOptions options, Action refresh)
        {
            return Flow(
                Choice("OptDesktop", "桌面", options.Desktop, b => { options.Desktop = b; refresh(); }),
                Choice("OptStartMenu", "开始菜单", options.StartMenu, b => { options.StartMenu = b; refresh(); }));
        }

        static string Names(params string[] labels)
        {
            var selected = new List<string>();
            foreach (string label in labels) if (!string.IsNullOrEmpty(label)) selected.Add(label);
            if (selected.Count <= 1) return string.Join("", selected);
            string last = selected[selected.Count - 1];
            selected.RemoveAt(selected.Count - 1);
            string first = string.Join("、", selected);
            return first + (first[first.Length - 1] < 128 ? " " : "") + "和" + (last[0] < 128 ? " " : "") + last;
        }

        static string ShortcutNames(SetupOptions options)
        {
            return Names(options.Desktop ? "桌面" : null, options.StartMenu ? "开始菜单" : null);
        }

        static string FileTypes(SetupOptions options)
        {
            return Names(options.Video ? "视频" : null, options.Audio ? "音频" : null,
                options.Playlists ? "播放列表" : null);
        }

        static string Sites(SetupOptions options)
        {
            return Names(options.Bilibili ? "B 站" : null, options.YouTube ? "YouTube" : null);
        }

        void Installed(SetupResult result)
        {
            var options = state.Options;
            var body = Stack(WithIcon(Glyph.Success, Text(state.Addon ? "套件已加装" :
                state.Portable ? "mpv.net 便携版已安装" : "mpv.net 已安装", 24, strong: true)
                .Identified("PageTitle"),
                26, "Accent", 14).Spaced(6, 16), Warnings(result.Warnings));
            Action<string, string, string, Button> row = (symbol, heading, detail, action) => {
                action.MinWidth = 134;
                var info = WithIcon(symbol, Stack(Label(heading), Hint(detail).Spaced(4)), gap: 13);
                body.Children.Add(Pair(info, action, 385).Spaced(15, 15));
                body.Children.Add(Rule());
            };
            if (state.Addon)
            {
                body.Children.Add(Target());
                if (!state.CanLaunch) body.Children.Add(Hint("请按原来的方式启动 mpv.net。"));
            }
            else if (state.Portable)
            {
                body.Children.Add(Target());
                body.Children.Add(Label("从便携版目录启动和维护").Spaced(6, 4));
                body.Children.Add(Hint("双击 mpvnet.exe 启动播放器，用 mpvnet-kit.exe 管理此目录。"));
                body.Children.Add(Hint("移动或复制时，请带上整个文件夹。建议另存安装包，以便修复或添加组件。").Spaced(4, 10));
            }
            else if (options.Video || options.Audio || options.Playlists)
                row(Glyph.Video, "设为默认播放器", "如需双击文件直接播放，请在“默认应用”中选 mpvnet-kit。", Defaults());
            if (options.Web)
                row(Glyph.Web, "启用 " + Sites(options) + " 的网页播放按钮",
                    options.Online ? "本机已关联。还需在浏览器里安装扩展并导入脚本。" :
                    "还需自行准备 yt-dlp，并在浏览器中安装扩展、导入脚本。", Command("Guide", "查看步骤…", Guide));
            if (state.Addon)
            {
                body.Children.Add(Label("以后如何维护").Spaced(12, 4));
                body.Children.Add(Hint(options.Register ?
                    "可在 Windows 的“已安装的应用”中管理套件，也可以重新运行安装包并选择这份播放器。" :
                    "重新运行安装包并选择这份播放器，或从“目录详情”查看维护程序的位置。").Spaced(bottom: 8));
            }
            else if (state.Portable) body.Children.Add(FolderLink().Spaced(12, 8));
            else if (!options.Desktop && !options.StartMenu)
                row(Glyph.Folder, "以后从安装目录启动",
                    "打开 player 文件夹，双击 mpvnet.exe 启动播放器。", FolderLink("Action"));
            else body.Children.Add(FolderLink().Spaced(12, 8));
            ShowPage("InstalledPage", body, Command("Manage", state.Addon ? "管理套件" : "管理此安装", () => Manage(), "Link"),
                Command("CloseSetup", "关闭", Close), Launch());
        }
    }
}
