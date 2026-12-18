using System;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class UndoCases
    {
        sealed class Stopped : Exception { }
        static string Root => Path.Combine(Environment.CurrentDirectory, "player root");
        static string Conf => Child(Root, Config + "mpv.conf");
        static string Media(string version) => Path.Combine(PackageBundle.SourceFolder, version + ".zip");

        static SetupRequest Request(SetupAction action, string root = null, SetupOptions options = null, string source = null)
        {
            return new SetupRequest { Action = action, Root = root ?? Root,
                Options = options ?? new SetupOptions(), SourcePath = source };
        }

        static SetupResult Apply(SetupServices engine, SetupRequest request)
        {
            return engine.Execute(engine.Preview(request), null);
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (SetupException) { return; }
            throw new Exception("Accepted an unsafe rollback");
        }

        static string Inventory(string root) => Token(Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path.Substring(root.Length), FileHash));

        static void Update(SetupServices engine, string version)
        {
            PackageBundle.Version = version;
            Apply(engine, Request(SetupAction.Update));
        }

        internal static void Run(string test)
        {
            switch (test)
            {
                case "standard": Standard(); break;
                case "launcher": Migrate(false); break;
                case "nested": Migrate(true); break;
                case "addon": Addon(); break;
                case "portable": Portable(); break;
                case "components": Components(); break;
                case "conflicts": Conflicts(); break;
                case "recovery": Recovery(); break;
                default: throw new Exception(test);
            }
        }

        // Recreate the original v1 layout with synthetic 0.8.0 bytes, the
        // historical registration template and real shell links in the fixture.
        static Installation SeedLegacy(InstallStore store)
        {
            PackageBundle.Version = "0.8.0";
            var options = new SetupOptions { Desktop = true, StartMenu = true,
                Video = !store.Portable, Audio = !store.Portable, Playlists = !store.Portable, Bilibili = true };
            var op = Operation.Prepare(Request(SetupAction.Install, options: options), Guid.NewGuid().ToString("N"), store);
            op.Next.Format = store.Portable ? "mpvnet-kit/portable/1" : "mpvnet-kit/standard/1";
            if (store.Portable) op.Next.LinkBinding = op.Next.WebBinding = PortableFolder.Stamp(Root);
            op.Values = RegistryPlan.Prepare(null, op.Next, op.Warnings, false);
            string id = Guid.NewGuid().ToString("N");
            using (var stage = new Stage(id, store))
            {
                new Payload(op, stage).Prepare((n, s) => { });
                Transaction.Plan(op, stage, id).Apply(stage, (n, s) => { });
            }
            return Installation.Load(store);
        }

        static void Migrate(bool portable)
        {
            var store = portable ? InstallStore.ForPortable(Root) : InstallStore.Standard;
            var original = SeedLegacy(store);
            SetupServices engine = portable ? new SetupEngine().SelectPortable(Root) : new SetupEngine();
            string launcher = Child(Root, Launcher), player = Child(Root, Player);
            string desktop = original.PathFor(Desktop), menu = original.PathFor(Menu);
            string profile = Child(Root, Config + "mpvnet-user.json");
            string registry = Token(CurrentUser.Values);
            Check(original.LegacyLauncher && !engine.Read().FlatPortable &&
                WindowsShell.MatchesShortcut(original.Location(), desktop), "invalid historical fixture");
            File.Delete(launcher);
            Apply(engine, Request(SetupAction.Repair));
            Expect(launcher, PackageBundle.LauncherHash);
            File.WriteAllText(profile, "user edit");
            PackageBundle.Version = "1.0.0";
            byte[] link = File.ReadAllBytes(desktop);
            File.WriteAllText(desktop, "external shortcut");
            Reject(() => engine.Preview(Request(SetupAction.Update)));
            File.WriteAllBytes(desktop, link);
            File.WriteAllText(launcher, "foreign launcher");
            Reject(() => engine.Preview(Request(SetupAction.Update)));
            File.WriteAllText(launcher, "launcher");
            string saved = Inventory(Environment.CurrentDirectory);
            Stop(SetupAction.Update, "record", store);
            Apply(engine, Request(SetupAction.Recover));
            Check(Inventory(Environment.CurrentDirectory) == saved && registry == Token(CurrentUser.Values),
                "interrupted migration changed the old links, registration or files");
            Apply(engine, Request(SetupAction.Update));
            var native = Installation.Load(store);
            Check(!native.LegacyLauncher && !native.FlatPortable && native.Location().Player == player &&
                engine.Read().CanLaunch && native.Find(Launcher) == null && !File.Exists(launcher) &&
                !File.Exists(Child(Root, "mpvnet.exe")) && native.Previous.Saved.Contains(PackageBundle.LauncherHash) &&
                WindowsShell.MatchesShortcut(native.Location(), desktop) && WindowsShell.MatchesShortcut(native.Location(), menu) &&
                !WindowsShell.MatchesShortcut(original.Location(), desktop), "launcher migration or layout");
            Check(!CurrentUser.Values.Values.Any(v => v.Key.Contains(Launcher) || v.Value.Contains(Launcher)) &&
                CurrentUser.Values.Values.Count(v => v.Value == "\"" + player + "\" \"%1\"") == (portable ? 0 : 3),
                "wrong native registrations");
            var rollback = Request(SetupAction.Rollback);
            File.WriteAllText(launcher, "user file");
            Reject(() => engine.Preview(rollback));
            Check(File.ReadAllText(launcher) == "user file", "claimed a retired name");
            File.Delete(launcher);
            Check(!engine.Preview(rollback).NeedsSource, "missing launcher backup");
            if (portable) rollback.SourcePath = Media("0.8.0");
            Apply(engine, rollback);
            var restored = Installation.Load(store);
            Check(restored.Format == original.Format && restored.Instance == original.Instance &&
                restored.MaintenanceVersion == native.Version && restored.Find(Maintenance).Hash == native.Find(Maintenance).Hash &&
                Token(CurrentUser.Values) == registry && File.ReadAllText(profile) == "user edit" &&
                WindowsShell.MatchesShortcut(original.Location(), desktop) && WindowsShell.MatchesShortcut(original.Location(), menu),
                "rollback lost the old shell entries or replaced the current helper");
            Expect(launcher, PackageBundle.LauncherHash);
            Apply(engine, Request(SetupAction.Update));
            File.WriteAllText(launcher, "user file");
            Apply(engine, Request(SetupAction.Uninstall));
            Check(!CurrentUser.Values.Any() && !File.Exists(desktop) && !File.Exists(menu) &&
                File.ReadAllText(profile) == "user edit" && File.ReadAllText(launcher) == "user file",
                "uninstall retained shell entries or removed new user files");
        }

        static void Standard()
        {
            var engine = new SetupEngine();
            var rollback = Request(SetupAction.Rollback);
            Apply(engine, Request(SetupAction.Install, options: new SetupOptions { Online = true }));
            Reject(() => engine.Preview(rollback));
            Update(engine, "1.0.1");
            var previous = Installation.Load();
            Update(engine, "1.0.2");
            var current = Installation.Load();
            string undo = Child(Data, "undo");
            var changed = previous.Files.Where(a => UndoUpdate.Versioned(a) && current.Find(a.Name)?.Hash != a.Hash);
            Check(changed.Count() > changed.Select(a => a.Hash).Distinct().Count() &&
                  changed.Select(a => a.Hash).Distinct().OrderBy(h => h)
                    .SequenceEqual(Directory.GetFiles(undo).Select(FileHash).OrderBy(h => h)), "wrong backup scope");
            Check(!File.Exists(CacheFile(previous.Payload)) && Directory.GetFiles(Child(Data, "packages")).Length == 1,
                  "kept a previous full package");
            string personal = Child(Root, Config + "mpvnet-user.json");
            File.WriteAllText(personal, "after update");
            string before = Inventory(Environment.CurrentDirectory);
            PackageBundle.HasPayload = false;
            var local = new SetupEngine();
            var plan = (SetupPlan)Unattended.Execute(local, new[] { "rollback", "--dir", Root, "--preview" });
            Check(!plan.NeedsSource && local.Read().PreviousVersion == previous.Version &&
                Inventory(Environment.CurrentDirectory) == before, "preview changed files or required media");
            Unattended.Execute(local, new[] { "rollback", "--dir", Root });
            var restored = Installation.Load();
            Check(restored.Instance == current.Instance && restored.Version == previous.Version &&
                restored.Previous == null && !Directory.Exists(undo) && !Directory.Exists(Child(Data, "packages")) &&
                restored.Find(Maintenance).Hash == current.Find(Maintenance).Hash &&
                File.ReadAllText(personal) == "after update" &&
                CurrentUser.Values.Values.Single(v => v.Name == "DisplayVersion").Value == previous.Version,
                "rollback did not keep helper, registration or personal data");
            foreach (var asset in previous.Files.Where(a => a.Name != Maintenance))
                Expect(previous.PathFor(asset.Name), asset.Hash);
            Reject(() => local.Preview(rollback));
            File.Delete(Conf);
            Check(local.Preview(Request(SetupAction.Repair)).NeedsSource, "missing old media");
            Reject(() => local.Preview(Request(SetupAction.Repair, source: PackageBundle.Media)));
            Apply(local, Request(SetupAction.Repair, source: Media(previous.Version)));
            Apply(local, Request(SetupAction.Modify, options: new SetupOptions { Python = true }));
            Check(File.ReadAllText(Conf) == previous.Version && FileHash(CacheFile(previous.Payload)) == previous.Payload &&
                File.Exists(Child(Root, Config + "kit-tools/python/python.exe")), "repair or modify after rollback");
            PackageBundle.HasPayload = true;
            PackageBundle.Version = previous.Version;
            Check(!engine.Read().CanUpdate, "old installer would downgrade the current helper");
            Apply(engine, Request(SetupAction.Uninstall));
        }

        static void Addon()
        {
            string config = AddonTarget.Portable(Root);
            Directory.CreateDirectory(config);
            string exe = Child(Root, "mpvnet.exe");
            string prior = Child(config, "extra-1.0.0.conf");
            string introduced = Child(config, "extra-1.0.1.conf");
            File.WriteAllText(exe, "player");
            File.WriteAllText(Child(Root, "libmpv-2.dll"), "core");
            File.WriteAllText(Child(config, "mpv.conf"), "personal config");
            File.WriteAllText(prior, "first");
            File.WriteAllText(introduced, "second");
            File.WriteAllText(Child(config, "custom.lua"), "local script");
            string original = Inventory(Root);
            var standard = new SetupEngine();
            string other = Path.Combine(Environment.CurrentDirectory, "other");
            Apply(standard, Request(SetupAction.Install, other));
            string unrelated = Inventory(Data);
            var engine = standard.SelectPlayer(exe);
            var store = InstallStore.ForAddon(Root);
            Apply(engine, Request(SetupAction.Install));
            Update(engine, "1.0.1");
            Apply(engine, Request(SetupAction.Modify, options: new SetupOptions { Register = true }));
            Check(File.ReadAllText(prior) == "first" && File.ReadAllText(introduced) == "1.0.1-extra",
                  "retired file did not return to its pre-addon state");
            var rollback = Request(SetupAction.Rollback);
            File.WriteAllText(prior, "later personal edit");
            Reject(() => engine.Preview(rollback));
            File.WriteAllText(prior, "first");
            string originals = Inventory(Child(store.Data, "originals"));
            Apply(engine, rollback);
            Check(Inventory(Child(store.Data, "originals")) == originals && File.ReadAllText(prior) == "1.0.0-extra" &&
                File.ReadAllText(introduced) == "second" && engine.Read().Options.Register &&
                !engine.Read().CacheAvailable && CurrentUser.Installations == 2, "lost initial originals or registration");
            Apply(engine, Request(SetupAction.Uninstall));
            Check(Inventory(Root) == original && !Directory.Exists(store.Data) && CurrentUser.Installations == 1 &&
                Inventory(Data) == unrelated, "rollback affected another instance or the original player");
        }

        static void Portable()
        {
            var engine = new SetupEngine().SelectPortable(Root);
            Apply(engine, Request(SetupAction.Install, options: new SetupOptions { Bilibili = true, Desktop = true }));
            Update(engine, "1.0.1");
            var current = Installation.Load(InstallStore.ForPortable(Root));
            string link = current.PathFor(Desktop);
            string shell = Token(CurrentUser.Values);
            string folder = Path.Combine(Environment.CurrentDirectory, "copy");
            foreach (string source in Directory.GetFiles(Root, "*", SearchOption.AllDirectories))
            {
                string destination = folder + source.Substring(Root.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(source, destination);
            }
            string original = Inventory(Root);
            PackageBundle.LocalHelper = Child(folder, Maintenance);
            PackageBundle.HasPayload = false;
            var local = new SetupEngine();
            Apply(local, Request(SetupAction.Rollback, folder));
            Check(local.Read().CanRebindWeb && !local.Read().Options.Desktop &&
                File.ReadAllText(Child(folder, "portable_config/mpv.conf")) == "1.0.0" &&
                !Directory.GetFiles(folder, "*.zip", SearchOption.AllDirectories).Any() &&
                Inventory(Root) == original && File.Exists(link) && Token(CurrentUser.Values) == shell,
                "portable rollback used another location");
            Apply(local, Request(SetupAction.Uninstall, folder));
            Check((!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()) &&
                Token(CurrentUser.Values) == shell, "portable cleanup");
            PackageBundle.LocalHelper = Child(Root, Maintenance);
            Apply(engine, Request(SetupAction.Rollback));
            Check(Token(CurrentUser.Values) == shell && File.Exists(link), "changed portable system entries");
            Apply(engine, Request(SetupAction.Uninstall));
            Check((!Directory.Exists(Root) || !Directory.EnumerateFileSystemEntries(Root).Any()) &&
                !File.Exists(link) && !CurrentUser.Values.Any(), "orphaned bindings");
        }

        static void Components()
        {
            var engine = new SetupEngine();
            Apply(engine, Request(SetupAction.Install, options: new SetupOptions { Ffmpeg = true, Bilibili = true }));
            Update(engine, "1.0.1");
            var selected = new SetupOptions { Online = true, YouTube = true };
            Apply(engine, Request(SetupAction.Modify, options: selected));
            string other = Path.Combine(Environment.CurrentDirectory, "web");
            var active = new SetupEngine().SelectPortable(other);
            Apply(active, Request(SetupAction.Install, other, new SetupOptions { Bilibili = true }));
            string otherFiles = Inventory(other);
            Check(engine.Read().CanSwitchWeb && !active.Read().CanSwitchWeb, "expected an inactive web adapter");
            var rollback = Request(SetupAction.Rollback);
            Check(engine.Preview(rollback).NeedsSource, "guessed the old version of an added component");
            rollback.SourcePath = PackageBundle.Media;
            Reject(() => engine.Preview(rollback));
            rollback.SourcePath = Media("1.0.0");
            Apply(engine, rollback);
            var state = Installation.Load();
            Check(engine.Read().CanSwitchWeb && !active.Read().CanSwitchWeb && Inventory(other) == otherFiles &&
                Token(state.Options) == Token(selected) && File.ReadAllText(Conf) == "1.0.0" &&
                File.Exists(Child(Root, Config + "yt-dlp.exe")) && !File.Exists(Child(Root, Config + "kit-tools/ffmpeg/ffmpeg.exe")) &&
                File.ReadAllText(state.PathFor(state.Files.Single(a => a.Part == Part.Web && a.Name.EndsWith("guide.html")).Name))
                    .Contains("data-sites=\"youtube\"") &&
                FileHash(CacheFile(state.Payload)) == state.Payload, "component selection was reset");
            Apply(engine, Request(SetupAction.Uninstall));
            Check(!active.Read().CanSwitchWeb, "removed another player's web association");
            Apply(active, Request(SetupAction.Uninstall, other));
        }

        static void Conflicts()
        {
            var engine = new SetupEngine();
            Apply(engine, Request(SetupAction.Install));
            Update(engine, "1.0.1");
            var rollback = Request(SetupAction.Rollback);
            var plan = engine.Preview(rollback);
            string collision = Child(Root, Config + "extra-1.0.0.conf");
            File.WriteAllText(collision, "external data");
            Reject(() => engine.Preview(rollback));
            Reject(() => engine.Execute(plan, null));
            Check(File.ReadAllText(collision) == "external data", "claimed a retired path");
            File.Delete(collision);
            File.WriteAllText(Conf, "modified");
            Reject(() => engine.Execute(plan, null));
            Check(File.ReadAllText(Conf) == "modified", "lost user edit");
            File.Delete(Conf);
            Check(!engine.Preview(rollback).NeedsSource, "backup can restore the missing changed file");
            var backup = UndoUpdate.PathFor(InstallStore.Standard, UndoUpdate.Prefix + Hash(Utf8.GetBytes("1.0.0")));
            File.WriteAllText(backup, "foreign bytes");
            Check(engine.Preview(rollback).NeedsSource, "accepted a modified backup");
            File.Delete(Child(Root, Core));
            Check(engine.Preview(rollback).NeedsSource, "missing unchanged file did not trigger fallback");
            rollback.SourcePath = Media("1.0.0");
            Apply(engine, rollback);
            Check(File.ReadAllText(Conf) == "1.0.0" && FileHash(Child(Root, Core)) == PackageBundle.CoreHash &&
                File.ReadAllText(backup) == "foreign bytes", "restored unknown bytes or removed external data");
            Apply(engine, Request(SetupAction.Uninstall));
            Check(File.ReadAllText(backup) == "foreign bytes", "deleted changed backup");
        }

        static void Stop(SetupAction action, string point, InstallStore store = null)
        {
            var op = Operation.Prepare(Request(action), Guid.NewGuid().ToString("N"), store);
            string id = Guid.NewGuid().ToString("N");
            var stage = new Stage(id, store);
            new Payload(op, stage).Prepare((n, s) => { });
            var journal = Transaction.Plan(op, stage, id);
            try { journal.Apply(stage, (n, s) => { }, at => { if (at == point) throw new Stopped(); }); }
            catch (Stopped) { return; }
            throw new Exception("checkpoint " + point);
        }

        static void Recovery()
        {
            var engine = new SetupEngine();
            Apply(engine, Request(SetupAction.Install));
            Update(engine, "1.0.1");
            var recover = Request(SetupAction.Recover);
            string saved = Inventory(Environment.CurrentDirectory);
            PackageBundle.Version = "1.0.2";
            Stop(SetupAction.Update, "record");
            Apply(engine, recover);
            Check(Inventory(Environment.CurrentDirectory) == saved, "failed update replaced the last rollback point");
            foreach (string point in new[] { "journal", "first-file", "files", "registered", "record" })
            {
                Stop(SetupAction.Rollback, point);
                Reject(() => engine.Preview(Request(SetupAction.Rollback)));
                if (point == "record")
                    try { Transaction.Interrupted().Recover((n, s) => { }, at =>
                        { if (at == "reverted-registration") throw new Stopped(); }); }
                    catch (Stopped) { }
                Apply(engine, recover);
                Check(Inventory(Environment.CurrentDirectory) == saved && engine.Read().PreviousVersion == "1.0.0" &&
                    CurrentUser.Values.Values.Single(v => v.Name == "DisplayVersion").Value == "1.0.1",
                    "rollback was not restartable at " + point);
            }
            Stop(SetupAction.Rollback, "committed");
            Apply(engine, recover);
            Check(!engine.Read().Pending && engine.Read().PreviousVersion == null &&
                File.ReadAllText(Conf) == "1.0.0" && !Directory.Exists(Child(Data, "undo")), "commit undone");
            Reject(() => engine.Preview(Request(SetupAction.Rollback)));
        }
    }
}
