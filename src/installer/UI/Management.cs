using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static MpvNetKit.Setup.Views;
using static MpvNetKit.Setup.WindowLayout;

namespace MpvNetKit.Setup
{
    internal sealed partial class SetupWindow
    {
        string IntegrationTitle
        {
            get { return state.Portable ? "本机快捷方式" : state.Addon ? "套件维护入口" : "打开方式与快捷方式"; }
        }

        string PlayerVersion
        {
            get
            {
                string version = state.PlayerVersion ?? "";
                return version.EndsWith(".0", StringComparison.Ordinal) && version.Count(c => c == '.') == 3
                    ? version.Substring(0, version.Length - 2) : version;
            }
        }

        void Manage(SetupResult result = null)
        {
            var options = state.Options;
            var heading = Text(state.Addon ? "管理增强套件" : "管理 mpv.net", 24, strong: true).Identified("PageTitle");
            var versions = Hint(ModeName + "　·　mpv.net " + PlayerVersion + "　·　套件 " + state.InstalledVersion);
            var body = Stack(WithTargets(heading, state.CanUpdate), versions.Spaced(5), Target());
            if (result != null)
            {
                bool warning = result.Warnings.Length != 0;
                string title = string.IsNullOrWhiteSpace(result.Message) ? "操作已完成" : result.Message;
                body.Children.Add(Notice(title, string.Join("\n", result.Warnings), warning,
                    Command("DismissNotice", "关闭提示", () => Manage(), "Link")).Identified("Result"));
            }
            else if (KeepsPackage(options) && !state.CacheAvailable)
            {
                body.Children.Add(Notice("缺少套件 " + state.InstalledVersion + " 的安装包缓存",
                    state.HasSource ? "可从当前安装包补回缓存，之后就能离线维护。" :
                    state.Addon ? "添加组件或修复文件需要安装包，仍可移除套件。" :
                    "添加组件或修复文件需要安装包，仍可正常卸载。", true,
                    Command("SupplyPackage", state.HasSource ? "补回缓存…" : "选择安装包…",
                        () => Inspect(!state.HasSource), "Link")));
            }
            else if (!string.IsNullOrWhiteSpace(state.Notice))
                body.Children.Add(Hint(state.Notice).Spaced(2, 8));

            int tools = (options.Ffmpeg ? 1 : 0) + (options.Python ? 1 : 0) + (options.Online ? 1 : 0);
            string components = state.CanSwitchWeb ? "已安装网页组件　·　网页播放未指向这里" :
                state.CanRebindWeb ? "已安装 " + tools + " 项工具　·　可重新关联网页" :
                options.Web && !options.Online ? "网页已关联，需自行准备 yt-dlp" :
                "已安装 " + tools + " 项工具　·　" + (options.Web ? "已设置网页关联" : "未设置网页关联");
            string types = FileTypes(options);
            string links = ShortcutNames(options);
            string integration = (types.Length == 0 ? "未添加打开方式" : types + "可右键打开") + "　·　" +
                (links.Length == 0 ? "未创建快捷方式" : links + "快捷方式");
            body.Children.Add(TaskButton("Components", Glyph.Package, "管理组件", components, () => Edit(false)));
            body.Children.Add(Rule());
            if (state.Addon)
                integration = options.Register ? "已在 Windows 设置中登记" : "使用维护程序或安装包，未在 Windows 中登记";
            if (state.Portable)
                integration = links.Length == 0 ? "未创建指向此目录的快捷方式" : "已创建" + links + "快捷方式";
            body.Children.Add(TaskButton("Integration", Glyph.Settings, IntegrationTitle, integration, () => Edit(true)));
            body.Children.Add(Rule());
            body.Children.Add(TaskButton("Repair", Glyph.Repair, "检查与修复",
                state.Portable ? "检查此目录中的文件，修复或添加组件时请准备原安装包" :
                state.Addon ? "检查套件文件，保留原播放器" : "检查播放器和套件文件，补回缺失内容",
                () => Inspect(false)));
            if (!string.IsNullOrEmpty(state.PreviousVersion))
            {
                body.Children.Add(Rule());
                string previous = state.PreviousVersion == state.InstalledVersion ?
                    "恢复上次更新前的套件内容" : "回到套件 " + state.PreviousVersion;
                body.Children.Add(TaskButton("Rollback", Glyph.Undo, "撤回上次更新", previous + "，保留个人设置", UndoUpdate));
            }
            if (options.Web && !state.CanRebindWeb && !state.CanSwitchWeb)
            {
                body.Children.Add(Rule());
                body.Children.Add(TaskButton("Guide", Glyph.Web, "网页播放指南",
                    "在浏览器中为 " + Sites(options) + " 添加按钮", Guide));
            }
            ShowPage("ManagePage", body, Command("Uninstall", state.Addon ? "移除套件…" :
                state.Portable ? "移除便携版…" : "卸载…", () => Removal(false)),
                Command("CloseSetup", "关闭", Close), Launch());
        }

        void Edit(bool integration)
        {
            var draft = state.Options.Copy();
            bool web = draft.Web;
            bool dirty = false;
            Action refresh = null;
            Func<bool> discard = () => !dirty || Ask(this, "放弃未应用的更改？",
                Text("本次选择还没有写入。"), "放弃更改", "继续编辑");
            Action back = () => { if (discard()) Manage(); };
            var body = Stack(Subheading(integration ? IntegrationTitle : "管理组件", back));
            var feedback = Hint("尚未更改").Identified("PendingChanges");
            var apply = Command("ReviewChanges", "核对更改…", () => {
                var request = Request(SetupAction.Modify);
                request.Options = draft.Copy();
                if (!web) request.Options.Bilibili = request.Options.YouTube = false;
                CheckPlan(request, ReviewChanges);
            }, "Primary");
            var rows = new List<Action>();
            if (integration && state.Addon)
            {
                body.Children.Add(RegistrationOptions(draft, () => refresh()).Spaced(16, 16));
                body.Children.Add(Rule().Spaced(bottom: 15));
                body.Children.Add(Hint("也可以重新运行安装包，选择这份播放器。").Spaced(bottom: 12));
                var path = MaintenancePath();
                if (path != null) body.Children.Add(path);
            }
            else if (integration)
            {
                body.Children.Add(Rule());
                if (!state.Portable)
                {
                    body.Children.Add(Label("右键“打开方式”").Spaced(16, 7));
                    body.Children.Add(Associations(draft, () => refresh()));
                    body.Children.Add(Hint("为选中的文件类型添加 mpvnet-kit。默认播放器仍由你在 Windows 中选择。").Spaced(5, 9));
                    if (state.Options.Video || state.Options.Audio || state.Options.Playlists)
                        body.Children.Add(Defaults("Link"));
                    body.Children.Add(Rule().Spaced(12));
                }
                body.Children.Add(Label(state.Portable ? "为此目录创建快捷方式" : "快捷方式").Spaced(16, 7));
                body.Children.Add(Shortcuts(draft, () => refresh()));
                body.Children.Add(Hint("取消勾选只会移除这份安装创建的快捷方式。").Spaced(5, 12));
                if (state.Portable)
                    body.Children.Add(Hint("移动前可先取消勾选并应用更改。移动后，请自行清理旧快捷方式，再创建新的快捷方式。"));
            }
            else
            {
                var warning = Text("", 13, "Warn").Spaced(5);
                var bili = Choice("OptBilibili", "B 站", draft.Bilibili, b => { draft.Bilibili = b; refresh(); });
                var youtube = Choice("OptYouTube", "YouTube", draft.YouTube, b => { draft.YouTube = b; refresh(); });
                var sites = Flow(bili, youtube);
                var guide = Command("Guide", "查看网页指南", Guide, "Link");
                sites.Children.Add(guide);
                var siteNote = Hint("").Spaced(3);
                var s = state.Options;
                var rebind = state.CanRebindWeb ? Command("RebindWeb", "在此电脑重新关联", () => {
                    var request = Request(SetupAction.Modify);
                    request.RebindWeb = true;
                    CheckPlan(request, ReviewChanges);
                }) : null;
                var switchWeb = state.CanSwitchWeb ? Command("SwitchWeb", "改用这份播放器…", () => {
                    var request = Request(SetupAction.Modify);
                    request.SwitchWeb = true;
                    CheckPlan(request, plan => {
                        if (plan.WebSwitchFrom == null) ReviewChanges(plan);
                        else Apply(plan, "正在切换网页播放");
                    });
                }) : null;
                sites.IsEnabled = !state.CanRebindWeb;
                rows.Add(Component(body, "Ffmpeg", "片段导出与字幕提取", "FFmpeg", s.Ffmpeg, () => draft.Ffmpeg,
                    () => { draft.Ffmpeg = !draft.Ffmpeg; refresh(); }));
                rows.Add(Component(body, "Python", "B 站弹幕", "Python", s.Python, () => draft.Python,
                    () => { draft.Python = !draft.Python; refresh(); }));
                rows.Add(Component(body, "Online", "网络视频解析", "yt-dlp、Deno", s.Online, () => draft.Online,
                    () => { draft.Online = !draft.Online; refresh(); }, warning));
                rows.Add(Component(body, "Web", "从网页打开 mpv.net", null, s.Web, () => web, () => {
                    web = !web;
                    if (web && !draft.Web) draft.Bilibili = draft.YouTube = true;
                    refresh();
                }, Stack(sites, siteNote, rebind?.Spaced(7), switchWeb?.Spaced(7)),
                    state.CanRebindWeb || state.CanSwitchWeb ? "尚未关联此目录" : null));
                rows.Add(() => {
                    warning.Text = s.Online ? "移除后需自行准备 yt-dlp 才能播放网页视频。" :
                        "从网页打开视频需要 yt-dlp。如已自行安装，可跳过。";
                    warning.Visible(web && !draft.Online);
                    sites.Visible(web);
                    bili.Reflect(draft.Bilibili);
                    youtube.Reflect(draft.YouTube);
                    bool unchanged = s.Web && web && Sites(s) == Sites(draft);
                    guide.Visible(unchanged && !state.CanRebindWeb && !state.CanSwitchWeb);
                    siteNote.Visible(web ? !unchanged || state.Portable || state.CanSwitchWeb : s.Web);
                    if (switchWeb != null)
                    {
                        switchWeb.Visible(web);
                        switchWeb.IsEnabled = !dirty;
                        siteNote.Text = !web ? "只移除这份播放器的网页组件。" :
                            dirty ? "请先应用或撤销其他更改，再切换播放器。" : "网页播放未指向这里。切换前会先核对当前关联。";
                    }
                    else if (rebind != null)
                    {
                        rebind.Visible(web);
                        rebind.IsEnabled = !dirty;
                        siteNote.Text = !web ? "移除本目录的网页组件，保留原来的本机关联。" :
                            dirty ? "请先应用或撤销其他更改，再重新关联。" : "原网页入口未自动迁移。重新关联后可调整站点。";
                    }
                    else if (!web) siteNote.Text = "浏览器里的扩展和脚本会保留。";
                    else if (!draft.Web) siteNote.Text = "请至少选择一个网站，也可以移除网页关联。";
                    else if (state.Portable) siteNote.Text = "移动后请重新关联。" +
                        (unchanged ? "" : "应用后请按指南在浏览器中导入脚本。");
                    else siteNote.Text = "应用后，请按所选站点的指南在浏览器中导入脚本。";
                    siteNote.SetResourceReference(TextBlock.ForegroundProperty, web && !draft.Web ? "Warn" : "Soft");
                });
            }
            refresh = () => {
                int add = 0, remove = 0;
                Action<bool, bool> count = (a, b) => {
                    if (a && !b) remove++;
                    if (!a && b) add++;
                };
                var s = state.Options;
                count(s.Ffmpeg, draft.Ffmpeg);
                count(s.Python, draft.Python);
                count(s.Online, draft.Online);
                count(s.Web, web);
                count(s.Video, draft.Video);
                count(s.Audio, draft.Audio);
                count(s.Playlists, draft.Playlists);
                count(s.Desktop, draft.Desktop);
                count(s.StartMenu, draft.StartMenu);
                count(s.Register, draft.Register);
                bool changedSites = web && s.Web && Sites(s) != Sites(draft);
                dirty = add + remove > 0 || changedSites;
                foreach (var row in rows) row();
                feedback.Text = dirty ? Names(add > 0 ? "添加 " + add + " 项" : null,
                    remove > 0 ? "移除 " + remove + " 项" : null, changedSites ? "调整站点" : null) : "尚未更改";
                feedback.SetResourceReference(TextBlock.ForegroundProperty, dirty ? "Accent" : "Soft");
                apply.Content = dirty ? "核对更改…" : "应用更改";
                apply.IsEnabled = dirty && (!web || draft.Web);
            };
            refresh();
            ShowPage(integration ? "IntegrationPage" : "ComponentsPage", body, feedback,
                Command("Cancel", "返回", back), apply);
            escape = back;
            canLeave = discard;
        }

        static Action Component(StackPanel body, string id, string name, string tool, bool installed,
            Func<bool> selected, Action toggle, FrameworkElement extra = null, string installedLabel = null)
        {
            if (id != "Ffmpeg") body.Children.Add(Rule());
            var status = Hint("").Identified(id + "Status");
            var button = Command("Toggle" + id, "", toggle);
            button.MinWidth = 74;
            AutomationProperties.SetHelpText(button, name);
            var label = Stack(Label(name, tool), status.Spaced(3), extra);
            body.Children.Add(Pair(label, button).Spaced(13, 13));
            return () => {
                bool on = selected();
                bool changed = on != installed;
                if (changed) status.Text = on ? "待添加" : "待移除";
                else if (id == "Web") status.Text = installedLabel ?? (installed ? "已关联此播放器" : "未关联此播放器");
                else status.Text = installed ? "由本次安装提供" : "未安装";
                status.SetResourceReference(TextBlock.ForegroundProperty, changed ? "Accent" : "Soft");
                button.Content = changed ? "撤销" : installed ? "移除" : "添加";
                AutomationProperties.SetName(button, button.Content + " " + name);
            };
        }

        void ReviewChanges(SetupPlan plan)
        {
            if (!plan.HasChanges) { Manage(); return; }
            var options = plan.Request.Options;
            var body = Stack(state.Addon ? AddonPaths() : Hint(state.Root), Label("本次将更改").Spaced(15),
                Bullets(plan.Changes), Hint(state.Addon ?
                    "原播放器和个人设置会保留。移除组件时会恢复它接管的原件。" :
                    "个人文件和你自行安装的程序会保留。").Spaced(8),
                Warnings(plan.Warnings));
            if (options.Web && !options.Online && state.Options.Online)
                body.Children.Add(Text("移除后仍可看到网页按钮，但需要自行准备 yt-dlp 才能播放网页视频。",
                    13, "Warn").Spaced(8));
            bool rebind = plan.Request.RebindWeb;
            if (rebind) body.Children.Add(Hint("在此电脑上从 " + Sites(options) + " 打开视频时，将使用上面目录中的播放器。").Spaced(8));
            if (Ask(this, rebind ? "重新关联这份便携版？" : "核对本次更改", body,
                rebind ? "重新关联" : "应用更改", "返回"))
            {
                Apply(plan, "正在应用更改");
            }
        }
    }
}
