using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // A folder has no entry in the installation catalogue. Windows integration is
    // opt-in and tied to this user, machine and location rather than a copied ID.
    internal static class PortableFolder
    {
        // The payload, undo inventory and journal share the same logical names
        // across layouts. Only the player subtree is projected onto the root.
        static readonly HashSet<string> Reserved = new HashSet<string>(Names) {
            InstallStore.LocalFolder, Maintenance, Launcher, "LICENSE", "LICENSES.md", "licenses", "web", "player"
        };

        internal static string FlatName(string name)
        {
            const string prefix = "player/";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return name;
            string relative = name.Substring(prefix.Length);
            string top = relative.Split('/')[0];
            // A DOS short name could also alias a private directory.
            Check(!Reserved.Contains(top) && !top.Contains("~"),
                  "播放器文件与便携版的保留位置冲突。\n" + name);
            return relative;
        }

        internal static string Stamp(string root)
        {
            return Token(new[] { Environment.MachineName, Home.ToUpperInvariant(), root.ToUpperInvariant() });
        }

        // All extractions of a ZIP start with the same local receipt. Allocate
        // a separate Windows identity only if the user opts into integration.
        // Old nested copies keep their original stamps and shortcut descriptions.
        internal static string WindowsId(Installation item)
        {
            var binding = item.WebBinding ?? item.LinkBinding;
            if (!item.FlatPortable || binding == null) return item.Instance;
            Check(binding.Length == 97 && binding[32] == '/' && Id.IsMatch(binding.Substring(0, 32)),
                  "便携版的本机入口标识无效。");
            return binding.Substring(0, 32);
        }

        static string Binding(Installation item, string root, string id)
        {
            return item.FlatPortable ? id + "/" + Stamp(root) : Stamp(root);
        }

        internal static bool BoundLinks(Installation item)
        {
            return !item.Portable || item.LinkBinding == Binding(item, item.PhysicalRoot, WindowsId(item));
        }

        internal static bool BoundWeb(Installation item, string root = null)
        {
            return !item.Portable || item.WebBinding == Binding(item, root ?? item.PhysicalRoot, WindowsId(item));
        }

        internal static SetupOptions Effective(Installation item)
        {
            var options = item.Options.Copy();
            if (!BoundLinks(item)) options.Desktop = options.StartMenu = false;
            return options;
        }

        internal static string Shortcut(string name)
        {
            var folder = Path.GetDirectoryName(WindowsShell.ShortcutPath(name == Desktop));
            return Local(Child(folder, "mpvnet-kit 便携版.lnk"));
        }

        internal static void CheckNew(InstallStore store, bool staged)
        {
            string root = store.SelectedRoot;
            InstallStore.CheckVacant(root);
            CheckOutside(root);
            if (!Directory.Exists(root)) return;
            foreach (var path in Directory.EnumerateFileSystemEntries(root))
            {
                Check(Same(path, store.Data) && Directory.Exists(path),
                      "此处已有文件。请选择专用的空文件夹，或选择包含便携版维护程序的完整目录。");
                Check(Directory.EnumerateFileSystemEntries(path).All(p => Same(p, Child(path, "staging"))),
                      "便携版维护目录已变化，请先保留现场。");
                if (!staged) Stage.CheckInterruptedPreparation(store);
            }
        }

        internal static void CheckOutside(string root, bool includeRoot = false)
        {
            for (var parent = includeRoot ? root : Path.GetDirectoryName(root);
                 parent != null; parent = Path.GetDirectoryName(parent))
                Check(!Directory.Exists(Path.Combine(parent, InstallStore.LocalFolder)),
                    "此处位于另一份便携版内，请选择独立的文件夹。");
        }

        internal static void RequireOptions(SetupOptions options)
        {
            Check(!options.Video && !options.Audio && !options.Playlists && !options.Register,
                  "便携版不登记到 Windows 应用列表或文件打开方式。");
        }

        internal static void Validate(Installation item)
        {
            RequireOptions(item.Options);
            string prefix = item.FlatPortable ? WindowsId(item) + "/" : "";
            bool Valid(string value) => value != null && value.StartsWith(prefix, StringComparison.Ordinal) &&
                Digest.IsMatch(value.Substring(prefix.Length));
            Check(item.DesktopPath == null && item.StartPath == null &&
                (item.Options.Desktop || item.Options.StartMenu
                    ? Valid(item.LinkBinding) : item.LinkBinding == null) &&
                (item.Options.Web ? Valid(item.WebBinding) : item.WebBinding == null),
                "便携版的本机入口记录不完整。");
        }

        internal static void Configure(Operation op, SetupRequest request, string freshId)
        {
            var next = op.Next;
            var old = op.Old;
            var selected = next.Options;
            RequireOptions(selected);
            bool existing = old != null && (old.WebBinding != null || BoundLinks(old));
            var binding = Binding(next, next.PhysicalRoot, existing ? WindowsId(old) : freshId);
            if (selected.Desktop || selected.StartMenu) next.LinkBinding = binding;
            if (selected.Web)
            {
                bool disconnected = old != null && old.Options.Web && !BoundWeb(old);
                if (disconnected && !request.RebindWeb)
                {
                    Check(selected.Bilibili == old.Options.Bilibili && selected.YouTube == old.Options.YouTube,
                          "请先为当前便携版重新关联网页，再更改站点。");
                    next.WebBinding = old.WebBinding;
                }
                else next.WebBinding = binding;
            }
            if (request.RebindWeb)
            {
                Check(old != null && old.Options.Web && !BoundWeb(old) &&
                      Token(Effective(old)) == Token(selected), "请单独确认当前便携版的网页关联。");
                Check(!op.Missing.Any(n => n != "web/config.json" &&
                    (n == Player || n == Core || old.Find(n)?.Part == Part.Web)),
                    "播放器或网页组件不完整，请先检查与修复，再重新关联。");
                op.RebindWeb = true;
                op.RecordChange("将网页播放关联到当前便携版");
            }
        }
    }
}

namespace MpvNetKit.Setup
{
    // While the user is explicitly changing the web protocol, its Windows
    // before-image must stay on this PC. A moved journal never carries commands
    // or registry paths to a second computer. No file is created for normal use.
    internal sealed class PortableWebChange
    {
        public string Location { get; set; }
        public string Former { get; set; }
        public List<ValueChange> Changes { get; set; }

        static string Folder => Path.Combine(Home, @"mpvnet-kit\portable-pending");

        static string FileFor(string id)
        {
            Check(id != null && Id.IsMatch(id), "无法确认网页关联记录。");
            return Child(Folder, id + ".json");
        }

        internal static IEnumerable<ValueChange> PendingValues()
        {
            NoLinks(Folder);
            if (!Directory.Exists(Folder)) yield break;
            foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
            {
                if (!Id.IsMatch(Path.GetFileNameWithoutExtension(file))) continue;
                var change = Read<PortableWebChange>(file);
                if (change == null) continue;
                string origin = LocalName(change.Location);
                var drive = new DriveInfo(Path.GetPathRoot(origin));
                if (drive.IsReady && (drive.DriveType == DriveType.Removable || drive.DriveType == DriveType.Fixed))
                {
                    // The local before-image may outlive the interval between writing
                    // and retiring pending.json. Only a matching pending transaction
                    // can still roll the registration back. Do not delete orphan data.
                    var pending = Child(origin, InstallStore.LocalFolder + "/pending.json");
                    var owner = Read<Transaction>(pending);
                    if (owner == null || !Same(owner.Id, Path.GetFileNameWithoutExtension(file))) continue;
                    Check(owner.WebDigest == Token(change), "网页关联恢复记录已改变，请保留现场。");
                }
                foreach (var value in change.Changes) yield return value;
            }
        }

        internal static void Save(Transaction tx)
        {
            if (!tx.Store.Portable || tx.Values.Count == 0)
            {
                Write(tx.Store.PendingPath, tx);
                return;
            }
            var web = new PortableWebChange { Location = tx.Root, Former = tx.FormerWebRoot, Changes = tx.Values };
            string file = FileFor(tx.Id);
            tx.WebDigest = Token(web);
            Write(file, web);
            try
            {
                tx.Values = new List<ValueChange>();
                Write(tx.Store.PendingPath, tx);
            }
            catch
            {
                Clear(tx);
                throw;
            }
            finally { tx.Values = web.Changes; }
        }

        internal static void Load(Transaction tx)
        {
            if (tx.WebDigest == null) return;
            const string message = "网页关联操作尚未完成。请在原电脑的原目录恢复这份便携版。";
            Check(tx.Store.Portable && tx.Values != null && tx.Values.Count == 0 && Digest.IsMatch(tx.WebDigest), message);
            var web = Read<PortableWebChange>(FileFor(tx.Id));
            Check(web != null && Same(web.Location, tx.Root) && web.Changes != null &&
                  Token(web) == tx.WebDigest, message);
            tx.FormerWebRoot = web.Former;
            tx.Values = web.Changes;
        }

        internal static void Clear(Transaction tx)
        {
            if (tx.WebDigest == null) return;
            string path = FileFor(tx.Id);
            var web = Read<PortableWebChange>(path);
            Check(web != null && Same(web.Location, tx.Root) && Token(web) == tx.WebDigest,
                  "本机网页关联记录已改变，请保留现场。");
            File.Delete(path);
            RemoveIfEmpty(Folder);
        }
    }
}
