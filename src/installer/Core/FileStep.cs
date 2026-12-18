using System;
using System.IO;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    // Keep the before-image beside its target until the commit is durable. The target
    // and backup are on the same volume even when the user chooses a different disk.
    internal sealed class FileStep
    {
        readonly FileChange change;
        readonly string path, backup, writing;

        internal FileStep(FileChange change, string path, string id, int index)
        {
            this.change = change;
            this.path = path;
            string name = ".mk-" + id.Substring(0, 20) + "-" + index;
            string parent = Path.GetDirectoryName(path);
            backup = Child(parent, name + ".old");
            writing = Child(parent, name + ".new");
        }

        internal void VerifyFresh()
        {
            Expect(path, change.Before);
            Expect(backup, null);
            Expect(writing, null);
        }

        internal void Publish(Stage stage, DirectoryGuard held)
        {
            // Stay runnable until the uninstall reaches its commit point.
            if (change.Name == Maintenance && change.After == null) return;
            held.Prepare(Path.GetDirectoryName(path));
            VerifyFresh();
            if (change.After == null)
            {
                File.Move(path, backup);
                return;
            }
            string source = stage.Sources[change.Name];
            NoLinks(source);
            if (Same(Path.GetPathRoot(source), Path.GetPathRoot(path))) File.Move(source, writing);
            else
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(writing, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072))
                {
                    try
                    {
                        input.CopyTo(output, 131072);
                        output.Flush(true);
                    }
                    catch
                    {
                        // The exclusive create succeeded. A full destination volume must not
                        // turn this process's partial copy into an unknown install collision.
                        output.Dispose();
                        NoLinks(writing);
                        File.Delete(writing);
                        throw;
                    }
                }
            }
            Expect(writing, change.After);
            Expect(path, change.Before);
            Expect(backup, null);
            if (change.Before == null) File.Move(writing, path);
            else File.Replace(writing, path, backup);
        }

        internal void VerifyRecovery()
        {
            string temp = FileHash(writing);
            Check(temp == null || temp == change.After,
                  "发现未完成或已改变的暂存文件。请先把它移出，再继续恢复。\n" + writing);
            string actual = FileHash(path);
            bool original = actual == change.Before;
            string saved = FileHash(backup);
            Check((original && saved == null) || (actual == change.After && saved == change.Before),
                "中断后文件又发生了变化，无法安全恢复。请保留原件。\n" + path);
        }

        internal void Restore(DirectoryGuard held)
        {
            held.Hold(Path.GetDirectoryName(path));
            VerifyRecovery();
            if (FileHash(path) != change.Before)
            {
                if (change.Before == null) File.Delete(path);
                else if (change.After == null) File.Move(backup, path);
                else File.Replace(backup, path, null);
            }
            // If a cross-volume copy itself was interrupted, never treat unknown bytes as ours.
            if (change.After != null && FileHash(writing) == change.After) File.Delete(writing);
        }

        internal void Clean()
        {
            if (change.Before == null) return;
            string retired = change.Name == Maintenance && change.After == null ? path : backup;
            string saved = FileHash(retired);
            if (saved == null) return;
            Check(saved == change.Before, "待清理的旧文件已变化，请保留现场。\n" + retired);
            File.Delete(retired);
        }
    }
}
