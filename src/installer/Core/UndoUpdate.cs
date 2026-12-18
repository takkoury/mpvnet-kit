using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // One release, never a chain of installations. No registry data, absolute paths,
    // original user files or executable maintenance code belong to this snapshot.
    internal sealed class UndoUpdate
    {
        internal const string Prefix = "@undo/";
        public string Version { get; set; }
        public string Payload { get; set; }
        public long Size { get; set; }
        public string KitPlayerHash { get; set; }
        public string KitCoreHash { get; set; }
        public bool Bilibili { get; set; }
        public bool YouTube { get; set; }
        public List<Asset> Files { get; set; }
        public List<string> Saved { get; set; }

        // Reuse the current helper, shortcuts and machine-specific web command.
        internal static bool Versioned(Asset item) =>
            item.Name != Maintenance && item.Name != Desktop && item.Name != Menu && item.Name != "web/config.json";

        internal void Validate(Installation owner)
        {
            const string invalid = "上次更新的撤回记录不完整，请保留现有文件。";
            Check(Regex.IsMatch(Version ?? "", @"\A[0-9]+\.[0-9]+\.[0-9]+\z") &&
                  Digest.IsMatch(Payload ?? "") && Payload != owner.Payload && Size > 0 &&
                  (KitPlayerHash == null || Digest.IsMatch(KitPlayerHash)) &&
                  (KitCoreHash == null || Digest.IsMatch(KitCoreHash)) &&
                  Files != null && Files.Count <= 5000 && Saved != null && Saved.Count <= Files.Count, invalid);
            var names = new HashSet<string>(Names);
            var hashes = new HashSet<string>();
            foreach (var item in Files)
            {
                Check(item != null && item.Name != null && names.Add(item.Name) && Versioned(item) &&
                      Installation.Fits(item.Name, item.Part) && (!owner.Addon || AddonTarget.ManagedName(item.Name)) &&
                      Digest.IsMatch(item.Hash ?? "") && (item.Archive == null || Digest.IsMatch(item.Archive)), invalid);
                foreach (var part in item.Name.Split('/')) CheckPart(part);
                if (owner.FlatPortable) PortableFolder.FlatName(item.Name);
                hashes.Add(item.Hash);
            }
            Check(names.Contains(Identity) && names.Contains(Config + "mpv.conf") &&
                  (owner.Addon || (names.Contains(Player) && names.Contains(Core))) &&
                  (!owner.LegacyLauncher || names.Contains(Launcher)) &&
                  (!names.Contains(Launcher) || (!owner.Addon && !owner.FlatPortable)) &&
                  Saved.All(hashes.Remove), invalid);
        }

        internal static string PathFor(InstallStore store, string name)
        {
            string digest = name.Substring(Prefix.Length);
            Check(Digest.IsMatch(digest), "无法确认上次更新的备份。");
            return Child(store.Data, "undo/" + digest + ".bak");
        }

        internal static string Expected(Installation owner, string name)
        {
            string digest = name.Substring(Prefix.Length);
            return owner?.Previous?.Saved.Contains(digest) == true ? digest : null;
        }

        internal void SelectVersion(Installation next)
        {
            // v1 inventories always include the launcher. Select the matching
            // shell template before the registry diff or link creation runs.
            if (Files.Any(f => f.Name == Launcher))
                next.Format = next.Portable ? Installation.LegacyPortableFormat : Installation.LegacyStandard;
            next.Version = Version;
            next.Payload = Payload;
            next.Size = Size;
            next.KitPlayerHash = KitPlayerHash;
            next.KitCoreHash = KitCoreHash;
            next.Previous = null;
        }

        internal void InspectBackups(Operation op)
        {
            bool changed = false;
            foreach (string digest in Saved)
            {
                string key = Prefix + digest;
                string actual = FileHash(PathFor(op.Store, key));
                if (actual == digest) op.Current.Add(key, digest);
                else if (actual != null) changed = true;
            }
            if (changed) op.Warnings.Add("上次更新的部分备份已被改动，这些文件将保留。");
        }

        // Build the delta only after the new payload has been resolved. FileStep
        // publishes/removes these blobs in the very same transaction as the receipt.
        internal static void Capture(Operation op, Stage stage)
        {
            var old = op.Old;
            var next = op.Next;
            if (old.Payload == next.Payload) return;
            var previous = new UndoUpdate {
                Version = old.Version, Payload = old.Payload, Size = old.Size,
                KitPlayerHash = old.KitPlayerHash, KitCoreHash = old.KitCoreHash,
                Bilibili = old.Options.Bilibili, YouTube = old.Options.YouTube,
                Files = old.Files.Where(Versioned).ToList()
            };
            var saved = new HashSet<string>();
            foreach (var file in previous.Files)
            {
                if (next.Find(file.Name)?.Hash == file.Hash || op.Current[file.Name] != file.Hash ||
                    !saved.Add(file.Hash)) continue;
                string key = Prefix + file.Hash;
                if (op.Current.ContainsKey(key)) continue;
                string path = PathFor(op.Store, key);
                Check(!File.Exists(path) && !Directory.Exists(path),
                      "保存更新备份的位置已有文件，请先另存该文件再更新。\n" + path);
                stage.CopyVerified(key, old.PathFor(file.Name), file.Hash);
            }
            previous.Saved = saved.OrderBy(s => s, StringComparer.Ordinal).ToList();
            next.Previous = previous;
        }

        IEnumerable<Asset> Selected(SetupOptions options) =>
            Files.Where(f => Installation.Includes(options, f.Part));

        static bool Present(Operation op, Asset file) =>
            op.Current.TryGetValue(file.Name, out var actual) && actual == file.Hash;

        internal bool NeedsSource(Operation op)
        {
            var selected = op.Next.Options;
            bool changedSites = selected.Web && (Bilibili != selected.Bilibili || YouTube != selected.YouTube);
            // A retired file may have been replaced with a user file since the
            // update. Add-ons compare such paths with the original takeover list.
            if (!op.Store.Addon)
                foreach (var item in Selected(selected))
                {
                    if (op.Current.ContainsKey(item.Name) || (item.Part == Part.Web && changedSites)) continue;
                    string path = op.Next.PathFor(item.Name);
                    Check(!File.Exists(path) && !Directory.Exists(path),
                          "上一版文件的位置已被占用，请先移出该文件再撤回更新。\n" + path);
                }
            // A component added after the update has no trusted previous bytes.
            // The old full package can also refill any missing or damaged backup.
            return changedSites ||
                   (selected.Online && !Files.Any(f => f.Part == Part.Online)) ||
                   (selected.Ffmpeg && !Files.Any(f => f.Part == Part.Ffmpeg)) ||
                   (selected.Python && !Files.Any(f => f.Part == Part.Python)) ||
                   Selected(selected).Any(f => !Present(op, f) && !op.Current.ContainsKey(Prefix + f.Hash));
        }

        internal void Restore(Operation op, Stage stage, Dictionary<string, Asset> desired)
        {
            foreach (var file in Selected(op.Next.Options))
            {
                if (stage != null && !Present(op, file))
                    stage.CopyVerified(file.Name, PathFor(op.Store, Prefix + file.Hash), file.Hash);
                desired.Add(file.Name, file);
            }
        }
    }
}
