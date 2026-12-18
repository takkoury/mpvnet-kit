using System;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class LegacyCases
    {
        sealed class Stop : Exception { }

        static void Reject(Action action)
        {
            try { action(); }
            catch (SetupException) { return; }
            throw new Exception("Accepted an invalid legacy transition");
        }

        static string Inventory(string root) => Token(Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                                                    .ToDictionary(p => p, FileHash));

        static void Interrupt(SetupRequest request)
        {
            string id = Guid.NewGuid().ToString("N");
            var store = InstallStore.ForAddon(request.Root);
            var op = Operation.Prepare(request, Guid.NewGuid().ToString("N"), store);
            var stage = new Stage(id, store);
            new Payload(op, stage).Prepare((n, s) => { });
            var tx = Transaction.Plan(op, stage, id);
            try { tx.Apply(stage, (n, s) => { }, p => { if (p == "files") throw new Stop(); }); }
            catch (Stop) { return; }
            throw new Exception("Missing publication checkpoint");
        }

        internal static void Run(string which)
        {
            foreach (string name in new[] { "p", "m" })
            {
                PackageBundle.Version = "1.1.0";
                string root = Path.Combine(Environment.CurrentDirectory, name);
                string config = AddonTarget.Portable(root);
                string player = Child(root, "mpvnet.exe");
                string marker = Child(config, ".mpvnet-kit-install.json");
                string script = Child(config, "scripts/modernz.lua");
                string version = name == "p" ? "0.7.0" : "0.7.1";
                File.WriteAllText(player, "player");
                File.WriteAllText(Child(root, "libmpv-2.dll"), "core");
                File.WriteAllText(Child(root, "KitWebPlayer.exe"), "borrowed adapter");
                File.WriteAllText(Child(config, "yt-dlp.exe"), "external tool");
                File.WriteAllText(Child(config, "mpvnet-user.json"), "preferences");
                File.WriteAllText(Child(config, "script-opts/mpvnet-local.conf"), "ffmpeg_path=D:/tools/ffmpeg.exe");
                File.WriteAllText(Child(config, "settings.xml"), "<settings/>");
                File.WriteAllText(Child(config, ".mpvnet-kit-update.json"), "{}");
                File.WriteAllText(Child(config, "watch_history.jsonl"), "{}");
                File.WriteAllText(Child(config, "scripts/custom.lua"), "personal script");
                string original = Inventory(root);
                var engine = new SetupEngine().SelectPlayer(player);
                var state = engine.Read();
                Check(!state.Installed && state.Addon && state.Notice.Contains(version), "not recognized");
                SetupRequest Request(SetupAction action) => new SetupRequest { Root = root, Action = action,
                    Options = new SetupOptions { Online = true } };
                var add = Request(SetupAction.Install);
                var remove = Request(SetupAction.Uninstall);
                var plan = engine.Preview(add);
                Check(plan.Warnings.Any(s => s.Contains("旧版")) && Inventory(root) == original, "unsafe preview");
                if (which == "conflict")
                {
                    byte[] content = File.ReadAllBytes(script);
                    string text = File.ReadAllText(marker);
                    File.Delete(script);
                    Reject(() => engine.Read());
                    File.WriteAllText(script, "local changes");
                    Reject(() => engine.Execute(plan, null));
                    File.WriteAllText(marker, text.Replace(Hash(content), FileHash(script)));
                    Reject(() => engine.Read()); // Re-hashing an edited file in the receipt must not grant ownership.
                    File.WriteAllBytes(script, content);
                    foreach (string altered in new[] {
                        text.Replace("modernz.lua", "../custom.lua"), text.Replace("portable_config", "other_config"),
                        text.Replace("backupDirectory", "addonInstance"), text.Replace("mpvnet-kit", "unknown-owner"),
                        text.Replace(version, "0.7.9"), text.Replace("scripts/modernz.lua", "mpv.conf")
                    })
                    {
                        File.WriteAllText(marker, altered);
                        Reject(() => engine.Preview(add));
                    }
                    File.WriteAllText(marker, text);
                    engine.Read();
                    File.Delete(marker);
                    Reject(() => engine.Preview(add));
                    File.WriteAllText(marker, text);
                    PackageBundle.Version = "1.1.2";
                    Reject(() => engine.Preview(add));
                    Check(Inventory(root) == original, "conflict modified existing files");
                    continue;
                }
                if (which == "recovery")
                {
                    Interrupt(add);
                    Check(engine.Read().Pending, "missing interrupted install");
                    engine.Execute(engine.Preview(Request(SetupAction.Recover)), null);
                    Check(Inventory(root) == original, "interrupted install lost legacy files");
                    engine.Read();
                    plan = engine.Preview(add);
                }
                engine.Execute(plan, null);
                Check(engine.Read().Installed && File.ReadAllText(script) == "1.1.0" &&
                      File.ReadAllText(Child(config, "mpvnet-user.json")) == "preferences" &&
                      File.ReadAllText(Child(config, "script-opts/mpvnet-local.conf")) == "ffmpeg_path=D:/tools/ffmpeg.exe" &&
                      File.ReadAllText(Child(config, "scripts/custom.lua")) == "personal script" &&
                      File.ReadAllText(Child(config, "yt-dlp.exe")) == "private copy", "wrong managed scope");
                if (which == "recovery")
                {
                    string installed = Inventory(root);
                    Interrupt(remove);
                    Check(engine.Read().Pending, "missing interrupted removal");
                    engine.Execute(engine.Preview(Request(SetupAction.Recover)), null);
                    Check(Inventory(root) == installed, "interrupted removal lost managed files");
                }
                else
                {
                    Check(which == "roundtrip", "unexpected test name");
                    PackageBundle.Version = "1.1.2";
                    Reject(() => engine.Preview(Request(SetupAction.Update)));
                    PackageBundle.Version = "1.1.1";
                    engine.Execute(engine.Preview(Request(SetupAction.Update)), null);
                    Check(File.ReadAllText(script) == "1.1.1", "legacy update failed");
                }
                var uninstall = engine.Preview(remove);
                Check(uninstall.Changes.Any(s => s.Contains("旧版") && s.Contains(version)), "missing restoration notice");
                engine.Execute(uninstall, null);
                Check(original == Inventory(root) && engine.Read().Notice.Contains(version), "legacy restore failed");
            }
        }
    }
}
