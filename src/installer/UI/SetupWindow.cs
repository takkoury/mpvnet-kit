using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static MpvNetKit.Setup.Views;
using static MpvNetKit.Setup.WindowLayout;

namespace MpvNetKit.Setup
{
    internal sealed partial class SetupWindow : Window
    {
        SetupServices services;
        readonly ContentControl screen = new ContentControl {
            Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        readonly Border busyLayer;
        readonly TextBlock busyTitle = Text("", 24, strong: true).Identified("ProgressTitle");
        readonly TextBlock busyStatus = Text("").Identified("ProgressStatus");
        readonly TextBlock busyPercent = Hint("").Identified("ProgressPercent");
        readonly TextBlock busyLocation = Label("安装位置");
        readonly TextBlock busyPath = Text("", 13).Identified("ProgressPath");
        readonly TextBlock busyNote = Hint("").Identified("ProgressNote");
        readonly FrameworkElement busyTarget;
        readonly ProgressBar meter = new ProgressBar { Height = 6, Maximum = 100 }.Identified("Progress");
        SetupSnapshot state;
        Action escape;
        Func<bool> canLeave;
        bool Busy { get { return busyLayer.Visibility == Visibility.Visible; } }

        internal SetupWindow(SetupServices services, bool uninstall)
        {
            this.services = services;
            this.Identified("SetupWindow");
            Title = "mpvnet-kit 安装程序";
            Prepare(this, 644);
            busyTarget = Stack(busyLocation.Spaced(16, 6),
                Surface(WithIcon(Glyph.Folder, busyPath)));
            var progress = Stack(busyTitle, busyTarget, Pair(busyStatus, busyPercent).Spaced(22, 9),
                meter, busyNote.Spaced(16)).Spaced(26, 26, 28, 28);
            progress.VerticalAlignment = VerticalAlignment.Center;
            meter.SetResourceReference(ProgressBar.ForegroundProperty, "Fill");
            meter.SetResourceReference(ProgressBar.BackgroundProperty, "Line");
            busyLayer = new Border {
                MinHeight = 165,
                Child = new ScrollViewer {
                    Content = progress, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
                }
            };
            busyLayer.SetResourceReference(Border.BackgroundProperty, "Paper");
            Content = new Grid { Children = { screen, busyLayer } };
            BeginWork("正在检查安装环境");
            RoutedEventHandler ready = null;
            ready = delegate {
                Loaded -= ready;
                ReadState(uninstall);
            };
            Loaded += ready;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (Busy || (canLeave != null && !canLeave())) e.Cancel = true;
            base.OnClosing(e);
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            if (Busy || e.IsRepeat) return;
            (escape ?? Close)();
        }

        void ShowPage(string name, FrameworkElement body, FrameworkElement left, params Button[] buttons)
        {
            canLeave = null;
            escape = null;
            screen.Content = Page(body, left, buttons).Identified(name);
        }

        void GiveFocus(FrameworkElement item)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                if (item.IsVisible && item.IsEnabled && IsActive) Keyboard.Focus(item);
            }));
        }

        void BeginWork(string title, SetupRequest request = null, bool applying = false)
        {
            busyTitle.Text = title;
            bool config = request != null && state.Addon && !string.IsNullOrEmpty(state.ConfigPath);
            busyLocation.Text = config ? "配置目录" : state?.Portable == true ? "便携版目录" : "安装位置";
            busyPath.Text = config ? state.ConfigPath : request?.Root;
            busyTarget.Visible(!string.IsNullOrEmpty(busyPath.Text));
            busyPercent.Text = "";
            busyStatus.Text = applying ? "正在准备…" : "";
            busyNote.Text = applying ? WorkNote(request) : "";
            busyNote.Visible(applying);
            meter.IsIndeterminate = true;
            meter.Value = 0;
            screen.IsEnabled = false;
            // Keep the form stable during a quick preflight. Once executing,
            // fit the window to this operation instead of the previous form.
            screen.Visible(!applying);
            busyLayer.Visible(true);
        }

        string WorkNote(SetupRequest request)
        {
            switch (request.Action)
            {
                case SetupAction.Install:
                    if (state.Addon) return "保留原播放器。移除套件时会恢复首次加装前的原件。";
                    if (state.Portable) return "播放器、配置和维护程序都在此目录内。以后请移动或复制整个文件夹。";
                    return request.Options.Web ? "安装完成后，可按指南在浏览器中添加网页播放按钮。" :
                        "安装完成后，可直接启动播放器。";
                case SetupAction.Update:
                    return "保留个人设置、播放记录和已选组件。";
                case SetupAction.Rollback:
                    return "仅恢复上次更新前的版本，保留个人设置和播放记录。";
                case SetupAction.Repair:
                    return "补回缺失内容，保留已有文件和个人设置。";
                case SetupAction.Modify:
                    return "只应用本次确认的更改，保留个人设置和播放记录。";
                case SetupAction.Uninstall:
                    if (state.Addon) return "恢复首次加装前的原件，保留原播放器和个人文件。";
                    return request.Purge ? "同时清理本次确认的个人数据。自行添加的文件会保留。" :
                        "个人设置、快捷键和播放记录会保留。";
                default:
                    return "恢复后会重新检查安装状态。";
            }
        }

        void EndWork()
        {
            busyLayer.Visible(false);
            meter.IsIndeterminate = false;
            screen.Visible(true);
            screen.IsEnabled = true;
        }

        async void ReadState(bool uninstall)
        {
            BeginWork("正在检查安装环境");
            try
            {
                state = await Task.Run(() => services.Read());
            }
            catch (Exception ex)
            {
                EndWork();
                ShowPage("UnavailablePage", Stack(Text("暂时无法检查安装", 23, strong: true),
                    Text(ex.Message).Spaced(14, 18)), null, Command("CloseSetup", "关闭", Close),
                    Command("Retry", "重新检查", () => ReadState(uninstall), "Primary"));
                return;
            }
            EndWork();
            Route(uninstall);
        }

        void Route(bool uninstall = false)
        {
            Title = ("mpvnet-kit 安装程序   " + state.Version).TrimEnd();
            if (state.Pending) Recovery();
            else if (uninstall && state.Installed) Removal(true);
            else if (uninstall)
                ShowPage("AbsentPage", Stack(Text(state.Addon ? "没有找到可移除的套件" :
                    state.Portable ? "没有找到可移除的便携版" : "没有找到可卸载的标准安装", 21, strong: true),
                    Hint(state.Notice).Spaced(8)), null, Command("CloseSetup", "关闭", Close, "Primary"));
            else if (!state.Installed) Installation();
            else if (state.CanUpdate && !state.Addon) UpdatePage();
            else Manage();
        }

        InstallLocation Location
        {
            get { return new InstallLocation(state.Root, state.Addon, state.ConfigPath, state.MaintenancePath,
                    state.Portable, flatPortable: state.FlatPortable); }
        }

        string ModeName { get { return state.Portable ? "便携安装" : state.Addon ? "加装套件" : "标准安装"; } }

        bool KeepsPackage(SetupOptions options)
        {
            return !state.Portable && (!state.Addon || options.Register);
        }

        void BackToStandard()
        {
            SwitchTarget(() => services.SelectPlayer(null), "正在检查标准安装", "无法打开标准安装");
        }

        void PickPlayer()
        {
            if (Busy || !state.CanSelect) return;
            try
            {
                string player = SetupPicker.Player(this, state.Addon ? state.Root : null);
                if (player != null)
                    SwitchTarget(() => services.SelectPlayer(player), "正在检查播放器和配置目录", "无法使用这份播放器");
            }
            catch (Exception ex) { Ask(this, "无法选择播放器", Text(ex.Message)); }
        }

        void PickPortable()
        {
            if (Busy || !state.CanSelect) return;
            try
            {
                string folder = SetupPicker.Folder(this, state.Portable ? state.Root : null, portable: true);
                if (folder != null)
                    SwitchTarget(() => services.SelectPortable(folder), "正在检查便携版目录", "无法使用这个便携版目录");
            }
            catch (Exception ex) { Ask(this, "无法选择便携版目录", Text(ex.Message)); }
        }

        async void SwitchTarget(Func<SetupServices> select, string checking, string failure)
        {
            if (Busy || !state.CanSelect || state.Pending) return;
            BeginWork(checking);
            try
            {
                // Keep the previous engine, form and draft intact until both
                // the player and its actual configuration have been resolved.
                var candidate = await Task.Run(select);
                var snapshot = await Task.Run(() => candidate.Read());
                services = candidate;
                state = snapshot;
                screen.Content = null;
            }
            catch (Exception ex)
            {
                EndWork();
                Ask(this, failure, Text(ex.Message));
                return;
            }
            EndWork();
            Route();
        }

        FrameworkElement WithTargets(FrameworkElement heading, bool offerUpdate = false)
        {
            var choices = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            if (offerUpdate)
                choices.Children.Add(Command("Update", "查看更新…", UpdatePage, "Link"));
            if (state.CanSelect)
            {
                if (state.Addon || state.Portable)
                    choices.Children.Add(Command("BackToStandard", "返回标准安装", BackToStandard, "Link"));
                if (!state.Portable || state.Installed)
                    choices.Children.Add(Command("SelectPortable", state.Portable ? "其他便携版…" : "便携安装…",
                        PickPortable, "Link"));
                string caption = state.Addon ? "更换播放器…" :
                    state.Installed ? "选择已有播放器…" : "给已有播放器加装套件…";
                choices.Children.Add(Command("SelectPlayer", caption, PickPlayer, "Link"));
            }
            if (choices.Children.Count == 0) return heading;
            return Pair(heading, choices, choices.Children.Count > 3 ? 560 : choices.Children.Count > 1 ? 538 : 435);
        }

        SetupRequest Request(SetupAction action)
        {
            return new SetupRequest {
                Action = action, Root = state.Root,
                Options = (state.Options ?? SetupOptions.Recommended()).Copy()
            };
        }

        // Keep the existing form and its draft until a current, executable plan
        // has been obtained. A chosen package is part of that request only.
        async void CheckPlan(SetupRequest request, Action<SetupPlan> ready)
        {
            while (!Busy)
            {
                BeginWork("正在核对本次操作", request);
                SetupPlan plan;
                try
                {
                    plan = await Task.Run(() => services.Preview(request));
                }
                catch (Exception ex)
                {
                    EndWork();
                    Ask(this, "暂时无法继续", Text(ex.Message));
                    return;
                }
                EndWork();
                if (!plan.NeedsSource)
                {
                    ready(plan);
                    return;
                }
                bool undo = request.Action == SetupAction.Rollback;
                var version = undo ? state.PreviousVersion : state.InstalledVersion;
                if (!Ask(this, "需要匹配的离线安装包", Stack(
                    Text(undo ? "要保留现在的组件选择，需要用更新前的安装包补齐文件。请选择套件 " + version + " 的原安装包。" :
                        "请选择与已安装套件 " + version + " 的版本和内容一致的安装包。"),
                    Hint(state.Portable ? "便携版不缓存安装包。移除这份便携版无需原安装包。" :
                        state.Addon ? "移除套件无需提供安装包。" :
                        "即使安装包缓存丢失，也可以卸载这份安装。").Spaced(8)),
                    "选择安装包…", "返回")) return;
                request.SourcePath = ChooseSource();
                if (request.SourcePath == null) return;
            }
        }

        string ChooseSource()
        {
            try { return SetupPicker.Package(this); }
            catch (Exception ex)
            {
                Ask(this, "无法打开文件选择窗口", Text(ex.Message));
                return null;
            }
        }

        async void Apply(SetupPlan plan, string heading)
        {
            if (Busy) return;
            if (plan.WebSwitchFrom != null)
            {
                var target = new InstallLocation(plan.Request.Root, state.Addon, state.ConfigPath,
                    portable: state.Portable, flatPortable: state.FlatPortable);
                var body = Stack(Label("当前播放器"), Text(plan.WebSwitchFrom, 13).Spaced(4, 12),
                    Label("切换到"), Text(target.Player, 13).Spaced(4, 14),
                    Text("在这台电脑上，从网页打开视频将使用新选的播放器。原播放器及其网页组件会保留。", 13),
                    Hint("切换后请按 " + Sites(plan.Request.Options) + " 的指南核对浏览器脚本。").Spaced(7),
                    Warnings(plan.Request.SwitchWeb ? plan.Warnings : new string[0]));
                if (!Ask(this, "切换网页播放使用的播放器？", body, "确认切换", "返回")) return;
            }
            canLeave = null;
            BeginWork(heading, plan.Request, true);
            bool running = true;
            var report = new Progress<SetupProgress>(item => {
                if (!running || item == null) return;
                busyStatus.Text = item.Message ?? "";
                meter.IsIndeterminate = item.Percent < 0;
                meter.Value = Math.Min(100, Math.Max(0, item.Percent));
                busyPercent.Text = meter.IsIndeterminate ? "" : meter.Value + "%";
            });
            SetupResult result;
            try
            {
                result = await Task.Run(() => services.Execute(plan, report));
            }
            catch (Exception ex)
            {
                running = false;
                EndWork();
                Ask(this, "操作未完成", Text(ex.Message));
                ReadState(false);
                return;
            }
            running = false;
            EndWork();
            var previous = state;
            if (plan.Request.Action == SetupAction.Install) drafts.Remove(DraftKey);
            state = result.State;
            if (plan.Request.Action == SetupAction.Uninstall) Removed(result, previous);
            else if (state == null) ReadState(false);
            else if (state.Pending) Recovery();
            else if (plan.Request.Action == SetupAction.Install) Installed(result);
            else if (!state.Installed && state.Portable)
                ShowPage("RecoveredPage", Stack(Heading("恢复已完成", result.Message),
                    Hint(state.Root).Spaced(12), Warnings(result.Warnings),
                    Hint("此目录中没有便携版。要重新安装，请使用完整安装包。").Spaced(12)),
                    state.CanSelect ? Command("SelectPortable", "选择便携版目录…", PickPortable, "Link") : null,
                    Command("CloseSetup", "完成", Close, "Primary"));
            else if (!state.Installed && state.Addon)
            {
                // Recovering a first install or a committed removal can leave
                // no instance. Its retired helper cannot start a new install.
                ShowPage("RecoveredPage", Stack(Heading("恢复已完成", result.Message),
                    AddonPaths().Spaced(12), Warnings(result.Warnings),
                    Hint("这份播放器没有已加装的套件。要重新加装，请使用完整安装包选择播放器。").Spaced(12)),
                    state.CanSelect ? Command("SelectPlayer", "重新选择播放器…", PickPlayer, "Link") : null,
                    Command("CloseSetup", "完成", Close, "Primary"));
            }
            else if (!state.Installed) Route();
            else Manage(result);
        }

        void Open(string failure, Action action, bool closeOnSuccess = false)
        {
            try { action(); }
            catch (Exception ex)
            {
                Ask(this, failure, Text(ex.Message));
                return;
            }
            if (closeOnSuccess) Close();
        }

        Button Launch()
        {
            return state.CanLaunch ? Command("Launch", "启动 mpv.net",
                () => Open("无法启动播放器", services.Launch, true), "Primary") : null;
        }

        Button Defaults(string style = "Action")
        {
            return Command("Defaults", "打开系统设置…", () => Open("无法打开默认应用设置", services.OpenDefaults), style);
        }

        void Guide() { Open("无法打开网页播放指南", services.OpenGuide); }

        Button FolderLink(string style = "Link")
        {
            return Command("OpenFolder", state.Portable ? "打开便携版目录" : state.Addon ? "打开播放器目录" : "打开安装目录",
                () => Open("无法打开目录", services.OpenFolder), style);
        }

        static FrameworkElement PathLine(string label, string path, string id)
        {
            var row = new DockPanel();
            var caption = Hint(label);
            caption.Width = 72;
            row.Children.Add(caption);
            row.Children.Add(Text(path, 13).Identified(id));
            return row;
        }

        FrameworkElement AddonPaths()
        {
            return Surface(Stack(PathLine("播放器", Location.Player, "AddonPlayer"),
                PathLine("配置目录", state.ConfigPath, "AddonConfig").Spaced(6)));
        }

        FrameworkElement Target()
        {
            var location = Text(state.Root, 13).Identified("CurrentPath");
            var details = Command("Details", "目录详情…", () => {
                var paths = Location;
                Ask(this, "目录详情", Stack(state.Addon ? null :
                    Stack(Label(state.Portable ? "便携版目录" : "安装位置"), Hint(paths.Root).Spaced(4, 14)),
                    Label("播放器"), Hint(paths.Player).Spaced(4, 14),
                    Label("配置目录"), Hint(paths.Config).Spaced(4, 12),
                    state.Addon || state.Portable ? MaintenancePath() : null, FolderLink()));
            }, "Link");
            return Surface(Stack(Pair(WithIcon(Glyph.Folder, location), details),
                state.Addon ? PathLine("配置目录", state.ConfigPath, "AddonConfig").Spaced(4) : null))
                .Spaced(12, 12);
        }

        FrameworkElement MaintenancePath()
        {
            if (string.IsNullOrWhiteSpace(state.MaintenancePath)) return null;
            var path = new TextBox {
                Text = state.MaintenancePath, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                IsReadOnly = true, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent
            }.Identified("MaintenancePath", "维护程序位置");
            path.SetResourceReference(TextBox.ForegroundProperty, "Soft");
            path.GotKeyboardFocus += delegate { path.SelectAll(); };
            return Stack(Label("维护程序", "可复制路径"), path.Spaced(4, 10));
        }

        static FrameworkElement Heading(string title, string description)
        {
            return Stack(Text(title, 24, strong: true).Identified("PageTitle"),
                Hint(description).Spaced(5));
        }

        FrameworkElement Subheading(string title, Action goBack)
        {
            var back = Command("Back", "返回", goBack, "Plain");
            back.Content = Icon(Glyph.Back, 18, "Ink");
            back.Identified("Back", "返回");
            var row = new DockPanel();
            row.Children.Add(back.Spaced(right: 6));
            row.Children.Add(Text(title, 21, strong: true).Identified("PageTitle"));
            return Stack(row, state.Addon ? AddonPaths().Spaced(10, 5) :
                (FrameworkElement)Hint(ModeName + "　·　" + state.Root).Spaced(6, 16, 37));
        }

        static FrameworkElement Warnings(string[] warnings)
        {
            return warnings == null || warnings.Length == 0 ? null :
                Text(string.Join("\n", warnings), 13, "Warn").Spaced(9, 4);
        }
    }
}
