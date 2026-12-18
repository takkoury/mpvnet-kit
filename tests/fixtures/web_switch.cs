using System;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Real engine + NTFS, with only the test host's in-memory Windows adapter.
    internal static class WebSwitchCases
    {
        sealed class Stop : Exception { }
        static string Standard => Path.Combine(Environment.CurrentDirectory, "标准");
        static string Addon => Path.Combine(Environment.CurrentDirectory, "已有播放器");
        static string Portable => Path.Combine(Environment.CurrentDirectory, "便携");
        static readonly ShellEntry Command = new ShellEntry(@"Software\Classes\ush\shell\open\command", "", "");
        static readonly ShellEntry Owner = new ShellEntry(@"Software\mpvnet-kit\PortableWeb", "Instance", "");
        static string RegistryState() => Token(CurrentUser.Values);
        static string PlayerAt(string root) => Child(root, root == Standard ? Player : "mpvnet.exe");
        static ShellEntry Map(string root) => new ShellEntry(@"Software\mpvnet-kit\WebPlayer", PlayerAt(root), "");
        static InstallStore StoreAt(string root) => root == Standard ? InstallStore.Standard :
            root == Addon ? InstallStore.ForAddon(root) : InstallStore.ForPortable(root);
        static SetupServices Select(string root) => root == Standard ? new SetupEngine() :
            root == Addon ? new SetupEngine().SelectPlayer(PlayerAt(root)) : new SetupEngine().SelectPortable(root);

        static void Reject(Action run)
        {
            try { run(); }
            catch (SetupException) { return; }
            throw new Exception("A conflicting web operation was accepted.");
        }

        static SetupRequest Request(string root, SetupAction action, bool take = false)
        {
            return new SetupRequest { Root = root, Action = action, SwitchWeb = take, Options = take ?
                Select(root).Read().Options.Copy() : new SetupOptions { Bilibili = root != Addon, YouTube = root == Addon } };
        }

        static void Apply(string root, SetupAction action, bool take = false)
        {
            var engine = Select(root);
            engine.Execute(engine.Preview(Request(root, action, take)), null);
        }

        static void Active(string root)
        {
            var item = Installation.Load(StoreAt(root));
            Check(CurrentUser.Actual(Command)?.Value == "\"" + item.PathFor("web/url-scheme-handler.exe") + "\" run \"%1\"" &&
                  CurrentUser.Actual(Owner)?.Value == (item.Portable ? item.Instance + "/" + item.WebBinding : null) &&
                  CurrentUser.Actual(Map(root))?.Value == item.Location().Config && !Select(root).Read().CanSwitchWeb,
                  "wrong active player: " + root);
            Check(item.RegistryKeys.Contains(@"Software\Classes\ush"), "lost ownership of empty protocol keys");
        }

        static void Interrupt(string target, string point)
        {
            var store = StoreAt(target);
            var op = Operation.Prepare(Request(target, SetupAction.Install), Guid.NewGuid().ToString("N"), store);
            var id = Guid.NewGuid().ToString("N");
            var stage = new Stage(id, store);
            new Payload(op, stage).Prepare((i,s) => { });
            var tx = Transaction.Plan(op, stage, id);
            try
            {
                tx.Apply(stage, (i,s) => { }, when => {
                    if (when == "files" && point == "partial")
                    {
                        // Stop between publishing the new mapping/drive marker and the command.
                        Check(tx.Values.Last().Address.Key == Command.Key, "command published too early");
                        foreach (var change in tx.Values.Take(tx.Values.Count - 1)) RegistryPlan.Write(change, false);
                        throw new Stop();
                    }
                    if (when == "files" && point == "command")
                    {
                        Check(tx.Values.Last().Before?.Name == PlayerAt(Portable) && tx.Values.Last().After == null &&
                              tx.Values[tx.Values.Count - 2].Address.Key == Command.Key, "old mapping retired before command");
                        foreach (var change in tx.Values.Take(tx.Values.Count - 1)) RegistryPlan.Write(change, false);
                        throw new Stop();
                    }
                    if (when == point) throw new Stop();
                });
            }
            catch (Stop) { return; }
            throw new Exception("Unreached switch checkpoint: " + point);
        }

        internal static void Run(string test)
        {
            if (test == "move" || test == "portable")
            {
                Apply(Portable, SetupAction.Install);
                if (test == "move") MovedSource();
                else PortableRollback();
                Apply(Portable, SetupAction.Uninstall);
                Check(!CurrentUser.Values.Any(), "left Windows values after portable cleanup");
                return;
            }
            if (test == "committed")
            {
                Apply(Portable, SetupAction.Install);
                Interrupt(Standard, "committed");
                Apply(Portable, SetupAction.Uninstall);
                Check(CurrentUser.Actual(Map(Portable)) == null, "inactive portable mapping survived removal");
                Apply(Standard, SetupAction.Recover);
                Active(Standard);
            }
            else
            {
                Apply(Standard, SetupAction.Install);
                Active(Standard);
                if (test == "roundtrip") Roundtrip();
                else if (test == "conflict") Conflicts();
                else if (test == "stale") Stale();
                else if (test == "rollback") Rollback();
                else throw new Exception("unknown web switch case");
            }
            Apply(Standard, SetupAction.Uninstall);
            Check(!CurrentUser.Values.Any(), "left Windows values after final removal");
        }

        static void Roundtrip()
        {
            Directory.CreateDirectory(AddonTarget.Portable(Addon));
            File.WriteAllText(PlayerAt(Addon), "player");
            File.WriteAllText(Child(Addon, "libmpv-2.dll"), "core");
            var engine = new SetupEngine();
            string exe = PlayerAt(Addon);
            Unattended.Execute(engine, new[] { "install", "--player", exe, "--features", "none" });
            string baseline = RegistryState();
            string record = FileHash(RecordPath);
            string[] edit = { "modify", "--player", exe, "--features", "youtube" };
            var plan = (SetupPlan)Unattended.Execute(engine, edit.Concat(new[] { "--preview" }).ToArray());
            Check(plan.WebSwitchFrom == PlayerAt(Standard), "preview omitted the old player");
            Reject(() => Unattended.Execute(engine, edit));
            Check(RegistryState() == baseline && !File.Exists(Child(Addon, "KitWebPlayer.exe")), "implicit takeover");
            Unattended.Execute(engine, edit.Concat(new[] { "--switch-web" }).ToArray());
            Active(Addon);
            Check(FileHash(RecordPath) == record && Select(Standard).Read().CanSwitchWeb &&
                  CurrentUser.Actual(Map(Standard)) != null, "changed the original installation");
            Unattended.Execute(engine, new[] { "install", "--portable", Portable, "--features", "bilibili", "--switch-web" });
            Active(Portable);
            Check(Select(Addon).Read().Options.YouTube && !Select(Addon).Read().Options.Bilibili, "site selection changed");
            PackageBundle.Version = "1.0.1";
            Apply(Standard, SetupAction.Update);
            Active(Portable);
            Apply(Standard, SetupAction.Rollback);
            Active(Portable);
            PackageBundle.Version = "1.0.0";
            Unattended.Execute(engine, new[] { "modify", "--dir", Standard, "--switch-web" });
            Active(Standard);
            Apply(Addon, SetupAction.Modify, true);
            Active(Addon);
            Apply(Addon, SetupAction.Uninstall);
            Apply(Standard, SetupAction.Repair);
            Apply(Portable, SetupAction.Repair);
            Check(CurrentUser.Actual(Map(Portable)) == null, "repair reclaimed the old portable mapping");
            Apply(Portable, SetupAction.Uninstall);
            Check(CurrentUser.Actual(Map(Portable)) == null, "inactive mapping not retired");
            Check(CurrentUser.Actual(Command) == null && Select(Standard).Read().CanSwitchWeb, "repair reclaimed inactive USH");
            Apply(Standard, SetupAction.Modify, true);
            Active(Standard);
        }

        static void Conflicts()
        {
            var engine = Select(Portable);
            var request = Request(Portable, SetupAction.Install);
            var original = CurrentUser.Actual(Command);
            foreach (var entry in new[] { Command, Map(Standard), new ShellEntry(@"Software\Classes\ush", "URL Protocol", ""), Owner })
            {
                var before = CurrentUser.Actual(entry);
                CurrentUser.Store(entry, new ShellEntry(entry.Key, entry.Name, "third-party"));
                string baseline = RegistryState();
                Reject(() => engine.Preview(request));
                Check(RegistryState() == baseline && !Directory.Exists(Portable), "foreign registration changed");
                CurrentUser.Store(entry, before);
            }
            CurrentUser.ExtraHandler = true;
            Reject(() => engine.Preview(request));
            CurrentUser.ExtraHandler = false;
            string path = Child(Standard, "web/config.json");
            byte[] previous = File.ReadAllBytes(path);
            File.WriteAllText(path, "custom handler");
            Reject(() => engine.Preview(request));
            File.WriteAllBytes(path, previous);
            Check(CurrentUser.Actual(Command) == original, "changed a foreign handler");
            Active(Standard);
            ReplacedCore(Standard, () => engine.Preview(request));
            Apply(Portable, SetupAction.Install);
            ReplacedCore(Standard, () => Apply(Standard, SetupAction.Modify, true));
            ReplacedCore(Portable, () => Apply(Standard, SetupAction.Modify, true));
            Apply(Standard, SetupAction.Modify, true);
            ReplacedCore(Portable, () => Apply(Portable, SetupAction.Modify, true));
            Apply(Portable, SetupAction.Uninstall);
        }

        static void ReplacedCore(string root, Action attempt)
        {
            var path = Child(root, root == Standard ? Core : "libmpv-2.dll");
            var bytes = File.ReadAllBytes(path);
            string before = RegistryState();
            File.WriteAllText(path, "replacement");
            Reject(attempt);
            Check(before == RegistryState() && File.ReadAllText(path) == "replacement", "claimed a replaced player core");
            File.WriteAllBytes(path, bytes);
        }

        static void MovedSource()
        {
            Apply(Standard, SetupAction.Install);
            Check(CurrentUser.Actual(Map(Portable)) == null, "mapping left at the inactive portable path");
            PackageBundle.Version = "1.0.1";
            Apply(Portable, SetupAction.Update);
            Apply(Portable, SetupAction.Repair);
            Check(CurrentUser.Actual(Map(Portable)) == null && Select(Portable).Read().Options.Bilibili,
                  "maintenance reclaimed the inactive portable mapping or lost the selected site");
            Apply(Portable, SetupAction.Rollback);
            PackageBundle.Version = "1.0.0";
            Apply(Portable, SetupAction.Modify, true);
            Active(Portable);
            Apply(Standard, SetupAction.Modify, true);
            Active(Standard);
            string moved = Child(Environment.CurrentDirectory, "搬动后");
            Directory.Move(Portable, moved);
            var engine = new SetupEngine();
            string[] rebind = { "modify", "--portable", moved, "--rebind-web" };
            Reject(() => Unattended.Execute(engine, rebind));
            Unattended.Execute(engine, rebind.Concat(new[] { "--switch-web" }).ToArray());
            Active(moved);
            Apply(Standard, SetupAction.Uninstall);
            Apply(moved, SetupAction.Uninstall);
            Check(!CurrentUser.Values.Any(), "orphaned web registration after switching and moving");
            Apply(Portable, SetupAction.Install);
            Active(Portable);
        }

        static void PortableRollback()
        {
            string baseline = RegistryState();
            var mapping = Map(Portable);
            foreach (string point in new[] { "command", "registered", "record" })
            {
                Interrupt(Standard, point);
                var actual = CurrentUser.Actual(mapping);
                Check((actual == null) == (point != "command"), "unexpected portable mapping state");
                CurrentUser.Store(mapping, new ShellEntry(mapping.Key, mapping.Name, "external"));
                Reject(() => Apply(Standard, SetupAction.Recover));
                Check(CurrentUser.Actual(mapping).Value == "external", "recovery modified a replaced mapping");
                CurrentUser.Store(mapping, actual);
                var tx = Transaction.Interrupted();
                // A second interruption after restoring only the old mapping is safe.
                RegistryPlan.Write(tx.Values.Last(), true);
                Apply(Standard, SetupAction.Recover);
                Check(RegistryState() == baseline, "the previous portable association was not restored");
                Active(Portable);
            }
        }

        static void Stale()
        {
            var engine = Select(Portable);
            var plan = engine.Preview(Request(Portable, SetupAction.Install));
            // The exact same command can now belong to a new installation.
            Apply(Standard, SetupAction.Uninstall);
            Apply(Standard, SetupAction.Install);
            Reject(() => engine.Execute(plan, null));
            Check(!Directory.Exists(Portable), "stale preview wrote the destination");
            Active(Standard);
        }

        static void Rollback()
        {
            string baseline = RegistryState();
            string record = FileHash(RecordPath);
            foreach (string point in new[] { "files", "partial", "registered", "record" })
            {
                Interrupt(Portable, point);
                var store = StoreAt(Portable);
                Check(!File.ReadAllText(store.PendingPath).Contains("标准") &&
                      Read<Transaction>(store.PendingPath).Values.Count == 0, "system command on removable media");
                Reject(() => Apply(Standard, SetupAction.Uninstall));
                var actual = CurrentUser.Actual(Command);
                CurrentUser.Store(Command, new ShellEntry(Command.Key, "", "outside"));
                Reject(() => Apply(Portable, SetupAction.Recover));
                Check(CurrentUser.Actual(Command).Value == "outside", "recovery overwrote third party");
                CurrentUser.Store(Command, actual);
                var tx = Transaction.Interrupted(store);
                try { tx.Recover((i,s) => { }, when => { if (when == "reverted-registration") throw new Stop(); }); }
                catch (Stop) { }
                Apply(Portable, SetupAction.Recover);
                Check(RegistryState() == baseline && FileHash(RecordPath) == record, "switch rollback did not restore source");
                Active(Standard);
            }
        }
    }
}
