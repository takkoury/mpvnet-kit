using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Unlike FileStep's temporary before-image, an original survives every
    // successful update. A null digest means the name did not exist at takeover.
    internal sealed class Original
    {
        internal const string Prefix = "@original/";
        public string Name { get; set; }
        public Part Part { get; set; }
        public string Hash { get; set; }

        internal string Key => Prefix + Name;

        internal static string PathFor(InstallStore store, string name)
        {
            Check(store.Addon && !string.IsNullOrEmpty(name), "无法定位加装前的原件。");
            return Child(store.Data, "originals/" + Storage.Hash(Utf8.GetBytes(name.ToUpperInvariant())) + ".bak");
        }

        internal static Original Find(Installation owner, string name)
        {
            return owner?.Originals?.FirstOrDefault(o => Same(o.Name, name));
        }

        internal static void Validate(Installation owner)
        {
            const string bad = "无法核实加装前的原件清单，现有文件已保留。";
            Check(owner.Originals != null && owner.Originals.Count <= 10000, bad);
            var seen = new HashSet<string>(Names);
            foreach (var item in owner.Originals)
            {
                Check(item != null && !string.IsNullOrEmpty(item.Name) && seen.Add(item.Name) &&
                      (AddonTarget.CanReplace(item.Name) || (item.Name == Identity && item.Hash != null)) &&
                      Installation.Fits(item.Name, item.Part) &&
                      (item.Hash == null || Digest.IsMatch(item.Hash)), bad);
                owner.PathFor(item.Name);
            }
            foreach (var file in owner.Files)
                Check(file != null && file.Name != null &&
                      (!AddonTarget.CanReplace(file.Name) || seen.Contains(file.Name)), bad);
        }

        internal static void Inspect(Operation op, IEnumerable<Asset> desired, LegacyInstallation legacy)
        {
            var next = op.Next;
            var old = op.Old;
            var before = (old?.Originals ?? new List<Original>()).ToDictionary(x => x.Name, Names);
            var selected = desired.ToDictionary(x => x.Name, Names);
            var saved = new List<string>();
            foreach (var item in before.Values)
            {
                if (item.Hash == null) continue;
                string path = PathFor(op.Store, item.Name);
                Check(FileHash(path) == item.Hash, "加装前的原件缺失或已改变，无法安全继续。请先恢复这份原件。\n" + path);
                op.Current.Add(item.Key, item.Hash);
            }
            foreach (var asset in selected.Values)
            {
                if (old?.Find(asset.Name) != null) continue;
                string path = next.PathFor(asset.Name);
                string actual = FileHash(path);
                if (!AddonTarget.CanReplace(asset.Name) && !(asset.Name == Identity && legacy != null))
                {
                    Check(actual == null, "已有安装或维护文件占用了这个位置。请确认原来的安装。\n" + path);
                    continue;
                }
                Original item;
                if (before.TryGetValue(asset.Name, out item))
                {
                    Check(actual == item.Hash, "上次移除此组件后，原位置的文件又发生了变化。请先另存并恢复原状。\n" + path);
                }
                else
                {
                    item = new Original { Name = asset.Name, Hash = actual, Part = asset.Part };
                    before.Add(item.Name, item);
                    if (actual != null)
                    {
                        Expect(PathFor(op.Store, item.Name), null);
                        saved.Add(asset.Name.StartsWith(Config, StringComparison.Ordinal)
                            ? asset.Name.Substring(Config.Length) : Path.GetFileName(path));
                    }
                }
                op.Current.Add(asset.Name, actual);
            }
            LegacyInstallation.Confirm(op, legacy, before, selected);
            if (next != null) next.Originals = before.Values.OrderBy(o => o.Name, Names).ToList();
            if (saved.Count > 0)
            {
                saved.Sort(Names);
                op.RecordChange("先备份再接管 " + saved.Count + " 个已有文件（" +
                    string.Join("、", saved.Take(3)) + (saved.Count > 3 ? "等" : "") + "）");
            }
            int restoring = before.Values.Count(item => item.Hash != null &&
                old?.Find(item.Name) != null && !selected.ContainsKey(item.Name));
            if (restoring > 0) op.RecordChange("恢复加装前的 " + restoring + " 个原件");
        }

        internal static void Prepare(Operation op, Stage stage)
        {
            if (op.Next != null)
            {
                foreach (var item in op.Next.Originals)
                    if (item.Hash != null && Find(op.Old, item.Name) == null)
                        stage.CopyVerified(item.Key, op.Next.PathFor(item.Name), item.Hash);
            }
            if (op.Old == null) return;
            foreach (var item in op.Old.Originals)
            {
                if (item.Hash == null || op.Old.Find(item.Name) == null || op.Next?.Find(item.Name) != null) continue;
                stage.CopyVerified(item.Name, PathFor(op.Store, item.Name), item.Hash);
            }
        }

        // Only on the edge between managed and released may a logical path
        // carry the pre-kit digest instead of the installed asset's digest.
        internal static string Expected(Installation owner, Installation other, string name)
        {
            if (name.StartsWith(Prefix, StringComparison.Ordinal))
                return Find(owner, name.Substring(Prefix.Length))?.Hash;
            var asset = owner?.Find(name);
            if (asset != null) return asset.Hash;
            return other?.Find(name) != null ? Find(other, name)?.Hash : null;
        }
    }
}
