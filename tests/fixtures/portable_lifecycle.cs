using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class PortableCases
    {
        sealed class Stop : Exception { }

        sealed class ProgressLog : IProgress<SetupProgress>
        {
            internal readonly List<string> Messages = new List<string>();
            public void Report(SetupProgress value) { Messages.Add(value.Message); }
        }
        static void Reject(Action action)
        {
            try { action(); }
            catch (SetupException) { return; }
            throw new Exception("Expected refusal");
        }

        static string At(string name) => Path.Combine(Environment.CurrentDirectory, name);
        static SetupServices Select(string root) => new SetupEngine().SelectPortable(root);

        static SetupRequest Request(string root, SetupAction action, SetupOptions options = null)
        {
            return new SetupRequest { Root = root, Action = action, Options = options ?? new SetupOptions() };
        }

        static SetupResult Perform(SetupServices engine, SetupRequest request)
        {
            var plan = engine.Preview(request);
            return engine.Execute(plan, null);
        }

        static string Snapshot(string root)
        {
            return Token(Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(f => f.Substring(root.Length), FileHash));
        }

        static void Copy(string root, string dest)
        {
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string target = dest + file.Substring(root.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, false);
            }
        }

        static void Interrupt(SetupRequest request, string point)
        {
            var store = InstallStore.ForPortable(request.Root);
            var op = Operation.Prepare(request, Guid.NewGuid().ToString("N"), store);
            string id = Guid.NewGuid().ToString("N");
            var stage = new Stage(id, store);
            new Payload(op, stage).Prepare((n,s) => { });
            var tx = Transaction.Plan(op, stage, id);
            try { tx.Apply(stage, (n,s) => { }, p => { if (p == point) throw new Stop(); }); }
            catch (Stop) { return; }
            throw new Exception("No interruption");
        }

        internal static void Run(string test)
        {
            string a = At("原 位置"), b = At("移动 B"), c = At("复制 C");
            Directory.CreateDirectory(a);
            var engine = Select(a);
            var start = engine.Read();
            Check(start.Portable && !start.Addon && !start.Installed && !start.Options.Web &&
                  !start.Options.Video && !start.Options.Register && start.Options.Online &&
                  start.FlatPortable && start.ConfigPath == Child(a, "portable_config"), "portable defaults");
            var options = new SetupOptions { Ffmpeg = true, Online = true };
            if (test == "links" || test == "swap") options.Bilibili = options.Desktop = options.StartMenu = true;
            var request = Request(a, SetupAction.Install, options);
            var plan = engine.Preview(request);
            Check(!Directory.EnumerateFileSystemEntries(a).Any(), "preview wrote files");
            if (test == "environment")
            {
                CurrentUser.Override = Child(a, "portable_config");
                Check(!engine.Preview(request).Warnings.Any(x => x.Contains("MPVNET_HOME")), "same configuration");
                CurrentUser.Override = b;
                plan = engine.Preview(request);
                Check(plan.Warnings.Any(x => x.Contains("MPVNET_HOME") && x.Contains(Child(a, "portable_config"))),
                    "missing configuration warning");
                CurrentUser.Override = null;
                Reject(() => engine.Execute(plan, null));
                Check(!Directory.EnumerateFileSystemEntries(a).Any(), "stale preview wrote files");
                return;
            }
            if (test == "conflict")
            {
                var localStore = InstallStore.ForPortable(a);
                using (new Stage(Guid.NewGuid().ToString("N"), localStore)) { }
                plan = engine.Preview(request);
            }
            var progress = new ProgressLog();
            engine.Execute(plan, progress);
            Check(progress.Messages.Contains(options.Web ? "正在更新网页关联…" : "正在更新安装记录…") &&
                !progress.Messages.Any(text => text.Contains("Windows 登记")), "unexpected Windows registration prompt");
            var store = InstallStore.ForPortable(a);
            var item = Installation.Load(store);
            Check(item.FlatPortable && item.Portable && item.Root == "." && Same(a, item.PhysicalRoot) &&
                Same(item.PathFor(Player), Child(a, "mpvnet.exe")) && !File.Exists(RecordPath) &&
                !File.Exists(Child(a, Launcher)) && !Directory.Exists(Child(a, "player")) &&
                FileHash(Child(a, "libmpv-2.dll")) == PackageBundle.CoreHash && engine.Read().CanLaunch &&
                !File.Exists(store.Package(item.Payload)) && !Directory.Exists(Child(store.Data, "packages")),
                "portable scope or cache");
            Check(!System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(store.Record), @"[A-Za-z]:\\"), "absolute installation record");
            var identity = FromJson<Dictionary<string,object>>(File.ReadAllText(Child(a, "portable_config/.mpvnet-kit-install.json")));
            Check((string)identity["target"] == "." && (string)identity["portableInstance"] == item.Instance,
                "absolute or stale marker");
            Check(!Directory.Exists(Home) || !Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories).Any(),
                "unexpected persistent machine record");
            if (test == "folders")
            {
                Check(!CurrentUser.Values.Any(), "unexpected Windows entry");
                string privateName = "portable_config/mpvnet-user.json";
                File.WriteAllText(Child(a, privateName), "later edit");
                Copy(a, c);
                string untouched = Snapshot(c);
                Directory.Move(a,b);
                Directory.CreateDirectory(a);
                File.WriteAllText(Child(a, "sentinel"), "reused");
                string marker = Snapshot(a);
                Reject(() => engine.Preview(Request(a, SetupAction.Uninstall)));
                var moved = Select(b);
                Check(moved.Read().Root == b && moved.Read().Installed && !moved.Read().CacheAvailable,
                      "did not follow location");
                PackageBundle.Version = "1.0.1";
                Perform(moved, Request(b, SetupAction.Update));
                Check(File.ReadAllText(Child(b, "portable_config/mpv.conf")) == "1.0.1", "wrong update");
                PackageBundle.LocalHelper = Child(b, Maintenance);
                PackageBundle.HasPayload = false;
                var local = new SetupEngine();
                Check(local.Read().Portable && !local.Read().HasSource, "wrong helper");
                Reject(() => local.SelectPortable(c));
                Reject(() => Unattended.Execute(local, new[] { "uninstall", "--dir", b }));
                Perform(local, Request(b, SetupAction.Modify));
                var add = Request(b, SetupAction.Modify, options);
                Check(local.Preview(add).NeedsSource, "silent addition without media");
                add.SourcePath = PackageBundle.Media;
                Perform(local, add);
                var file = Child(b, "portable_config/mpv.conf");
                File.Delete(file);
                var repair = Request(b, SetupAction.Repair);
                var missingPlayer = Child(b, "mpvnet.exe");
                File.Delete(missingPlayer);
                var repairPlan = local.Preview(repair);
                Check(repairPlan.NeedsSource, "silent repair without media");
                Check(repairPlan.Changes.Contains("补回 mpvnet.exe") &&
                      repairPlan.Changes.Contains("补回 portable_config/mpv.conf"), "wrong flat repair paths");
                repair.SourcePath = PackageBundle.Media;
                Perform(local, repair);
                Check(File.ReadAllText(file) == "1.0.1" && FileHash(missingPlayer) == PackageBundle.PlayerHash, "repair");
                Unattended.Execute(local, new[] { "uninstall", "--portable", b });
                Check(File.ReadAllText(Child(b, privateName)) == "later edit" &&
                    Directory.GetFiles(b, "*", SearchOption.AllDirectories).Length == 1, "personal data");
                Check(Snapshot(c) == untouched && Snapshot(a) == marker, "touched copy or previous address");
                PackageBundle.HasPayload = true;
                Perform(Select(c), Request(c, SetupAction.Uninstall));
                Check(Snapshot(a) == marker && !Directory.Exists(Home), "old address or machine write");
            }
            else if (test == "extract")
            {
                // Extract one ZIP twice. Before the first local opt-in, all bytes
                // (including both receipt IDs) are shared by the two copies.
                Copy(a, b);
                options.Bilibili = true;
                options.Desktop = true;
                Perform(Select(a), Request(a, SetupAction.Modify, options));
                var first = Installation.Load(store);
                string shortcut = PortableFolder.Shortcut(Desktop);
                Check(WindowsShell.MatchesShortcut(first.Location(), shortcut), "first shortcut");
                var copy = Select(b);
                var choose = options.Copy();
                choose.Desktop = false;
                var activate = Request(b, SetupAction.Modify, choose);
                var change = copy.Preview(activate);
                Check(Same(change.WebSwitchFrom, first.Location().Player), "must confirm first switch");
                copy.Execute(change, null);
                var second = Installation.Load(InstallStore.ForPortable(b));
                Check(first.Instance == second.Instance &&
                      first.Location().PortableInstance != second.Location().PortableInstance &&
                      Select(a).Read().CanSwitchWeb && !Select(b).Read().CanSwitchWeb, "shared ZIP identity");
                var back = Request(a, SetupAction.Modify, options);
                back.SwitchWeb = true;
                Perform(Select(a), back);
                Check(Select(b).Read().CanSwitchWeb && !Select(a).Read().CanSwitchWeb, "switch back");
                var before = Token(CurrentUser.Values.Values.ToArray());
                Perform(Select(b), Request(b, SetupAction.Uninstall));
                Check(before == Token(CurrentUser.Values.Values.ToArray()) &&
                    WindowsShell.MatchesShortcut(first.Location(), shortcut), "removal stole Windows integration");
                Perform(Select(a), Request(a, SetupAction.Uninstall));
                Check(!CurrentUser.Values.Any() && !File.Exists(shortcut), "orphan Windows integration");
            }
            else if (test == "swap")
            {
                // An independent installation on another disk uses the same drive letter.
                Copy(a, c);
                Perform(Select(a), Request(a, SetupAction.Uninstall));
                Perform(Select(a), Request(a, SetupAction.Install, options));
                string second = Snapshot(a);
                string values = Token(CurrentUser.Values.Values.ToArray());
                string desktop = FileHash(PortableFolder.Shortcut(Desktop));
                string menu = FileHash(PortableFolder.Shortcut(Menu));
                Directory.Move(a, b);
                Directory.Move(c, a);
                Reject(() => Select(a).Preview(Request(a, SetupAction.Repair)));
                Perform(Select(a), Request(a, SetupAction.Uninstall));
                Check(values == Token(CurrentUser.Values.Values.ToArray()) && CurrentUser.Values.Count == 5 &&
                      desktop == FileHash(PortableFolder.Shortcut(Desktop)) && menu == FileHash(PortableFolder.Shortcut(Menu)) &&
                      second == Snapshot(b), "old disk claimed the new disk's links or protocol");
            }
            else if (test == "links")
            {
                string shortcut = PortableFolder.Shortcut(Desktop);
                Check(WindowsShell.MatchesShortcut(item.Location(), shortcut) && CurrentUser.Values.Count == 5 &&
                    File.Exists(Child(a, "KitWebPlayer.exe")) &&
                    File.ReadAllText(Child(a, "web/config.json")).Contains(Json(Child(a, "KitWebPlayer.exe"))),
                    "optional links or global registration");
                Copy(a, c);
                var copy = Select(c);
                var view = copy.Read();
                Check(view.CanRebindWeb && !view.Options.Desktop && !view.Options.StartMenu, "claimed old shortcuts");
                var relink = Request(c, SetupAction.Modify, view.Options.Copy());
                relink.RebindWeb = true;
                Reject(() => copy.Preview(relink));
                string registration = Token(CurrentUser.Values.Values.ToArray());
                var keys = item.RegistryKeys;
                Check(keys.Contains(@"Software\Classes\ush"), "missing protocol key ownership");
                Perform(copy, Request(c, SetupAction.Uninstall));
                Check(registration == Token(CurrentUser.Values.Values.ToArray()) && File.Exists(shortcut),
                      "removing the copy affected active installation");
                Directory.Move(a, b);
                var moved = Select(b);
                var next = moved.Read();
                relink.Root = b;
                Check(next.CanRebindWeb && !next.Options.Desktop && next.Options.Bilibili, "lost site selection");
                string mapping = File.ReadAllText(Child(b, "web/config.json"));
                PackageBundle.Version = "1.0.1";
                Perform(moved, Request(b, SetupAction.Update));
                Check(moved.Read().CanRebindWeb && File.ReadAllText(Child(b, "web/config.json")) == mapping &&
                    registration == Token(CurrentUser.Values.Values.ToArray()), "update retargeted a web binding");
                Check(Installation.Load(InstallStore.ForPortable(b)).RegistryKeys.SequenceEqual(keys),
                      "update lost original key ownership before rebind");
                Copy(b,c);
                var unrelated = Request(b, SetupAction.Modify, next.Options.Copy());
                unrelated.Options.Ffmpeg = false;
                Perform(moved, unrelated);
                Check(registration == Token(CurrentUser.Values.Values.ToArray()), "implicit web rebinding");
                relink.Options = moved.Read().Options.Copy();
                PackageBundle.HasPayload = false;
                PackageBundle.LocalHelper = Child(b, Maintenance);
                Perform(moved, relink);
                Check(!moved.Read().CanRebindWeb &&
                      CurrentUser.Values.Values.Any(e => e.Name == Child(b, "mpvnet.exe")) &&
                      !CurrentUser.Values.Values.Any(e => e.Name == Child(a, "mpvnet.exe")), "manual web binding");
                Check(Installation.Load(InstallStore.ForPortable(b)).RegistryKeys.SequenceEqual(keys),
                      "rebind lost the original keys needed for removal");
                Directory.Move(c,a);
                registration = Token(CurrentUser.Values.Values.ToArray());
                PackageBundle.HasPayload = true;
                Perform(Select(a), Request(a, SetupAction.Uninstall));
                Check(registration == Token(CurrentUser.Values.Values.ToArray()), "restored copy claimed current web owner");
                Perform(moved, Request(b, SetupAction.Uninstall));
                Check(!CurrentUser.Values.Any() && WindowsShell.MatchesShortcut(item.Location(), shortcut),
                      "moved copy removed the wrong shortcut or retained a registration");
            }
            else if (test == "web" || test == "recovery")
            {
                string before = Snapshot(a);
                var edit = Request(a, SetupAction.Modify, new SetupOptions { Bilibili = test == "web" });
                Interrupt(edit, "registered");
                Check(!System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(store.PendingPath), @"[A-Za-z]:\\"), "absolute path persisted in journal");
                Directory.Move(a,b);
                if (test == "web")
                {
                    Reject(() => Select(b).Read());
                    Check(CurrentUser.Values.Count == 5, "foreign recovery modified Windows");
                    Directory.Move(b,a);
                    Perform(Select(a), Request(a, SetupAction.Recover));
                    Check(Snapshot(a) == before && !CurrentUser.Values.Any(), "web rollback");
                    Perform(engine, Request(a, SetupAction.Uninstall));
                }
                else
                {
                    var moved = Select(b);
                    Check(moved.Read().Pending, "missing portable interruption");
                    Perform(moved, Request(b, SetupAction.Recover));
                    Check(Snapshot(b) == before && !Directory.Exists(a), "recovery escaped root");
                    Perform(moved, Request(b, SetupAction.Uninstall));
                }
            }
            else if (test == "conflict")
            {
                Reject(() => Select(Child(a, "inner")).Read());
                Reject(() => new SetupEngine().Preview(Request(Child(a, "nested"), SetupAction.Install)));
                foreach (string alias in new[] { ".mpvnet-kit/pending.json", "MPVNET~1/installation.json",
                    "web/config.json", Launcher, Maintenance, "player/mpvnet.exe", "../other" })
                    Reject(() => item.PathFor("player/" + alias));
                item.Directories.Add("player");
                Reject(item.Validate);
                item.Directories.Remove("player");
                string proof = Child(a, "portable_config/.mpvnet-kit-install.json");
                byte[] saved = File.ReadAllBytes(proof);
                File.Delete(proof);
                Reject(() => new SetupEngine().SelectPlayer(Child(a, "mpvnet.exe")).Read());
                File.WriteAllBytes(proof, saved);
                string file = Child(a, "portable_config/mpv.conf");
                File.WriteAllText(file, "edited");
                Reject(() => engine.Preview(Request(a, SetupAction.Uninstall)));
                File.WriteAllText(file, "1.0.0");
                File.WriteAllText(Child(a, "portable_config/mpvnet-user.json"), "mine");
                string decoy = Child(a, Config + "mpvnet-user.json");
                Directory.CreateDirectory(Path.GetDirectoryName(decoy));
                File.WriteAllText(decoy, "different player");
                File.WriteAllText(Child(a, "unowned.txt"), "unowned");
                var purge = Request(a, SetupAction.Uninstall);
                purge.Purge = true;
                var standard = new SetupEngine();
                Perform(standard, Request(c, SetupAction.Install));
                Copy(a, Child(c, "other"));
                Reject(() => Select(Child(c, "other")).Read());
                Perform(standard, Request(c, SetupAction.Uninstall));
                Perform(engine, purge);
                Check(Directory.GetFiles(a, "*", SearchOption.AllDirectories).Length == 2 &&
                      File.ReadAllText(decoy) == "different player" &&
                      File.ReadAllText(Child(a, "unowned.txt")) == "unowned", "unknown file removed");
            }
            else throw new Exception("unknown test");
        }
    }
}
