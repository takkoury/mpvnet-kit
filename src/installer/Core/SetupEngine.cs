using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal sealed class SetupEngine : SetupServices
    {
        readonly InstallStore store;
        string selectedConfig;
        string selectedInstance;
        string selectedPayload;
        string selectedLegacyHash;
        bool bound;

        internal SetupEngine() : this(InstallStore.ForExecutable()) { }
        SetupEngine(InstallStore target) { store = target; }

        public override SetupServices SelectPlayer(string playerPath)
        {
            var target = playerPath == null ? InstallStore.Standard : InstallStore.ForPlayer(playerPath);
            Check(PackageBundle.HasPayload || (store.Addon && Same(target.Data, store.Data)),
                  "本地维护程序仅能管理原来的安装。请选择完整安装包。");
            return new SetupEngine(target);
        }

        public override SetupServices SelectPortable(string root)
        {
            var target = InstallStore.ForPortable(root);
            Check(PackageBundle.HasPayload || (store.Portable && Same(target.Data, store.Data)),
                  "本地维护程序只能管理当前文件夹内的便携版。");
            return new SetupEngine(target);
        }

        public override SetupSnapshot Read()
        {
            return Translate(() =>
            {
                using (new StandardLock())
                {
                    return Snapshot();
                }
            });
        }

        SetupSnapshot Snapshot()
        {
            var interrupted = Transaction.Interrupted(store);
            var current = interrupted == null ? Installation.Load(store) : interrupted.Old ?? interrupted.Next;
            selectedInstance = current?.Instance;
            selectedPayload = current?.Payload;
            selectedLegacyHash = null;
            bound = true;
            var state = new SetupSnapshot {
                Addon = store.Addon, Portable = store.Portable, CanSelect = PackageBundle.HasPayload,
                FlatPortable = store.Portable && (current == null || current.FlatPortable),
                ConfigPath = current?.Location().Config, MaintenancePath = current?.Location().Maintenance,
                Installed = current != null, Pending = interrupted != null, Version = PackageBundle.Version,
                PlayerVersion = current?.HostVersion ?? PackageBundle.PlayerVersion,
                PackageBytes = current?.Size ?? PackageBundle.PayloadBytes,
                Root = current?.PhysicalRoot ?? store.SelectedRoot ?? DefaultRoot,
                Options = current?.Options.Copy() ?? SetupOptions.Recommended(),
                InstalledVersion = current?.Version, Notice = "",
                Estimate = o => store.Addon ? PackageBundle.AddonBytes(o) :
                    PackageBundle.EstimateBytes(o.Ffmpeg, o.Python, o.Online, o.Web) -
                    (store.Portable ? PackageBundle.PayloadBytes : 0L)
            };
            selectedConfig = state.ConfigPath;
            if (state.Pending)
            {
                Check(PackageBundle.HasPayload || Same(PackageBundle.SelfPath, state.MaintenancePath),
                    "此维护程序不属于待恢复的安装。请回到对应的安装目录。");
                state.Notice = interrupted.Done ? "上次操作已完成，还需清理旧文件。" : "上次操作中断，需要恢复到操作前的状态。";
                return state;
            }
            if (current == null)
            {
                Check(PackageBundle.HasPayload, "没有找到这份安装的记录。请重新运行完整安装包。");
                state.HasSource = true;
                if (store.Portable)
                {
                    PortableFolder.CheckNew(store, false);
                    var location = new InstallLocation(state.Root, portable: true, flatPortable: true);
                    state.Options = new SetupOptions { Ffmpeg = true, Python = true, Online = true };
                    state.ConfigPath = location.Config;
                    state.MaintenancePath = location.Maintenance;
                }
                if (store.Addon)
                {
                    state.Options = new SetupOptions { Ffmpeg = true, Python = true, Online = true };
                    state.ConfigPath = AddonTarget.Locate(state.Root);
                    selectedConfig = state.ConfigPath;
                    state.MaintenancePath = store.Helper;
                    var legacy = AddonTarget.CheckTarget(state.Root, state.ConfigPath, true);
                    selectedLegacyHash = legacy?.ReceiptHash;
                    state.Notice = legacy?.Notice ?? "";
                    string host = AddonTarget.InspectPlayer(state.Root, out var version);
                    state.PlayerVersion = version;
                    if (host != PackageBundle.PlayerHash)
                        state.Notice = (state.Notice + " 此版本可加装配置。网页关联与直接启动需要和安装包匹配的 mpvnet.exe。").TrimStart();
                }
                if (RegistryPlan.HasOtherWebHandler())
                {
                    state.Options.Bilibili = state.Options.YouTube = false;
                    state.Notice = (state.Notice + " 本机已有网页关联。默认保留原设置，勾选后将先核对能否切换。").TrimStart();
                }
                return state;
            }
            current.VerifyIdentity();
            if (!PackageBundle.HasPayload)
            {
                Check(Same(PackageBundle.SelfPath, current.Location().Maintenance) &&
                    current.Find(Maintenance).Hash == FileHash(PackageBundle.SelfPath),
                    "维护程序与这份安装不匹配。请使用原安装包打开。");
            }
            state.CanUpdate = Operation.CanUpgrade(current);
            state.PreviousVersion = current.Previous?.Version;
            state.SavesPreviousVersion = state.CanUpdate && current.Payload != PackageBundle.PayloadHash;
            state.CanSwitchWeb = current.Options.Web && PortableFolder.BoundWeb(current) &&
                RegistryPlan.WebInactive(current);
            if (store.Portable)
            {
                state.Options = PortableFolder.Effective(current);
                state.CanRebindWeb = current.Options.Web && !PortableFolder.BoundWeb(current);
                if (state.CanRebindWeb)
                    state.Notice = "网页关联未指向当前便携版，可在“管理组件”中重新关联。";
                else if (current.LinkBinding != null && !PortableFolder.BoundLinks(current))
                    state.Notice = "原快捷方式不再指向当前目录，如有需要请重新创建。";
            }
            state.CanLaunch = File.Exists(current.Location().Player) &&
                              (store.Addon ? CanLaunchAddon(current) : File.Exists(current.PathFor(Core))) &&
                              File.Exists(current.Location().Config + @"\mpv.conf");
            if (current.KeepPackage)
            {
                string cached = store.Package(current.Payload);
                state.CacheAvailable = File.Exists(cached) && new FileInfo(cached).Length == current.Size;
            }
            state.HasSource = state.CacheAvailable || (PackageBundle.HasPayload && current.Payload == PackageBundle.PayloadHash);
            if (current.KeepPackage && !state.CacheAvailable) state.Notice = "找不到完整的安装包缓存。移除不受影响。";
            return state;
        }

        static bool CanLaunchAddon(Installation current)
        {
            try
            {
                var knownPlayer = current.KitPlayerHash ?? PackageBundle.PlayerHash;
                return current.HostHash == knownPlayer &&
                    Same(AddonTarget.Locate(current.Root), current.ConfigPath) &&
                    FileHash(current.Location().Player) == knownPlayer &&
                    FileHash(Child(current.Root, "libmpv-2.dll")) == (current.KitCoreHash ?? PackageBundle.CoreHash);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SetupException)
            {
                return false; // A missing or replaced host must not block restoring the kit's own files.
            }
        }

        void CheckBinding(Installation current)
        {
            Check(!bound || (current?.Instance == selectedInstance && current?.Payload == selectedPayload &&
                  (current == null || Same(current.Location().Config, selectedConfig))),
                  "当前安装已发生变化，请重新打开安装程序。");
        }

        SetupPlan CheckRequest(SetupRequest request, out Operation op, string instance = null)
        {
            op = null;
            var interrupted = Transaction.Interrupted(store);
            if (request.Action == SetupAction.Recover)
            {
                Check(interrupted != null && Same(interrupted.Root, request.Root), "没有找到待恢复的操作。");
                CheckBinding(interrupted.Old ?? interrupted.Next);
                return new SetupPlan {
                    Request = new SetupRequest { Action = request.Action, Root = interrupted.Root },
                    Changes = new[] { interrupted.Done ? "保留已完成的更改，清理旧文件" :
                        interrupted.Values.Count == 0 ? "恢复操作前的文件和安装记录" :
                        store.Portable ? "恢复操作前的文件和网页关联" : "恢复操作前的文件和 Windows 登记" },
                    HasChanges = true, Token = (interrupted.Done ? "committed/" : "pending/") +
                        FileHash(interrupted.Done ? store.CommittedPath : store.PendingPath)
                };
            }
            Check(interrupted == null, "上次操作中断，请先完成恢复。");
            op = Operation.Prepare(request, instance ?? Guid.NewGuid().ToString("N"), store);
            CheckBinding(op.Old);
            if (bound && store.Addon && op.Old == null)
                Check(selectedLegacyHash == Original.Find(op.Next, Identity)?.Hash,
                      "旧版安装记录已改变，请重新选择播放器。");
            if (store.Addon && selectedConfig != null && op.Next != null)
                Check(Same(op.Next.ConfigPath, selectedConfig), "播放器配置目录已变化，请重新选择播放器。");
            // Replay the same id when verifying a fresh install or the first Windows binding of a ZIP copy.
            op.Plan.Instance = op.Next == null ? null : PortableFolder.WindowsId(op.Next);
            return op.Plan;
        }

        public override SetupPlan Preview(SetupRequest request)
        {
            return Translate(() =>
            {
                using (new StandardLock()) return CheckRequest(request, out _);
            });
        }

        public override SetupResult Execute(SetupPlan plan, IProgress<SetupProgress> progress)
        {
            return Translate(() =>
            {
                using (new StandardLock())
                {
                    Action<int, string> show = (number, text) =>
                        progress?.Report(new SetupProgress { Percent = number, Message = text });
                    show(3, "正在复核安装位置和文件…");
                    Operation op;
                    var verified = CheckRequest(plan.Request, out op, plan.Instance);
                    Check(verified.Token == plan.Token, "检查后安装内容发生了变化，请重新检查。");
                    Check(!verified.NeedsSource, plan.Request.Action == SetupAction.Rollback ?
                        "请提供更新前版本的完整安装包。" : "请选择与当前版本匹配的离线安装包。");
                    if (!verified.HasChanges)
                        return new SetupResult { State = Snapshot(), Message = "没有需要更改的内容。" };
                    Transaction tx;
                    string message;
                    if (op == null)
                    {
                        tx = Transaction.Interrupted(store);
                        tx.Recover(show);
                        message = tx.Done ? "已完成上次操作的清理。" : "已恢复到上次操作前的状态。";
                    }
                    else
                    {
                        Stage.CleanInterruptedPreparation(store);
                        string id = Guid.NewGuid().ToString("N");
                        using (var stage = new Stage(id, store))
                        {
                            new Payload(op, stage).Prepare(show);
                            show(48, "正在核对文件归属…");
                            tx = Transaction.Plan(op, stage, id);
                            try { tx.Apply(stage, show); }
                            catch (Exception failure)
                            {
                                // An absent journal means no publication occurred. A committed one
                                // must never trigger a rollback of an already successful operation.
                                if (tx.Done || !File.Exists(store.PendingPath)) throw;
                                try
                                {
                                    var saved = Transaction.Interrupted(store);
                                    Check(saved != null && !saved.Done && saved.Id == id, "操作记录已改变。");
                                    saved.Recover(show);
                                }
                                catch (Exception recovery)
                                {
                                    throw new SetupException("操作中断，原件和操作记录已保留。请重新打开安装程序完成恢复。\n" +
                                        Explain(recovery), failure);
                                }
                                throw new SetupException("操作没有完成，已恢复之前的状态。\n" + Explain(failure), failure);
                            }
                        }
                        message = op.Action == SetupAction.Rollback ? "已撤回上次更新，当前套件版本为 " + op.Next.Version + "。" :
                            op.Plan.WebSwitchFrom != null && op.Action == SetupAction.Modify ? "网页播放已切换到这份播放器。" :
                            ResultText(op.Action, plan.Request.Purge);
                    }
                    show(100, "已完成");
                    var state = File.Exists(store.Record) || (!store.Addon && !store.Portable && PackageBundle.HasPayload) ? Snapshot() :
                        new SetupSnapshot { Version = PackageBundle.Version, Root = tx.Root, Addon = store.Addon,
                            Portable = store.Portable, ConfigPath = (tx.Old ?? tx.Next).Location().Config,
                            FlatPortable = (tx.Old ?? tx.Next).FlatPortable,
                            CanSelect = PackageBundle.HasPayload,
                            Options = (tx.Old ?? tx.Next).Options.Copy() };
                    if (!state.Installed) { selectedInstance = selectedPayload = null; selectedConfig = state.ConfigPath; }
                    var warnings = tx.CleanupWarning == null ? verified.Warnings :
                        verified.Warnings.Concat(new[] { tx.CleanupWarning }).ToArray();
                    return new SetupResult { State = state, Message = message, Warnings = warnings };
                }
            });
        }

        string ResultText(SetupAction action, bool purge)
        {
            if (store.Portable && action == SetupAction.Install) return "便携版已安装。";
            if (store.Portable && action == SetupAction.Uninstall) return purge ?
                "已移除便携版和本次选定的个人数据。" : "已移除便携版，个人设置和播放记录已保留。";
            if (store.Addon && action == SetupAction.Install) return "已为现有 mpv.net 加装套件。";
            if (store.Addon && action == SetupAction.Uninstall) return "已移除套件并恢复加装前的配置，原播放器和个人数据已保留。";
            switch (action)
            {
                case SetupAction.Install: return "mpv.net 已安装。";
                case SetupAction.Repair: return "已完成修复。";
                case SetupAction.Update: return "已更新到 " + PackageBundle.Version + "。";
                case SetupAction.Uninstall:
                    return purge ? "已移除播放器、套件和本次选定的个人数据。" : "已卸载，个人设置和播放记录已保留。";
                default: return "已应用所选更改。";
            }
        }

        static string Explain(Exception ex)
        {
            if (ex is SetupException || ex is InvalidDataException) return ex.Message;
            if (ex is UnauthorizedAccessException) return "没有权限访问此位置。请选择当前用户可以写入的本地目录。\n" + ex.Message;
            if (ex is IOException) return "无法访问文件。请检查可用空间、路径长度和文件占用情况。\n" + ex.Message;
            return "请核对安装目录与完整安装包后重试。\n" + ex.Message;
        }

        static T Translate<T>(Func<T> action)
        {
            try { return action(); }
            catch (SetupException) { throw; }
            catch (Exception e) { throw new SetupException(Explain(e), e); }
        }

        private static string VerifiedPath(Installation current, string name)
        {
            string path = current.PathFor(name);
            var file = current.Find(name);
            Check(file != null && FileHash(path) == file.Hash, "所需文件缺失或已改变，请先检查与修复。\n" + path);
            return path;
        }

        Installation Active()
        {
            Check(Transaction.Interrupted(store) == null, "请先完成上次操作的恢复。");
            var state = Installation.Load(store) ?? throw new SetupException("无法找到安装记录，请重新打开安装程序。");
            CheckBinding(state);
            state.VerifyIdentity();
            return state;
        }

        public override void Launch()
        {
            using (new StandardLock())
            {
                var current = Active();
                if (current.Addon)
                {
                    AddonTarget.CheckTarget(current.Root, current.ConfigPath, false);
                    string exe = current.Location().Player;
                    using (var locked = File.OpenRead(exe))
                    {
                        Expect(exe, current.KitPlayerHash ?? PackageBundle.PlayerHash);
                        Expect(Child(current.Root, "libmpv-2.dll"), current.KitCoreHash ?? PackageBundle.CoreHash);
                        using (Process.Start(new ProcessStartInfo(exe) {
                            UseShellExecute = false, WorkingDirectory = current.Root })) { }
                    }
                    return;
                }
                // Start upstream directly. Keep both binaries locked between
                // verifying the installed version and handing it to Windows.
                string player = current.PathFor(Player);
                using (File.OpenRead(player))
                using (File.OpenRead(current.PathFor(Core)))
                {
                    VerifiedPath(current, Player);
                    VerifiedPath(current, Core);
                    using (Process.Start(new ProcessStartInfo(player) {
                        UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(player) })) { }
                }
            }
        }

        public override void OpenDefaults() { WindowsShell.OpenDefaults(); }

        public override void OpenFolder()
        {
            var current = Active();
            Check(Directory.Exists(current.PhysicalRoot), "找不到安装目录。");
            using (Process.Start(new ProcessStartInfo(current.PhysicalRoot) { UseShellExecute = true })) { }
        }

        public override void OpenGuide()
        {
            using (new StandardLock())
            {
                var current = Active();
                const string browser = Config + "kit-tools/browser/";
                var pointer = VerifiedPath(current, browser + "selected.txt");
                var revision = File.ReadAllText(pointer, Utf8);
                Check(Digest.IsMatch(revision), "请重新检查网页关联。");
                string path = VerifiedPath(current, browser + revision + "/guide.html");
                VerifiedPath(current, browser + revision + "/external-player.user.js");
                using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
            }
        }
    }
}
