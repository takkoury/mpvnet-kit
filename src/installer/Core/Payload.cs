using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal sealed class Payload
    {
        readonly Stage stage;
        readonly Operation op;
        readonly Installation target;
        readonly bool complete, newWeb;
        PackageBundle sourcePackage;
        readonly Dictionary<string, Asset> desired = new Dictionary<string, Asset>(Names);

        internal Payload(Operation op, Stage stage)
        {
            this.stage = stage;
            this.op = op;
            target = op.Next;
            complete = op.Action == SetupAction.Install || op.Action == SetupAction.Update ||
                       op.Action == SetupAction.Rollback;
            if (op.Action == SetupAction.Rollback)
            {
                foreach (var asset in op.Old.Files)
                    if (!UndoUpdate.Versioned(asset) && Installation.Includes(target.Options, asset.Part) &&
                        !((asset.Name == Desktop || asset.Name == Menu) && target.LegacyLauncher != op.Old.LegacyLauncher) &&
                        !op.Missing.Contains(asset.Name))
                        desired.Add(asset.Name, asset);
            }
            if (op.Old != null && target != null && !complete)
            {
                newWeb = op.Old.Options.Bilibili != target.Options.Bilibili ||
                         op.Old.Options.YouTube != target.Options.YouTube;
                foreach (Asset asset in op.Old.Files)
                    if (Installation.Includes(target.Options, asset.Part) &&
                        !((asset.Name == Desktop || asset.Name == Menu) && !PortableFolder.BoundLinks(op.Old)) &&
                        !(op.RebindWeb && asset.Name == "web/config.json") &&
                        !(newWeb && asset.Part == Part.Web) &&
                        !(op.Action == SetupAction.Repair && op.Missing.Contains(asset.Name)))
                        desired.Add(asset.Name, asset);
            }
        }

        bool Wants(Part part)
        {
            if (!Installation.Includes(target.Options, part)) return false;
            return complete || (part == Part.Web && newWeb) ||
                !Installation.Includes(PortableFolder.Effective(op.Old), part) ||
                (op.Action == SetupAction.Repair &&
                 op.Old.Files.Any(a => a.Part == part && op.Missing.Contains(a.Name)));
        }

        void Add(Part part, string name, Action<Stream> copy)
        {
            if (desired.ContainsKey(name) && (stage == null || !stage.Sources.ContainsKey(name))) return;
            Check(Installation.Fits(name, part), "安装包包含不能接管的内容。\n" + name);
            target.PathFor(name);
            if (stage == null)
            {
                desired.Add(name, new Asset { Name = name, Part = part });
                return;
            }
            string hash = stage.WriteFile(name, copy);
            if (op.Action == SetupAction.Repair)
                Check(op.Old.Find(name)?.Hash == hash, "修复来源和已安装的版本不一致。\n" + name);
            desired.Add(name, new Asset { Name = name, Hash = hash, Part = part });
        }

        void Bytes(Part part, string name, byte[] contents)
        {
            Add(part, name, s => s.Write(contents, 0, contents.Length));
        }

        bool Reuse(Part part, string name, string digest)
        {
            if (op.Action != SetupAction.Update || digest == null) return false;
            var old = op.Old.Find(name);
            if (old == null || old.Hash != digest || old.Part != part || op.Current[name] != digest) return false;
            desired.Add(name, old);
            return true;
        }

        void Copy(Part part, string name, ZipArchiveEntry entry, bool nested = false)
        {
            if (!nested && entry != null && Reuse(part, name, sourcePackage.EntryHash(entry.FullName))) return;
            Check(entry != null && entry.Length <= 512L * 1024 * 1024, "无法读取所需的安装内容。\n" + name);
            Add(part, name, s =>
            {
                using (var input = entry.Open()) input.CopyTo(s, 131072);
                Check(s.Position == entry.Length, "安装包数据不完整。\n" + name);
            });
        }

        static ZipArchiveEntry Entry(ZipArchive zip, string name)
        {
            return zip.GetEntry(name) ?? throw new SetupException("安装包缺少文件。\n" + name);
        }

        static ZipArchiveEntry Attachment(ZipArchive zip, string prefix)
        {
            return zip.Entries.Single(e => e.FullName.StartsWith("upstream/" + prefix, StringComparison.Ordinal) &&
                e.FullName.EndsWith(".zip", StringComparison.Ordinal));
        }

        void Nested(ZipArchiveEntry source, Part part, string folder)
        {
            string digest = sourcePackage.EntryHash(source.FullName);
            if (op.Action == SetupAction.Update)
            {
                // The previous inventory can vouch for all members of an unchanged
                // archive. Every retained member was independently checked in preflight.
                var matched = op.Old.Files.Where(f => f.Part == part &&
                    f.Name.StartsWith(folder, StringComparison.Ordinal) &&
                    (part != Part.Base || !f.Name.StartsWith(Config, StringComparison.Ordinal))).ToArray();
                if (matched.Length != 0 && matched.All(f => f.Archive == digest && op.Current[f.Name] == f.Hash))
                {
                    foreach (var f in matched) desired.Add(f.Name, f);
                    return;
                }
            }
            using (var stream = source.Open())
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                long total = 0;
                foreach (var member in archive.Entries)
                {
                    if (member.Name.Length == 0) continue;
                    total = checked(total + member.Length);
                    Check(total < 1024L * 1024 * 1024 && (member.ExternalAttributes & (int)FileAttributes.ReparsePoint) == 0 &&
                          ((member.ExternalAttributes >> 16) & 0xf000) != 0xa000, "随包压缩文件不受支持。");
                    string name = folder + member.FullName;
                    bool retained = (name == Player && Reuse(part, name, PackageBundle.PlayerHash)) ||
                                    (name == Core && Reuse(part, name, PackageBundle.CoreHash));
                    if (!retained) Copy(part, name, member, true);
                    var asset = desired[name];
                    desired[name] = new Asset { Name = name, Part = part, Hash = asset.Hash, Archive = digest };
                }
            }
        }

        void BaseFiles(ZipArchive zip)
        {
            if (!target.Addon) Nested(Attachment(zip, "mpv.net-v"), Part.Base, "player/");
            foreach (var item in zip.Entries)
            {
                string name = item.FullName;
                if (name.StartsWith("config/", StringComparison.Ordinal) &&
                    !name.EndsWith(".example", StringComparison.OrdinalIgnoreCase))
                    Copy(Part.Base, Config + name.Substring("config/".Length), item);
                if (name == "LICENSE" || name == "LICENSES.md" || name.StartsWith("licenses/", StringComparison.Ordinal))
                    Copy(Part.Base, name, item);
            }
            if (target.LegacyLauncher) Copy(Part.Base, Launcher, Entry(zip, "tools/KitPlayerLaunch.exe"));
            if (op.Action != SetupAction.Rollback)
                Bytes(Part.Base, Maintenance, PackageBundle.GetMaintenanceBytes());
            // The legacy about/update readers only need version and location. The legacy
            // maintenance writer deliberately rejects this identity-only record (no backup).
            if (target.Addon)
            {
                Bytes(Part.Base, Identity, Utf8.GetBytes(Json(new {
                    schema = 1, owner = "mpvnet-kit", kind = "receipt", target = target.ConfigPath,
                    packageVersion = target.Version, packageManifestSha256 = sourcePackage.ManifestDigest,
                    addonInstance = target.Instance, player = target.Location().Player
                })));
                return;
            }
            if (target.Portable)
            {
                Bytes(Part.Base, Identity, Utf8.GetBytes(Json(new {
                    schema = 1, owner = "mpvnet-kit", kind = "receipt", target = ".",
                    packageVersion = target.Version, packageManifestSha256 = sourcePackage.ManifestDigest,
                    portableInstance = target.Instance
                })));
            }
            else
                Bytes(Part.Base, Identity, Utf8.GetBytes(Json(new {
                    schema = 1, owner = "mpvnet-kit", kind = "receipt", target = target.Location().Config,
                    packageVersion = target.Version, packageManifestSha256 = sourcePackage.ManifestDigest,
                    standardInstance = target.Instance
                })));
            Check(desired[Player].Hash == Expected(Player, PackageBundle.PlayerHash) &&
                  desired[Core].Hash == Expected(Core, PackageBundle.CoreHash) &&
                  (!target.LegacyLauncher || desired[Launcher].Hash == Expected(Launcher, PackageBundle.LauncherHash)),
                  "播放器或启动器与已核验的安装包不一致。");
        }

        string Expected(string name, string bundled)
        {
            if (op.Action == SetupAction.Repair) return op.Old.Find(name).Hash;
            if (op.Action == SetupAction.Rollback) return op.Old.Previous.Files.Single(f => f.Name == name).Hash;
            return bundled;
        }

        static string Text(ZipArchive zip, string name)
        {
            using (var input = Entry(zip, "config/browser/" + name).Open())
            using (var reader = new StreamReader(input, Utf8)) return reader.ReadToEnd();
        }

        void Browser(ZipArchive zip)
        {
            Copy(Part.Web, "player/KitWebPlayer.exe", Entry(zip, "tools/KitWebPlayer.exe"));
            Copy(Part.Web, "web/url-scheme-handler.exe", Entry(zip, "upstream/url-scheme-handler.exe"));
            using (var input = Attachment(zip, "python-").Open())
            using (var python = new ZipArchive(input, ZipArchiveMode.Read))
                Copy(Part.Web, "web/vcruntime140.dll", Entry(python, "vcruntime140.dll"), true);
            if (target.Portable && !PortableFolder.BoundWeb(target))
            {
                // An update in a detached copy must not silently retarget the
                // association if the directory is later returned to its origin.
                const string mapping = "web/config.json";
                var retained = op.Old.Find(mapping);
                Check(retained != null && op.Current[mapping] == retained.Hash,
                      "原网页关联文件缺失。请先移除网页关联，或在当前目录重新关联。");
                desired[mapping] = retained;
            }
            else WebMapping();
            string script = Text(zip, "external-player.user.js");
            var sites = new List<string>();
            if (target.Options.Bilibili) sites.Add("bilibili");
            else script = Regex.Replace(script, @"(?m)^// @match +https://www\.bilibili\.com/\*\r?\n", "");
            if (target.Options.YouTube) sites.Add("youtube");
            else script = Regex.Replace(script, @"(?m)^// @match +https://www\.youtube\.com/\*\r?\n", "");
            string guide = Text(zip, "guide.html").Replace("data-sites=\"bilibili youtube\"",
                                                          "data-sites=\"" + string.Join(" ", sites) + "\"");
            string revision;
            using (var fields = new MemoryStream())
            using (var writer = new BinaryWriter(fields, Utf8))
            {
                foreach (var text in new[] { script, guide })
                {
                    var data = Utf8.GetBytes(text);
                    writer.Write(data.Length);
                    writer.Write(data);
                }
                writer.Flush();
                revision = Hash(fields.ToArray());
            }
            const string folder = Config + "kit-tools/browser/";
            Bytes(Part.Web, folder + revision + "/external-player.user.js", Utf8.GetBytes(script));
            Bytes(Part.Web, folder + revision + "/guide.html", Utf8.GetBytes(guide));
            Bytes(Part.Web, folder + "selected.txt", Utf8.GetBytes(revision));
        }

        void WebMapping()
        {
            // This is the protocol handler's machine-specific launch command,
            // never a source for selecting files or inferring a previous root.
            var handler = new { is_registry_added = true, apps = new[] {
                new { name = "MPVNET", path = target.PathFor("player/KitWebPlayer.exe") }
            } };
            Bytes(Part.Web, "web/config.json", Utf8.GetBytes(Json(handler)));
        }

        void Link(bool desktop)
        {
            Part part = desktop ? Part.Desktop : Part.StartMenu;
            string name = desktop ? Desktop : Menu;
            if (!Wants(part) || desired.ContainsKey(name)) return;
            string file = stage.Allocate(name, ".lnk");
            WindowsShell.CreateShortcut(target.Location(), file);
            desired.Add(name, new Asset { Name = name, Part = part, Hash = stage.FinishFile(file) });
        }

        // Enumerate exactly the same package members in preview and publication.
        // No temp files, target directories or registry keys are created by preview.
        internal static IEnumerable<Asset> InspectNames(Operation operation)
        {
            var projection = new Payload(operation, null);
            projection.Populate((percent, text) => { });
            return projection.desired.Values;
        }

        void Populate(Action<int, string> progress)
        {
            if (target == null) return;
            if (op.Action == SetupAction.Rollback)
            {
                if (op.Missing.Contains(Maintenance))
                {
                    var helper = PackageBundle.GetMaintenanceBytes();
                    Check(Hash(helper) == op.Old.Find(Maintenance).Hash,
                        "维护程序缺失，请先从当前版本的完整安装包修复。");
                    Bytes(Part.Base, Maintenance, helper);
                }
                if (op.Source == null)
                {
                    progress(20, "正在准备上一版文件…");
                    op.Old.Previous.Restore(op, stage, desired);
                    if (target.Options.Web && !desired.ContainsKey("web/config.json"))
                    {
                        Check(PortableFolder.BoundWeb(target), "原网页关联文件缺失，请先为当前目录重新关联。");
                        WebMapping();
                    }
                }
            }
            if (op.Source != null)
            {
                progress(10, "正在核对离线安装包…");
                using (var package = PackageBundle.Open(op.Source, target))
                {
                    sourcePackage = package;
                    var zip = package.Archive;
                    if (Wants(Part.Base))
                    {
                        progress(19, target.Addon ? "正在准备套件配置…" : "正在准备 mpv.net 和播放配置…");
                        BaseFiles(zip);
                    }
                    progress(34, "正在准备所选组件…");
                    if (Wants(Part.Ffmpeg))
                        Copy(Part.Ffmpeg, Config + "kit-tools/ffmpeg/ffmpeg.exe", Entry(zip, "upstream/ffmpeg.exe"));
                    if (Wants(Part.Python))
                        Nested(Attachment(zip, "python-"), Part.Python, Config + "kit-tools/python/");
                    if (Wants(Part.Online))
                    {
                        Copy(Part.Online, Config + "yt-dlp.exe", Entry(zip, "upstream/yt-dlp.exe"));
                        Nested(Attachment(zip, "deno-"), Part.Online, Config + "kit-tools/deno/");
                    }
                    if (Wants(Part.Web)) Browser(zip);
                    if (op.SavePackage && stage != null)
                    {
                        progress(43, "正在保存离线安装包…");
                        Check(stage.WriteFile(Cache + target.Payload, package.CopyPayloadTo) == target.Payload,
                              "保存安装包失败，请检查可用空间。");
                    }
                }
            }
            if (op.RebindWeb) WebMapping();
            Link(true);
            Link(false);
        }

        internal void Prepare(Action<int, string> progress)
        {
            Populate(progress);
            if (target == null)
            {
                if (op.Old.Addon) Original.Prepare(op, stage);
                return;
            }
            target.Files = desired.Values.OrderBy(a => a.Name, Names).ToList();
            if (op.Action == SetupAction.Update) UndoUpdate.Capture(op, stage);
            if (op.Action == SetupAction.Repair)
                Check(target.Files.Count == op.Old.Files.Count(a =>
                        Installation.Includes(target.Options, a.Part)) && target.Files.All(a => op.Old.Find(a.Name) != null),
                    "安装包与需要修复的文件不一致。");
            var dirs = target.OwnedFolders();
            var inherited = new HashSet<string>(Names);
            if (op.Old != null) inherited.UnionWith(op.Old.Directories);
            else if (!target.Addon && !target.Portable && Personal.CheckNewRoot(target.Root))
            {
                var profile = Read<RetainedProfile>(Saved);
                inherited.UnionWith(profile.Directories.Where(Personal.IsProfileDirectory));
            }
            target.Directories = dirs.Where(d => inherited.Contains(d) ||
                !Directory.Exists(target.DirectoryPath(d))).OrderBy(d => d, Names).ToList();
            target.Validate();
            if (target.Addon) Original.Prepare(op, stage);
        }
    }
}
