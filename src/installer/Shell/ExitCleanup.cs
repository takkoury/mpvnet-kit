using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class ExitCleanup
    {
        // Windows generally allows the running image to be renamed but not deleted.
        // First retire it under an unguessable non-executable name. The post-exit
        // worker is optional and has no role in publication or registry changes.
        internal static string Retire(string path, string digest, string id, bool removeRoot)
        {
            string root = Path.GetDirectoryName(path);
            string folder = root;
            try
            {
                string temp = Local(Path.GetTempPath());
                if (Same(Path.GetPathRoot(root), Path.GetPathRoot(temp)) && Directory.Exists(temp)) folder = temp;
            }
            catch (Exception e) when (e is IOException || e is SetupException || e is UnauthorizedAccessException) { }
            string leaf = "mpvnet-kit-" + id;
            string retired = Child(folder, leaf + ".retired");
            Expect(path, digest);
            Expect(retired, null);
            File.Move(path, retired);

            string script = Child(folder, leaf + ".ps1");
            string hash = null;
            bool ready = false;
            try
            {
                using (var input = typeof(ExitCleanup).Assembly.GetManifestResourceStream("MpvNetKit.Retire"))
                using (var file = new FileStream(script, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(file);
                    file.Flush(true);
                    input.Position = 0;
                    hash = PackageBundle.Hash(input);
                }
                string host = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                var info = new ProcessStartInfo(host) {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Environment.SystemDirectory, RedirectStandardOutput = true,
                    Arguments = string.Format(CultureInfo.InvariantCulture,
                        "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"{0}\" -ParentId {1} -Digest {2} -ScriptHash {3}{4}",
                        script, Process.GetCurrentProcess().Id, digest, hash,
                        Same(folder, root) && removeRoot ? " -EmptyParent" : "")
                };
                NoLinks(script);
                using (var locked = File.OpenRead(script))
                {
                    Check(PackageBundle.Hash(locked) == hash, "退出清理文件已改变，未启动清理。");
                    using (var worker = Process.Start(info))
                    {
                        var response = worker.StandardOutput.ReadLineAsync();
                        ready = response.Wait(12000) && response.Result == "Ready";
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                e is System.ComponentModel.Win32Exception || e is InvalidOperationException || e is AggregateException)
            {
                // A restricted device may disallow Windows PowerShell. The application,
                // its registration and cache can still be removed without executing it.
            }
            if (ready) return null;
            try
            {
                if (hash != null && FileHash(script) == hash) File.Delete(script);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return "系统未能安排退出后的临时文件清理。关闭窗口后可手动移除这个文件。\n" + retired;
        }
    }
}
