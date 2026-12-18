using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // This is compiled only with standard_host.cs. 'player'/'core' are pinned synthetic bytes.
    internal static class AddonCases
    {
        sealed class Stop : Exception { }
        static void Reject(Action action)
        {
            try { action(); }
            catch (SetupException) { return; }
            throw new Exception("Unexpectedly accepted a conflicting operation");
        }

        static string Host(string name)
        {
            string folder = Path.Combine(Environment.CurrentDirectory, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Child(folder, "mpvnet.exe"), "player");
            File.WriteAllText(Child(folder, "libmpv-2.dll"), "core");
            return folder;
        }

        static string Exe(string root) => Child(root, "mpvnet.exe");
        static SetupServices Select(string root) => new SetupEngine().SelectPlayer(Exe(root));

        static SetupRequest Request(string root, SetupAction action, bool register = false, bool tool = true)
        {
            return new SetupRequest { Root = root, Action = action, Options = new SetupOptions {
                Ffmpeg = tool, Online = tool, Register = register } };
        }

        static SetupResult Run(SetupServices engine, SetupRequest request)
        {
            return engine.Execute(engine.Preview(request), null);
        }

        static Dictionary<string,string> Inventory(string path)
        {
            return Directory.GetFiles(path, "*", SearchOption.AllDirectories).ToDictionary(file => file, FileHash);
        }

        static void SameFiles(string root, Dictionary<string,string> files)
        {
            Check(Token(Inventory(root)) == Token(files), "File set or contents changed: " + root);
        }

        internal static void Run(string which)
        {
            string root = Host("原 播放器");
            var engine = Select(root);
            string config = AddonTarget.Portable(root);
            string conf = Child(config, "mpv.conf");
            string tool = Child(config, "kit-tools/ffmpeg/ffmpeg.exe");
            string personal = Child(config, "mpvnet-user.json");
            string other = Host("second");
            var store = InstallStore.ForAddon(root);
            var add = Request(root, SetupAction.Install);
            var remove = Request(root, SetupAction.Uninstall);
            var update = Request(root, SetupAction.Update);
            var change = Request(root, SetupAction.Modify);
            if (which == "web")
            {
                Directory.CreateDirectory(config);
                Directory.CreateDirectory(AddonTarget.Portable(other));
                add.Options.Bilibili = true;
                string id = Guid.NewGuid().ToString("N");
                var op = Operation.Prepare(add, Guid.NewGuid().ToString("N"), store);
                var stage = new Stage(id, store);
                new Payload(op, stage).Prepare((n, s) => { });
                var tx = Transaction.Plan(op, stage, id);
                try { tx.Apply(stage, (n, s) => { }, p => { if (p == "files") throw new Stop(); }); }
                catch (Stop) { }
                var second = Select(other);
                var request = Request(other, SetupAction.Install);
                second.Preview(request);
                request.Options.YouTube = true;
                Reject(() => second.Preview(request));
                Check(engine.Read().Pending, "missing interrupted web operation");
                Run(engine, Request(root, SetupAction.Recover));
                Run(second, request);
                Check(File.Exists(Child(other, "KitWebPlayer.exe")), "missing adapter");
                Run(second, Request(other, SetupAction.Uninstall));
                Check(!CurrentUser.Values.Any(), "left a URL handler");
                return;
            }
            if (which == "reservation")
            {
                string roaming = AddonTarget.Roaming;
                Directory.CreateDirectory(roaming);
                string pending = Child(roaming, ".mpvnet-kit-operation.json");
                File.WriteAllText(pending, "legacy operation");
                Reject(() => engine.Read());
                Reject(() => engine.Preview(add));
                File.Delete(pending);
                Run(engine, add);
                var stale = Select(root);
                stale.Read();
                string marker = Child(roaming, ".mpvnet-kit-install.json");
                byte[] bytes = File.ReadAllBytes(marker);
                File.Delete(marker);
                Reject(() => Select(other).Read());
                File.WriteAllBytes(marker, bytes);
                string id = Guid.NewGuid().ToString("N");
                var op = Operation.Prepare(remove, Guid.NewGuid().ToString("N"), store);
                var stage = new Stage(id, store);
                new Payload(op, stage).Prepare((n, s) => { });
                var tx = Transaction.Plan(op, stage, id);
                try { tx.Apply(stage, (n, s) => { }, p => { if (p == "record") throw new Stop(); }); }
                catch (Stop) { }
                Check(!File.Exists(marker) && !File.Exists(store.Record), "interruption window");
                Reject(() => Select(other).Preview(Request(other, SetupAction.Install)));
                Run(engine, Request(root, SetupAction.Recover));
                Run(engine, remove);
                Directory.CreateDirectory(config);
                var replacement = Select(root);
                Run(replacement, add);
                Reject(() => stale.Preview(remove));
                Run(replacement, remove);
                Check(!Directory.Exists(store.Data), "residual reservation");
                return;
            }
            if (which == "shared")
            {
                string roaming = AddonTarget.Roaming;
                CurrentUser.Override = roaming;
                Reject(() => engine.Read());
                CurrentUser.Override = null;
                Check(engine.Read().ConfigPath == roaming, "wrong configuration");
                Directory.CreateDirectory(config);
                Reject(() => engine.Preview(add));
                Directory.Delete(config, false);
                Directory.CreateDirectory(roaming);
                string identity = Child(roaming, ".mpvnet-kit-install.json");
                File.WriteAllText(identity, "legacy");
                Reject(() => engine.Preview(add));
                Check(File.ReadAllText(identity) == "legacy", "replaced legacy record");
                File.Delete(identity);
                File.WriteAllText(Child(roaming, "mpv.conf"), "roaming");
                var before = Inventory(roaming);
                Run(engine, add);
                Reject(() => Select(other).Read());
                Reject(() => Select(other).Preview(Request(other, SetupAction.Install)));
                Directory.CreateDirectory(config);
                Reject(() => engine.Preview(change));
                Run(engine, remove);
                SameFiles(roaming, before);
                Check(Directory.Exists(config), "removed later portable directory");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(tool));
            File.WriteAllText(conf, "my settings");
            File.WriteAllText(tool, "existing tool");
            File.WriteAllText(Child(config, "yt-dlp.exe"), "private copy");
            File.WriteAllText(personal, "before");
            File.WriteAllText(Child(root, "custom.mkv"), "user data");
            var originals = Inventory(root);
            var state = engine.Read();
            Check(state.Addon && !state.Installed && !state.Options.Web && !state.Options.Register &&
                !state.Options.Video && !state.Options.Playlists && state.ConfigPath == config, "unexpected defaults");
            var plan = engine.Preview(add);
            Check(!Directory.Exists(store.Data) && !plan.NeedsSource &&
                  plan.Changes.Any(c => c.Contains("3 个已有文件")), "incomplete preview");
            SameFiles(root, originals);
            if (which == "conflict")
            {
                File.WriteAllText(conf, "changed after preview");
                Reject(() => engine.Execute(plan, null));
                File.WriteAllText(conf, "my settings");
            }
            var result = Run(engine, add);
            Check(result.State.Installed && !result.State.CacheAvailable && !CurrentUser.Values.Any() &&
                !Directory.Exists(Child(store.Data, "packages")) && File.ReadAllText(conf) == "1.0.0", "bad addon");
            string after = "after add";
            File.WriteAllText(personal, after);
            originals[personal] = FileHash(personal);
            string unknown = Child(config, "custom.lua");
            File.WriteAllText(unknown, "local script");
            originals.Add(unknown, FileHash(unknown));
            var record = Installation.Load(store);
            if (which == "roundtrip")
            {
                PackageBundle.Version = "1.0.1";
                Run(engine, update);
                change.Options.Ffmpeg = false;
                Run(engine, change);
                Check(File.ReadAllText(tool) == "existing tool", "did not return the original tool");
                change.Options.Ffmpeg = true;
                File.WriteAllText(tool, "later user tool");
                Reject(() => engine.Preview(change));
                File.WriteAllText(tool, "existing tool");
                Run(engine, change);
                PackageBundle.Version = "1.0.2";
                Run(engine, update);
                Check(File.ReadAllText(conf) == "1.0.2" && File.ReadAllText(tool) == "test tool", "update");
                File.Delete(conf);
                Run(engine, Request(root, SetupAction.Repair));
                Check(File.ReadAllText(conf) == "1.0.2", "repair");
                PackageBundle.LocalHelper = store.Helper;
                PackageBundle.HasPayload = false;
                var local = new SetupEngine();
                Check(local.Read().Addon && !local.Read().HasSource, "unregistered maintenance");
                change.Options.Ffmpeg = false;
                Run(local, change);
                change.Options.Ffmpeg = true;
                Check(local.Preview(change).NeedsSource, "source needed for addition");
                change.SourcePath = PackageBundle.Media;
                Run(local, change);
                Check(!local.Read().CacheAvailable, "cached unregistered install");
                remove.Purge = true;
                Reject(() => local.Preview(remove));
                remove.Purge = false;
                Run(local, remove);
            }
            else if (which == "conflict")
            {
                string saved = Original.PathFor(store, Config + "mpv.conf");
                File.WriteAllText(saved, "different");
                Reject(() => engine.Preview(remove));
                File.Delete(saved);
                Reject(() => engine.Preview(remove));
                File.WriteAllText(saved, "my settings");
                File.WriteAllText(conf, "user edit");
                Reject(() => engine.Preview(remove));
                Check(File.ReadAllText(conf) == "user edit", "overwrote edit");
                File.Delete(conf);
                Run(engine, remove);
            }
            else if (which == "coexist")
            {
                var standard = new SetupEngine();
                string separate = Path.Combine(Environment.CurrentDirectory, "standard");
                Run(standard, Request(separate, SetupAction.Install));
                Reject(() => Select(Child(separate, "player")).Read());
                var otherEngine = Select(other);
                var otherRecord = Inventory(other);
                Run(otherEngine, Request(other, SetupAction.Install, true));
                string cache = store.Package(record.Payload);
                change.Options.Register = true;
                Run(engine, change);
                Check(File.Exists(cache) && engine.Read().CacheAvailable &&
                      CurrentUser.Installations == 3, "registration isolation");
                change.Options.Register = false;
                Run(engine, change);
                Check(!File.Exists(cache) && CurrentUser.Installations == 2, "registration opt-out");
                change.Options.Register = true;
                Run(engine, change);
                File.Delete(cache);
                PackageBundle.LocalHelper = store.Helper;
                PackageBundle.HasPayload = false;
                var local = new SetupEngine();
                Reject(() => local.SelectPlayer(Exe(other)));
                Unattended.Execute(local, new[] { "uninstall", "--player", Exe(root) });
                PackageBundle.HasPayload = true;
                Check(CurrentUser.Installations == 2 && otherEngine.Read().CacheAvailable &&
                      standard.Read().CacheAvailable, "removed another installation");
                Run(otherEngine, Request(other, SetupAction.Uninstall));
                Run(standard, Request(separate, SetupAction.Uninstall));
                SameFiles(other, otherRecord);
            }
            else if (which.StartsWith("interrupt-"))
            {
                string point = which.Substring(10);
                change.Options.Register = true;
                Run(engine, change);
                string id = Guid.NewGuid().ToString("N");
                var op = Operation.Prepare(remove, Guid.NewGuid().ToString("N"), store);
                var stage = new Stage(id, store);
                new Payload(op, stage).Prepare((n, s) => { });
                var tx = Transaction.Plan(op, stage, id);
                try { tx.Apply(stage, (n, s) => { }, p => { if (p == point) throw new Stop(); }); }
                catch (Stop) { }
                Check(engine.Read().Pending && !new SetupEngine().Read().Pending, "wrong recovery scope");
                Run(engine, Request(root, SetupAction.Recover));
                if (point != "committed")
                {
                    Check(engine.Read().Installed && engine.Read().CacheAvailable &&
                          File.ReadAllText(conf) == "1.0.0", "rollback");
                    Run(engine, remove);
                }
            }
            else throw new Exception(which);
            SameFiles(root, originals);
            Check(!Directory.Exists(store.Data) && !CurrentUser.Values.Any(), "residual maintenance state");
        }
    }
}
