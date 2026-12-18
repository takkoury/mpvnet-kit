using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // A staging area is never a rollback source. An interrupted build leaves a small
    // append-only inventory of completed files, not a reason to delete a whole directory.
    internal sealed class Stage : IDisposable
    {
        const string Prefix = "mpvnet-kit/staging/1 ";
        const string Inventory = "contents.txt";
        readonly string root, id;
        readonly InstallStore store;
        internal readonly Dictionary<string, string> Sources = new Dictionary<string, string>(Names);

        internal Stage(string id, InstallStore scope = null)
        {
            this.id = id;
            store = scope ?? InstallStore.Standard;
            root = Child(store.Data, "staging/" + id);
            Check(!Directory.Exists(root), "本次操作的暂存位置已被占用。");
            EnsureDirectory(root);
            using (var file = new FileStream(Child(root, Inventory), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] header = Utf8.GetBytes(Prefix + id + "\n");
                file.Write(header, 0, header.Length);
                file.Flush(true);
            }
        }

        internal string Allocate(string name, string extension)
        {
            string file = Child(root, Guid.NewGuid().ToString("N") + extension);
            Check(!File.Exists(file) && !Sources.ContainsKey(name), "安装包中存在重复文件。\n" + name);
            Sources.Add(name, file);
            return file;
        }

        internal string FinishFile(string file)
        {
            string digest = FileHash(file);
            Check(digest != null && Same(Path.GetDirectoryName(file), root), "未能保存安装文件。");
            byte[] row = Utf8.GetBytes(Path.GetFileName(file) + " " + digest + "\n");
            using (var log = new FileStream(Child(root, Inventory), FileMode.Append, FileAccess.Write, FileShare.None))
                log.Write(row, 0, row.Length);
            return digest;
        }

        internal string WriteFile(string name, Action<Stream> write)
        {
            string file = Allocate(name, ".data");
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072))
            {
                try { write(output); output.Flush(true); }
                catch { output.Dispose(); NoLinks(file); File.Delete(file); throw; }
            }
            return FinishFile(file);
        }

        internal void CopyVerified(string name, string source, string expected)
        {
            NoLinks(source);
            string digest = WriteFile(name, output =>
            {
                using (var input = File.OpenRead(source)) input.CopyTo(output, 131072);
            });
            Check(digest == expected, "文件内容已发生变化，请重新检查。\n" + source);
        }

        internal static void CheckInterruptedPreparation(InstallStore store)
        {
            string path = Child(store.Data, "staging");
            if (!Directory.Exists(path)) return;
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                string id = Path.GetFileName(entry);
                string inventory = Child(entry, Inventory);
                Check(Id.IsMatch(id) && File.Exists(inventory) &&
                      File.ReadLines(inventory, Utf8).FirstOrDefault() == Prefix + id,
                      "暂存目录里还有来源不明的文件。请检查后重试。");
            }
        }

        internal static void CleanInterruptedPreparation(InstallStore store)
        {
            var parent = Child(store.Data, "staging");
            if (!Directory.Exists(parent)) return;
            foreach (string path in Directory.GetDirectories(parent))
            {
                string name = Path.GetFileName(path);
                if (Id.IsMatch(name)) Clean(name, store);
            }
        }

        internal static void Clean(string id, InstallStore store)
        {
            Check(Id.IsMatch(id), "暂存记录无效。");
            string folder = Child(store.Data, "staging/" + id);
            string file = Child(folder, Inventory);
            if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) return;
            var lines = File.ReadAllLines(file, Utf8);
            if (lines.Length == 0 || lines[0] != Prefix + id) return;
            bool clean = true;
            for (int n = 1; n < lines.Length; ++n)
            {
                var row = Regex.Match(lines[n], @"\A([a-f0-9]{32}\.(?:data|lnk)) ([a-f0-9]{64})\z");
                if (!row.Success) { clean = false; continue; }
                string path = Child(folder, row.Groups[1].Value);
                string actual = FileHash(path);
                if (actual == null) continue;
                if (actual == row.Groups[2].Value) File.Delete(path);
                else clean = false;
            }
            if (clean) File.Delete(file);
            RemoveIfEmpty(folder);
            RemoveIfEmpty(Path.GetDirectoryName(folder));
        }

        public void Dispose()
        {
            try { Clean(id, store); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SetupException) { }
        }
    }
}
