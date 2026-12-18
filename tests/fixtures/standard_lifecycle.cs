using System;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class Lifecycle
    {
        sealed class Stopped : Exception { }
        static readonly SetupEngine Engine = new SetupEngine();
        static string Root => Path.Combine(Environment.CurrentDirectory, "player root");
        static string PathAt(string relative) { return Child(Root, relative); }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Check(File.Exists("fixture.marker") && Under(RecordPath, Environment.CurrentDirectory),
                    "missing test fixture");
                Run(args[0]);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText("error.txt", ex.ToString());
                return 1;
            }
        }

        static SetupRequest Request(SetupAction action)
        {
            return new SetupRequest { Action = action, Root = Root,
                Options = new SetupOptions { Video = true, Online = true, Ffmpeg = true } };
        }

        static void Perform(SetupRequest request)
        {
            var plan = Engine.Preview(request);
            try { Engine.Execute(plan, null); }
            catch (SetupException e)
            {
                throw new SetupException(request.Action + " [" + plan.Token + "] " + e.Message, e);
            }
        }

        static void Reject(Action run)
        {
            try { run(); }
            catch (SetupException) { return; }
            throw new Exception("Expected refusal.");
        }

        static string Version() { return CurrentUser.Values.Values.Single(v => v.Name == "DisplayVersion").Value; }

        static void Clean()
        {
            Check(!File.Exists(Pending) && !File.Exists(Committed) &&
                !Directory.Exists(Path.Combine(Data, "staging")), "unfinished work");
        }

        static void StopDuring(SetupAction action, string point)
        {
            var op = Operation.Prepare(Request(action), Guid.NewGuid().ToString("N"));
            var tx = Guid.NewGuid().ToString("N");
            // Simulate abrupt loss: no Dispose or engine-level exception handler.
            var stage = new Stage(tx);
            new Payload(op, stage).Prepare((i,s) => { });
            var journal = Transaction.Plan(op, stage, tx);
            try { journal.Apply(stage, (i,s) => { }, hit => { if (hit == point) throw new Stopped(); }); }
            catch (Stopped) { return; }
            throw new Exception("Unreached checkpoint: " + point);
        }

        static void StopRecovery(string point)
        {
            try { Transaction.Interrupted().Recover((i,s) => { }, hit => { if (hit == point) throw new Stopped(); }); }
            catch (Stopped) { return; }
            throw new Exception("Unreached recovery point: " + point);
        }

        static void Run(string scenario)
        {
            if (scenario.StartsWith("legacy-")) { LegacyCases.Run(scenario.Substring(7)); return; }
            if (scenario.StartsWith("undo-")) { UndoCases.Run(scenario.Substring(5)); return; }
            if (scenario.StartsWith("web-switch-")) { WebSwitchCases.Run(scenario.Substring(11)); return; }
            if (scenario.StartsWith("portable-"))
            {
                PortableCases.Run(scenario.Substring(9));
                return;
            }
            if (scenario.StartsWith("addon-"))
            {
                AddonCases.Run(scenario.Substring(6));
                return;
            }
            if (scenario == "paths")
            {
                Check(Token(new { a = 3, b = "x" }) == Token(new { b = "x", a = 3 }), "unstable field order");
                Check(Token(new[] { "a", "b" }) != Token(new[] { "b", "a" }), "operation order lost");
                foreach (string name in new[] { "../x", "CON.txt", "a/b./c", "a//b", "x:stream", "x\\y", "d/" })
                    Reject(() => Child(Root, name));
                Reject(() => InstallRoot(Path.Combine(Root, "%1")));
                Reject(() => InstallRoot(Path.Combine(Root, new string('a', 113))));
                Reject(() => InstallRoot(Data));
                Directory.CreateDirectory(Root);
                File.WriteAllText(PathAt("user.txt"), "not empty");
                Reject(() => Perform(Request(SetupAction.Install)));
                Check(!File.Exists(RecordPath), "claimed occupied directory");
                return;
            }

            Perform(Request(SetupAction.Install));
            Clean();
            string instance = Installation.Load().Instance;
            string package = CacheFile(PackageBundle.PayloadHash);
            string original = FileHash(RecordPath);
            string conf = PathAt(Config + "mpv.conf");
            Check(!File.Exists(PathAt(Launcher)) && Installation.Load().Find(Launcher) == null &&
                Engine.Read().CanLaunch && !Engine.Read().FlatPortable &&
                File.ReadAllText(conf) == "1.0.0" && FileHash(package) == PackageBundle.PayloadHash &&
                !File.Exists(PathAt(Config + "example.conf.example")), "wrong base installation");
            string privateFile = PathAt(Config + "mpvnet-user.json");
            File.WriteAllText(privateFile, "user edit");
            var cache = PathAt(Config + "cache/shader_0123456789abcdef");
            Directory.CreateDirectory(Path.GetDirectoryName(cache));
            File.WriteAllText(cache, "synthetic shader");
            if (scenario.StartsWith("interrupt-"))
            {
                string point = scenario.Substring(10);
                PackageBundle.Version = "1.0.1";
                StopDuring(SetupAction.Update, point);
                Check(Engine.Read().Pending, "missing interruption record");
                Reject(() => Perform(Request(SetupAction.Repair)));
                if (point == "record")
                {
                    StopRecovery("reverted-record");
                    StopRecovery("reverted-registration");
                }
                Perform(Request(SetupAction.Recover));
                bool committed = point == "committed";
                string version = committed ? "1.0.1" : "1.0.0";
                Check(Version() == version && File.ReadAllText(conf) == version &&
                    Installation.Load().Version == version && Installation.Load().Instance == instance &&
                    File.Exists(package) != committed && File.Exists(CacheFile(PackageBundle.PayloadHash)) == committed,
                    "wrong recovered version");
                if (!committed) Check(FileHash(RecordPath) == original, "changed preimage");
            }
            else if (scenario == "cache")
            {
                File.Delete(package);
                PackageBundle.HasPayload = false;
                var remove = Request(SetupAction.Modify);
                remove.Options.Ffmpeg = false;
                Perform(remove);
                Check(!File.Exists(PathAt(Config + "kit-tools/ffmpeg/ffmpeg.exe")), "component not removed");
                Check(Engine.Preview(Request(SetupAction.Modify)).NeedsSource, "silent add without media");
                StopDuring(SetupAction.Uninstall, "registered");
                Check(File.Exists(PathAt(Maintenance)) && Version() == "1.0.0", "lost recovery entry before commit");
                Perform(Request(SetupAction.Recover));
                Perform(Request(SetupAction.Uninstall));
                Check(!File.Exists(PathAt(Player)) && !File.Exists(RecordPath) &&
                    CurrentUser.Values.Count == 0 && File.Exists(privateFile), "cacheless removal");
                PackageBundle.HasPayload = true;
                Perform(Request(SetupAction.Install));
                Check(Installation.Load().Instance != instance, "reused installation identity");
            }
            else if (scenario == "repair")
            {
                File.Delete(PathAt(Core));
                var repair = Request(SetupAction.Repair);
                Check(Engine.Preview(repair).MissingFiles == 1, "diagnosis");
                Perform(repair);
                Check(FileHash(PathAt(Core)) == PackageBundle.CoreHash, "not repaired");
                File.Delete(package);
                PackageBundle.HasPayload = false;
                repair.SourcePath = Path.Combine(PackageBundle.SourceFolder, "1.0.1.zip");
                Reject(() => Perform(repair));
                repair.SourcePath = PackageBundle.Media;
                Perform(repair);
                Check(FileHash(package) == PackageBundle.PayloadHash, "not replenished");
            }
            else if (scenario == "ownership")
            {
                var purge = Request(SetupAction.Uninstall);
                purge.Purge = true;
                File.Delete(PathAt(Identity));
                Reject(() => Perform(purge));
                Reject(() => Perform(Request(SetupAction.Update)));
                Reject(() => Perform(Request(SetupAction.Repair)));
                Check(FileHash(RecordPath) == original && File.Exists(PathAt(Player)), "took ownership without proof");
            }
            else if (scenario == "stale")
            {
                var plan = Engine.Preview(Request(SetupAction.Uninstall));
                File.WriteAllText(conf, "changed after preview");
                Reject(() => Engine.Execute(plan, null));
                Reject(() => Perform(Request(SetupAction.Repair)));
                Check(File.ReadAllText(conf) == "changed after preview" && FileHash(RecordPath) == original,
                    "overwrote external edit");
            }
            else if (scenario == "parse")
            {
                Reject(() => Unattended.Execute(Engine, new[] { "modify", "--dir", Root, "--features", "none",
                    "--source", "--preview" }));
                Reject(() => Unattended.Execute(Engine, new[] { "uninstall", "--dir", Root + " elsewhere" }));
                Unattended.Execute(Engine, new[] { "uninstall", "--dir", Root, "--purge", "--preview" });
                Check(FileHash(RecordPath) == original, "preview or missing value caused writes");
            }
            else if (scenario == "reinstall")
            {
                Perform(Request(SetupAction.Uninstall));
                Check(File.Exists(privateFile) && File.Exists(cache), "profile missing");
                Perform(Request(SetupAction.Install));
                var cleanup = Request(SetupAction.Uninstall);
                cleanup.Purge = true;
                Perform(cleanup);
                Check(!Directory.Exists(Root) && !Directory.Exists(Data), "empty retained structure blocked reuse");
                Perform(Request(SetupAction.Install));
                Check(!File.Exists(privateFile) && File.Exists(conf), "could not start over");
                Clean();
                return;
            }
            else if (scenario == "unrelated")
            {
                var association = CurrentUser.Values.Values.Single(v => v.Key == @"Software\Classes\.mp4\OpenWithProgids");
                CurrentUser.Store(association, null);
                File.WriteAllText(conf, "edited outside the scope of this operation");
                var modify = Request(SetupAction.Modify);
                modify.Options.Ffmpeg = false;
                Perform(modify);
                Check(CurrentUser.Actual(association) == null && File.ReadAllText(conf).StartsWith("edited"),
                    "unrelated change restored missing registration or overwrote a file");
            }
            else if (scenario == "purge")
            {
                var purge = Request(SetupAction.Uninstall);
                purge.Purge = true;
                string unknown = PathAt(Config + "watch-history.jsonl");
                File.WriteAllText(unknown, "user's own file");
                File.WriteAllText(PathAt(Config + "watch_history.jsonl"), "real default history");
                Perform(purge);
                Check(!File.Exists(privateFile) && !File.Exists(PathAt(Config + "watch_history.jsonl")) &&
                    File.Exists(unknown) && !File.Exists(package) && !File.Exists(cache) &&
                    !File.Exists(Saved) && !Directory.Exists(Data), "overbroad purge or cache leak");
                Clean();
                return;
            }
            else throw new Exception("unknown scenario");
            Check(File.ReadAllText(privateFile) == "user edit", "lost personal files");
            Clean();
        }
    }
}
