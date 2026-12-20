using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // This object never crosses the UI seam. Execute repeats every decision under the writer lock.
    internal sealed class Operation
    {
        internal readonly Dictionary<string, string> Current = new Dictionary<string, string>(Names);
        internal readonly HashSet<string> Missing = new HashSet<string>(Names);
        internal readonly List<string> Warnings = new List<string>();
        internal readonly List<string> ChangeDescriptions = new List<string>();
        internal bool HasChanges { get; private set; }
        internal Installation Old, Next;
        internal InstallStore Store;
        internal List<ValueChange> Values;
        internal string Source;
        internal bool SavePackage;
        internal bool RebindWeb;
        internal string FormerWebRoot;
        internal SetupAction Action;
        internal SetupPlan Plan;

        // The operation records work independently of how many lines the
        // preview uses to explain it. Supplementary descriptions do not mark work.
        internal void RecordChange(string description = null)
        {
            HasChanges = true;
            if (description != null) ChangeDescriptions.Add(description);
        }

        internal static bool CanUpgrade(Installation old)
        {
            if (old == null || !PackageBundle.HasPayload ||
                new Version(old.Version) > new Version(PackageBundle.Version)) return false;
            return old.Payload != PackageBundle.PayloadHash || old.Version != PackageBundle.Version ||
                   (new Version(old.MaintenanceVersion ?? old.Version) <= new Version(PackageBundle.Version) &&
                    old.Find(Maintenance).Hash != Hash(PackageBundle.GetMaintenanceBytes()));
        }

        internal static Operation Prepare(SetupRequest request, string freshId, InstallStore store = null)
        {
            store = store ?? InstallStore.Standard;
            var op = new Operation { Store = store, Action = request.Action, Old = Installation.Load(store) };
            op.Inspect(request, freshId);
            return op;
        }

        string TargetFormat()
        {
            // Repairs and component changes retain the old entry points.
            // Rollback also starts here, then selects its saved version.
            if (Old != null && Action != SetupAction.Update) return Old.Format;
            if (Store.Addon) return Installation.AddonFormat;
            if (!Store.Portable) return Installation.Standard;
            return Old == null || Old.FlatPortable ? Installation.PortableFormat : Installation.NestedPortableFormat;
        }

        private void Inspect(SetupRequest request, string freshId)
        {
            bool fresh = Action == SetupAction.Install;
            bool remove = Action == SetupAction.Uninstall;
            bool update = Action == SetupAction.Update;
            bool repair = Action == SetupAction.Repair;
            bool rollback = Action == SetupAction.Rollback;
            LegacyInstallation legacy = null;
            Check(fresh || remove || update || repair || rollback || Action == SetupAction.Modify, "不支持此操作。");
            Check(fresh == (Old == null), fresh ? "这里已有安装记录，请重新打开安装程序。" : "没有找到这份安装。");
            Check(!rollback || Old.Previous != null, "没有可以撤回的更新。");
            Check(!Store.Addon || !request.Purge, "移除加装套件时始终保留个人数据。");
            Check(!request.Purge || remove, "仅在卸载时可以选择清理个人数据。");
            Check(!fresh || PackageBundle.HasPayload, "请运行完整安装包。");
            Check(!update || CanUpgrade(Old), "无法使用这份安装包更新当前版本。");
            Check(!request.RebindWeb || (Store.Portable && Action == SetupAction.Modify),
                  "只有便携版可以单独重新关联网页。");
            Check(!request.SwitchWeb || (Action == SetupAction.Modify && !request.RebindWeb && Old != null &&
                  Old.Options.Web && PortableFolder.BoundWeb(Old) &&
                  Token(PortableFolder.Effective(Old)) == Token(request.Options)), "请单独确认切换网页关联。");
            string root = fresh ? InstallRoot(request.Root, Store.Portable) : Old.PhysicalRoot;
            if (fresh && Store.Portable)
            {
                Check(Same(root, Store.SelectedRoot), "所选便携目录已改变。");
                PortableFolder.CheckNew(Store, false);
            }
            else if (fresh && !Store.Addon)
            {
                PortableFolder.CheckOutside(root);
                InstallStore.CheckVacant(root);
                if (Personal.CheckNewRoot(root)) Warnings.Add("将继续使用上次保留的个人设置。");
            }
            else if (!fresh)
            {
                Check(Same(request.Root, root), "安装位置已改变，请重新检查。");
                AddonTarget.CheckLegacy(Old.Location().Config);
                Old.VerifyIdentity();
                Old.RequireIdle();
                InspectFiles(request);
            }
            var options = (fresh || Action == SetupAction.Modify) ? request.Options : PortableFolder.Effective(Old);
            Check(options != null, "缺少组件选择。");
            Check(Store.Addon || !options.Register, "只有加装套件时才需要单独选择登记。");
            if (!remove)
            {
                Next = new Installation {
                    Format = TargetFormat(),
                    Root = Store.Portable ? "." : root, Instance = fresh ? freshId : Old.Instance,
                    Version = fresh || update ? PackageBundle.Version : Old.Version,
                    Payload = fresh || update ? PackageBundle.PayloadHash : Old.Payload,
                    Size = fresh || update ? PackageBundle.PayloadBytes : Old.Size,
                    KitPlayerHash = fresh || update ? PackageBundle.PlayerHash : Old.KitPlayerHash,
                    KitCoreHash = fresh || update ? PackageBundle.CoreHash : Old.KitCoreHash,
                    MaintenanceVersion = fresh || update ? PackageBundle.Version : Old.MaintenanceVersion ?? Old.Version,
                    Previous = Old?.Previous,
                    Options = options.Copy(),
                    DesktopPath = !Store.Portable && options.Desktop ? Local(WindowsShell.ShortcutPath(true)) : null,
                    StartPath = !Store.Portable && options.StartMenu ? Local(WindowsShell.ShortcutPath(false)) : null
                };
                Next.Bind(Store);
                if (rollback) Old.Previous.SelectVersion(Next);
                if (Store.Portable) PortableFolder.Configure(this, request, freshId);
                if (Store.Addon)
                {
                    Store.Match(Next);
                    AddonTarget.RequireOptions(options);
                    Next.ConfigPath = Old?.ConfigPath ?? AddonTarget.Locate(root);
                    legacy = AddonTarget.CheckTarget(root, Next.ConfigPath, fresh);
                    Next.RequireIdle();
                    Next.HostHash = AddonTarget.InspectPlayer(root, out var version);
                    Next.HostVersion = version;
                    Check(!options.Web || Next.HostHash == (Next.KitPlayerHash ?? PackageBundle.PlayerHash),
                          "网页关联要求与随包版本一致的 mpvnet.exe。请取消网页关联后重试。");
                    if (fresh && Same(Next.ConfigPath, AddonTarget.Roaming))
                        Warnings.Add("这是当前用户的通用配置目录。其他使用它的 mpv.net 也会读到这份配置。");
                }
            }
            if (RebindWeb) FormerWebRoot = RegistryPlan.PreviousPortableLocation(Old);
            if (request.SwitchWeb) RecordChange("将网页播放切换到此播放器");
            Values = RegistryPlan.Prepare(Old, Next, Warnings, Action == SetupAction.Modify || rollback,
                                          FormerWebRoot, request.SwitchWeb);
            if (Old?.Previous != null && (remove || rollback || (update && Old.Payload != Next.Payload)))
                Old.Previous.InspectBackups(this);
            bool cacheAvailable = InspectCache();
            bool needsFiles = fresh || update || (repair && Missing.Any(n => n != Desktop && n != Menu));
            if (rollback)
            {
                needsFiles = Old.Previous.NeedsSource(this) || !string.IsNullOrWhiteSpace(request.SourcePath);
                if (needsFiles && string.IsNullOrWhiteSpace(request.SourcePath) && Next.Payload != PackageBundle.PayloadHash)
                    Warnings.Add("本地备份不足以恢复当前所选组件，请提供 " + Next.Version + " 的完整安装包。");
            }
            if (Action == SetupAction.Modify)
            {
                var a = Old.Options;
                needsFiles = (options.Ffmpeg && !a.Ffmpeg) || (options.Python && !a.Python) ||
                    (options.Online && !a.Online) || (options.Web && (options.Bilibili != a.Bilibili || options.YouTube != a.YouTube));
            }
            SavePackage = !remove && Next.KeepPackage && !cacheAvailable &&
                          (needsFiles || repair || !Old.KeepPackage);
            if (SavePackage || needsFiles)
            {
                Source = !string.IsNullOrWhiteSpace(request.SourcePath) ? Local(request.SourcePath, Store.Portable) :
                    (cacheAvailable ? Store.Package(Next.Payload) :
                     PackageBundle.HasPayload && Next.Payload == PackageBundle.PayloadHash ? PackageBundle.SelfPath : null);
                if (!string.IsNullOrWhiteSpace(request.SourcePath) && Source != null)
                    using (PackageBundle.Open(Source, Next)) { }
            }
            // Direct launches inherit the user's environment. mpv.net resolves its
            // own extensions before libmpv can process a command-line config-dir.
            if ((fresh || update) && !Store.Addon && CurrentUser.ConfigOverrides().Any(path =>
                !string.IsNullOrWhiteSpace(path) && !Same(path.Replace('/', '\\').TrimEnd('\\'), Next.Location().Config)))
                Warnings.Add("检测到 MPVNET_HOME。直接启动时，mpv.net 会优先使用该变量指定的有效目录。要用这份套件，请取消该变量或将它指向本次配置目录。\n" +
                    Next.Location().Config);
            RecordChanges(request.Purge);
            if (Store.Addon && (!(needsFiles || SavePackage) || Source != null))
                Original.Inspect(this, Payload.InspectNames(this), legacy);
            Plan = new SetupPlan {
                Request = new SetupRequest { Action = Action, Root = root, Options = options.Copy(),
                                             Purge = request.Purge, SourcePath = request.SourcePath, RebindWeb = RebindWeb,
                                             SwitchWeb = request.SwitchWeb },
                WebSwitchFrom = RegistryPlan.SwitchFrom(Values),
                MissingFiles = Missing.Count, NeedsSource = (needsFiles || SavePackage) && Source == null,
                HasChanges = this.HasChanges, Changes = ChangeDescriptions.ToArray(), Warnings = Warnings.ToArray(),
                Token = Token(new { Action, root, Old, Next, Current, Values, Source, SavePackage,
                                    RebindWeb, FormerWebRoot, request.Purge, Warnings, request.SwitchWeb,
                                    WebSource = RegistryPlan.SwitchProof(Values) })
            };
        }

        void InspectFiles(SetupRequest request)
        {
            foreach (Asset asset in Old.Files)
            {
                if ((asset.Name == Desktop || asset.Name == Menu) && !PortableFolder.BoundLinks(Old)) continue;
                // A change to one optional feature must not read or overwrite unrelated
                // player binaries, custom configurations or separately upgraded tools.
                if (Action == SetupAction.Modify && !request.RebindWeb && request.Options != null &&
                    Installation.Includes(request.Options, asset.Part) &&
                    (asset.Part != Part.Web || (Old.Options.Bilibili == request.Options.Bilibili &&
                     Old.Options.YouTube == request.Options.YouTube)))
                {
                    Current.Add(asset.Name, asset.Hash);
                    continue;
                }
                string path = Old.PathFor(asset.Name);
                string actual = FileHash(path);
                if (actual == null) Missing.Add(asset.Name);
                else if (actual != asset.Hash)
                {
                    if (asset.Part == Part.Desktop || asset.Part == Part.StartMenu)
                    {
                        if (!WindowsShell.MatchesShortcut(Old.Location(), path))
                        {
                            if (Action != SetupAction.Uninstall)
                                throw new SetupException("快捷方式已更改，请将它移出后再试。\n" + path);
                            Warnings.Add("后来自行更改的快捷方式将保留。\n" + path);
                            continue;
                        }
                    }
                    else throw new SetupException("这个文件已被改动，暂时无法继续。请先将它移出安装目录，再重试。\n" + path);
                }
                Current.Add(asset.Name, actual);
            }
            if (Action != SetupAction.Uninstall || !request.Purge) return;
            foreach (string configured in CurrentUser.ConfigOverrides())
            {
                if (!string.IsNullOrEmpty(configured))
                    Check(!Same(Path.GetFullPath(configured).TrimEnd('\\'), Old.Location().Config),
                        "其他播放器可能也在使用这份配置。请取消清理个人数据后重试。");
            }
            foreach (string name in Personal.Present(Old))
                Current.Add(name, FileHash(Old.PathFor(name)));
        }

        bool InspectCache()
        {
            bool available = false;
            if (Old != null && Old.KeepPackage)
            {
                string path = Store.Package(Old.Payload);
                if (Action == SetupAction.Modify && Next.KeepPackage && File.Exists(path))
                {
                    // The cache is not being removed or replaced. The bundle reader verifies
                    // its full digest if this modification needs any payload bytes.
                    Current.Add(Cache + Old.Payload, Old.Payload);
                    return true;
                }
                string hash = FileHash(path);
                if (hash == Old.Payload)
                {
                    Current.Add(Cache + Old.Payload, hash);
                    available = Next != null && Next.Payload == Old.Payload;
                }
                else if (hash != null)
                {
                    if (Next != null && Old.Payload == Next.Payload &&
                        (Action == SetupAction.Repair || Action == SetupAction.Update))
                        throw new SetupException("缓存内容已被改动。请将它移出后，选择匹配的安装包。\n" + path);
                    Warnings.Add("已被改动的缓存文件将保留。");
                }
            }
            if (Next != null && Next.KeepPackage && (Old == null || !Old.KeepPackage || Old.Payload != Next.Payload))
                Check(FileHash(Store.Package(Next.Payload)) == null, "保存安装包的位置已有文件，请保留并检查原有内容。");
            return available;
        }

        void RecordChanges(bool purge)
        {
            if (Action == SetupAction.Install)
            {
                RecordChange(Store.Portable ? "安装便携版，不保留安装包缓存" :
                    Store.Addon ? "加装套件，保留原播放器和个人设置" : "安装 mpv.net 和播放器套件");
                if (Store.Addon && Next.Options.Register) ChangeDescriptions.Add("登记 Windows 维护入口并保存离线安装包");
                return;
            }
            if (Action == SetupAction.Update)
            {
                bool player = !Store.Addon && (Old.Find(Player).Hash != PackageBundle.PlayerHash ||
                                               Old.Find(Core).Hash != PackageBundle.CoreHash);
                RecordChange(player ? "更新 mpv.net、套件和维护程序" : "更新套件和维护程序，沿用当前 mpv.net");
                if (Old.LegacyLauncher) ChangeDescriptions.Add("移除旧启动器，改为直接启动 mpvnet.exe");
                if (Values.Any(v => v.Before == null)) ChangeDescriptions.Add("补回缺失的 Windows 登记");
                return;
            }
            if (Action == SetupAction.Rollback)
            {
                RecordChange("撤回上次更新，恢复到 " + Next.Version + "，保留当前组件选择和维护程序");
                if (Next.KeepPackage && !SavePackage)
                    Warnings.Add("撤回后如需补装或修复，请提供 " + Next.Version + " 的完整安装包。");
                return;
            }
            if (Action == SetupAction.Repair)
            {
                if (Missing.Count > 0)
                {
                    RecordChange();
                    foreach (string name in Missing.OrderBy(n => n, Names).Take(3))
                    {
                        string label = name == Desktop ? "桌面快捷方式" : name == Menu ? "开始菜单快捷方式" :
                            Old.FlatPortable ? PortableFolder.FlatName(name) :
                            name.StartsWith(Config, StringComparison.Ordinal) ? name.Substring(Config.Length) : name;
                        ChangeDescriptions.Add("补回 " + label);
                    }
                    if (Missing.Count > 3) ChangeDescriptions.Add("另有 " + (Missing.Count - 3) + " 个缺失文件");
                }
                if (Values.Count > 0) RecordChange("恢复缺失的 Windows 登记");
                if (SavePackage) RecordChange("重新保存匹配的离线安装包");
                return;
            }
            SetupOptions a = PortableFolder.Effective(Old);
            if (Action == SetupAction.Uninstall)
            {
                RecordChange(Store.Addon ? "本次加装的套件和后续更新" : "播放器和套件文件");
                var tools = new List<string>();
                if (a.Ffmpeg) tools.Add("FFmpeg");
                if (a.Python) tools.Add("Python");
                if (a.Online) tools.Add("yt-dlp、Deno");
                if (tools.Count > 0) ChangeDescriptions.Add("随包安装的 " + string.Join("、", tools));
                if (a.Desktop || a.StartMenu) ChangeDescriptions.Add("本次创建的快捷方式");
                if (a.Video || a.Audio || a.Playlists) ChangeDescriptions.Add("本次添加的“打开方式”入口");
                if (a.Web && PortableFolder.BoundWeb(Old) && !RegistryPlan.WebInactive(Old))
                    ChangeDescriptions.Add("指向这份播放器的网页关联");
                if (Old.KeepPackage)
                    ChangeDescriptions.Add(Current.ContainsKey(Cache + Old.Payload) ? "Windows 应用登记和安装包缓存" : "Windows 应用登记");
                if (purge) ChangeDescriptions.Add("此处的个人设置、快捷键和播放记录");
                return;
            }
            SetupOptions b = Next.Options;
            RecordToggle(a.Register, b.Register, "Windows 维护入口和离线安装包缓存");
            RecordToggle(a.Ffmpeg, b.Ffmpeg, "片段导出与字幕提取（FFmpeg）");
            RecordToggle(a.Python, b.Python, "B 站弹幕（Python）");
            RecordToggle(a.Online, b.Online, "网络视频解析（yt-dlp、Deno）");
            RecordToggle(a.Bilibili, b.Bilibili, "B 站网页关联");
            RecordToggle(a.YouTube, b.YouTube, "YouTube 网页关联");
            RecordToggle(a.Video, b.Video, "视频的“打开方式”入口");
            RecordToggle(a.Audio, b.Audio, "音频的“打开方式”入口");
            RecordToggle(a.Playlists, b.Playlists, "播放列表的“打开方式”入口");
            RecordToggle(a.Desktop, b.Desktop, "桌面快捷方式");
            RecordToggle(a.StartMenu, b.StartMenu, "开始菜单快捷方式");
            if (Missing.Count > 0) Warnings.Add("已有文件缺失，完成后可在“检查与修复”中补回。");
        }

        void RecordToggle(bool a, bool b, string description)
        {
            if (a != b) RecordChange((b ? "添加" : "移除") + description);
        }
    }
}
