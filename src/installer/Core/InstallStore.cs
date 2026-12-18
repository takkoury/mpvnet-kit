using System;
using System.Collections.Generic;
using System.IO;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // A distribution can select a player. A maintenance executable may operate
    // only on the record in its own directory. Never redirect the standard store.
    internal sealed class InstallStore
    {
        internal static readonly InstallStore Standard = new InstallStore(Storage.Data, null, false);
        static readonly string Addons = Path.Combine(Home, @"mpvnet-kit\addons");
        internal readonly string Data, SelectedRoot;
        internal readonly bool Addon, Portable;

        InstallStore(string path, string selected, bool addon, bool portable = false)
        {
            Data = path;
            SelectedRoot = selected;
            Addon = addon;
            Portable = portable;
        }

        internal const string LocalFolder = ".mpvnet-kit";
        internal static InstallStore ForPortable(string root)
        {
            root = InstallRoot(root, true);
            return new InstallStore(Child(root, LocalFolder), root, false, true);
        }

        internal static InstallStore ForAddon(string root)
        {
            root = InstallRoot(root);
            return new InstallStore(Child(Addons, Hash(Utf8.GetBytes(root.ToUpperInvariant()))), root, true);
        }

        internal static InstallStore ForPlayer(string path)
        {
            path = Local(path);
            Check(Same(Path.GetFileName(path), "mpvnet.exe"), "请选择已有播放器的 mpvnet.exe。");
            return ForAddon(Path.GetDirectoryName(path));
        }

        internal static InstallStore ForExecutable()
        {
            if (PackageBundle.HasPayload) return Standard;
            string path = Path.GetDirectoryName(PackageBundle.SelfPath);
            if (Directory.Exists(Path.Combine(path, LocalFolder))) return ForPortable(path);
            if (!Same(Path.GetDirectoryName(path), Addons)) return Standard;
            Check(Digest.IsMatch(Path.GetFileName(path)) &&
                  Same(Path.GetFileName(PackageBundle.SelfPath), Maintenance), "无法识别本地维护程序。");
            return new InstallStore(Local(path), null, true);
        }

        internal string Record => Child(Data, "installation.json");
        internal string PendingPath => Child(Data, "pending.json");
        internal string CommittedPath => Child(Data, "committed.json");
        internal string Retained => Child(Data, "retained.json");
        internal string Helper => Child(Data, Maintenance);

        internal string Package(string digest)
        {
            Check(digest != null && Digest.IsMatch(digest), "无法识别安装包摘要。");
            return Child(Data, "packages/" + digest + ".zip");
        }

        internal void Match(Installation item)
        {
            if (item == null) return;
            if (Portable)
            {
                Check(item.Portable && item.Root == "." && Same(SelectedRoot, item.PhysicalRoot),
                      "这份便携记录与当前目录不匹配。请保留整个文件夹。");
                return;
            }
            Check(!item.Portable && Addon == item.Addon && Same(Data, item.Store.Data) &&
                  (SelectedRoot == null || Same(SelectedRoot, item.Root)),
                  "这份安装的记录与所选播放器不匹配，请检查原来的位置。");
        }

        // A file at the target is not the authority for a vacant slot. It may
        // already have been removed during an interrupted uninstall. Read only
        // reservations here; another instance's records never authorize writes.
        static IEnumerable<Installation> Claims(string directory)
        {
            foreach (string name in new[] { "pending.json", "committed.json" })
            {
                var tx = Read<Transaction>(Child(directory, name));
                if (tx?.Old != null) yield return tx.Old;
                if (tx?.Next != null) yield return tx.Next;
            }
            var current = Read<Installation>(Child(directory, "installation.json"));
            if (current != null) yield return current;
        }

        static IEnumerable<string> Stores()
        {
            yield return Standard.Data;
            NoLinks(Addons);
            if (Directory.Exists(Addons))
                foreach (var dir in Directory.EnumerateDirectories(Addons))
                    if (Digest.IsMatch(Path.GetFileName(dir))) yield return dir;
        }

        internal static IEnumerable<ValueChange> PendingRegistrations()
        {
            foreach (var change in PortableWebChange.PendingValues()) yield return change;
            foreach (string directory in Stores())
            {
                var tx = Read<Transaction>(Child(directory, "pending.json"));
                if (tx != null)
                    foreach (var value in tx.Values) yield return value;
            }
        }

        // Both portable layouts and standard installs keep the profile under
        // root. Only an add-on can also claim a separate configuration tree.
        internal static void CheckVacant(string root, string config = null)
        {
            foreach (string directory in Stores())
                foreach (var item in Claims(directory))
                {
                    Check(!string.IsNullOrEmpty(item.Root) && (!item.Addon || !string.IsNullOrEmpty(item.ConfigPath)),
                          "发现无法识别的安装记录，请先检查。");
                    string other = item.Addon ? item.ConfigPath : new InstallLocation(item.Root).Config;
                    bool Vacant(string path) => !Under(path, item.Root) && !Under(item.Root, path) &&
                                                !Under(path, other) && !Under(other, path);
                    Check(Vacant(root) && (config == null || Vacant(config)),
                          "播放器或配置目录已由另一份安装使用。请先管理或恢复那份安装，再重试。\n" + item.Root);
                }
        }
    }
}
