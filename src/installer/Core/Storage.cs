using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace MpvNetKit.Setup
{
    internal sealed class SetupException : Exception
    {
        internal SetupException(string message, Exception cause = null) : base(message, cause) { }
    }

    // Only files with a verified, local parent are eligible for a transaction.
    internal static class Storage
    {
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal static readonly string Home = CurrentUser.LocalData;
        internal static readonly string DefaultRoot = Path.Combine(Home, @"Programs\mpvnet-kit");
        internal static readonly string Data = Path.Combine(Home, @"mpvnet-kit\standard");
        internal static readonly string RecordPath = Path.Combine(Data, "installation.json");
        internal static readonly string Pending = Path.Combine(Data, "pending.json");
        internal static readonly string Committed = Path.Combine(Data, "committed.json");
        internal static readonly string Saved = Path.Combine(Data, "retained.json");
        internal const string Config = "player/portable_config/";
        internal const string Identity = Config + ".mpvnet-kit-install.json";
        internal const string Maintenance = "mpvnet-kit.exe";
        internal const string Launcher = "KitPlayerLaunch.exe";
        internal const string Player = "player/mpvnet.exe";
        internal const string Core = "player/libmpv-2.dll";
        internal const string Desktop = "@desktop";
        internal const string Menu = "@start";
        internal const string Cache = "@cache/";
        internal static readonly Regex Digest = new Regex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant);
        internal static readonly Regex Id = new Regex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant);
        private static readonly Regex Device = new Regex(
            @"^(?:con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$)(?: *\.|$)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal static void Check(bool ok, string reason)
        {
            if (!ok) throw new SetupException(reason);
        }

        internal static bool Same(string a, string b) { return Names.Equals(a, b); }

        internal static bool Under(string child, string parent)
        {
            return Same(child, parent) || child.StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal static void CheckPart(string part)
        {
            Check(!string.IsNullOrEmpty(part) && part.Length <= 255 && !part.EndsWith(".") &&
                part == part.Trim() && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !Device.IsMatch(part),
                "路径中有无法安全使用的文件名，请选择其他位置。");
        }

        internal static string LocalName(string path)
        {
            Check(!string.IsNullOrEmpty(path) && Regex.IsMatch(path, @"^[A-Za-z]:\\") &&
                path.Length < 258, "请使用较短的本地绝对路径，例如 D:\\Apps\\mpvnet-kit。");
            string input = path.TrimEnd('\\');
            Check(input.Length > 3, "不能直接使用磁盘根目录。");
            foreach (string part in input.Substring(3).Split('\\')) CheckPart(part);
            string full = Path.GetFullPath(input);
            Check(Same(input, full), "请使用完整的本地路径。");
            return full;
        }

        internal static string Local(string path, bool removable = false)
        {
            string full = LocalName(path);
            var drive = new DriveInfo(full.Substring(0, 3)).DriveType;
            Check(drive == DriveType.Fixed || (removable && drive == DriveType.Removable),
                  removable ? "请选择本地磁盘或可移动磁盘上的文件夹。" : "请选择本机固定磁盘上的文件夹。");
            NoLinks(full);
            return full;
        }

        internal static string InstallRoot(string path, bool portable = false)
        {
            string full = Local(path, portable);
            Check(!Regex.IsMatch(full, @"%(?:[0-9*~%]|[dDhHiIlLsSuUvVwW])"),
                  "安装路径包含 Windows 打开命令中的占位符，请换一个文件夹。");
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // The generated per-site browser folder contains a 64-character revision.
            // Leave room for both that folder and the longest transactional sibling.
            Check(full.Length <= 112, "此安装路径太长。请使用不超过 112 个字符的目录。");
            Check(!Under(full, windows) &&
                !Under(full, Path.GetDirectoryName(Data)) && !Under(Data, full) &&
                !Under(full, Environment.SystemDirectory) && !Under(Home, full) &&
                !File.Exists(full), "此位置不能用作安装目录，请选择一个较短的空文件夹。");
            return full;
        }

        internal static string Child(string root, string relative)
        {
            Check(!string.IsNullOrEmpty(relative) && !relative.Contains("\\"),
                "安装记录中的相对路径无效。");
            foreach (string part in relative.Split('/')) CheckPart(part);
            string path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', '\\')));
            Check(Under(path, root) && !Same(path, root) && path.Length < 258,
                "安装文件的路径无效或过长，请选择较短的安装目录。");
            NoLinks(path);
            return path;
        }

        internal static void NoLinks(string path)
        {
            for (string p = path; p != null; p = Path.GetDirectoryName(p))
            {
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new SetupException("为避免改动其他位置，不能使用链接或联接目录。\n" + p);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        internal static void EnsureDirectory(string path)
        {
            NoLinks(path);
            Directory.CreateDirectory(path);
            NoLinks(path);
        }

        internal static void RemoveIfEmpty(string path)
        {
            NoLinks(path);
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path, false);
        }

        internal static string Hex(byte[] digest)
        {
            return BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
        }

        internal static string Hash(byte[] bytes)
        {
            using (var sha = new SHA256Cng()) return Hex(sha.ComputeHash(bytes));
        }

        internal static string FileHash(string path)
        {
            NoLinks(path);
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                                                   131072, FileOptions.SequentialScan))
                using (var sha = new SHA256Cng())
                    return Hex(sha.ComputeHash(stream));
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static string CacheFile(string digest)
        {
            return InstallStore.Standard.Package(digest);
        }

        internal static string Json(object value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.Serialize(value);
        }

        internal static T FromJson<T>(string value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.Deserialize<T>(value);
        }

        // Integrity checks detect damage. They do not authenticate data against its own Windows user.
        public sealed class Envelope
        {
            public string Sha256 { get; set; }
            public string Content { get; set; }
        }

        // JavaScriptSerializer uses reflection and dictionary iteration. Neither order
        // is part of a maintenance decision, whereas the order of actual writes is.
        internal static string Token(object value)
        {
            return Hash(Utf8.GetBytes(Canonical(value)));
        }

        static string Canonical(object value)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            return serializer.Serialize(Order(serializer.DeserializeObject(serializer.Serialize(value))));
        }

        static object Order(object value)
        {
            var fields = value as IDictionary<string, object>;
            if (fields != null)
            {
                var ordered = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var field in fields) ordered.Add(field.Key, Order(field.Value));
                return ordered;
            }
            var items = value as object[];
            return items == null ? value : items.Select(Order).ToArray();
        }

        internal static T Read<T>(string path) where T : class
        {
            NoLinks(path);
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Check(stream.Length > 0 && stream.Length <= 8 * 1024 * 1024, "安装记录长度异常，未做任何更改。");
                    using (var reader = new StreamReader(stream, Utf8))
                    {
                        var wrapper = FromJson<Envelope>(reader.ReadToEnd());
                        Check(wrapper != null && wrapper.Content != null &&
                            Hash(Utf8.GetBytes(wrapper.Content)) == wrapper.Sha256, "安装记录已损坏，请保留现场。");
                        T value = FromJson<T>(wrapper.Content);
                        Check(value != null, "无法读取安装记录，未做任何更改。");
                        return value;
                    }
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (ArgumentException ex) { throw new SetupException("安装记录格式无效，请保留现场。", ex); }
            catch (InvalidOperationException ex) { throw new SetupException("无法识别安装记录，请保留现场。", ex); }
        }

        internal static void Write(string path, object value, bool replace = false)
        {
            string text = Canonical(value);
            byte[] data = Utf8.GetBytes(Json(new Envelope { Sha256 = Hash(Utf8.GetBytes(text)), Content = text }));
            Check(data.Length < 8 * 1024 * 1024, "安装记录过大，请检查所选目录。");
            string dir = Path.GetDirectoryName(path);
            EnsureDirectory(dir);
            string writing = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".new");
            NoLinks(path);
            using (var file = new FileStream(writing, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(data, 0, data.Length);
                file.Flush(true);
            }
            if (replace && File.Exists(path)) File.Replace(writing, path, null);
            else File.Move(writing, path);
        }

        internal static void Expect(string path, string before)
        {
            Check(FileHash(path) == before, "检查后文件已变化，请重新打开安装程序。\n" + path);
        }
    }

    internal sealed class StandardLock : IDisposable
    {
        readonly Mutex mutex;
        internal StandardLock(string configuration = null)
        {
            string name;
            if (configuration == null)
            {
                name = CurrentUser.InstallationMutex;
            }
            else
            {
                // Match Enter-KitMaintenanceMutex in tools/common.psm1 exactly.
                var bytes = Storage.Utf8.GetBytes(configuration.ToLowerInvariant());
                using (var buffer = new MemoryStream())
                using (var writer = new BinaryWriter(buffer))
                {
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                    writer.Flush();
                    name = @"Local\mpvnet-kit-maintenance-" + Storage.Hash(buffer.ToArray());
                }
            }
            mutex = new Mutex(false, name);
            try
            {
                if (!mutex.WaitOne(0))
                {
                    mutex.Dispose();
                    throw new SetupException("另一项安装或维护操作正在进行，请等它完成后重试。");
                }
            }
            catch (AbandonedMutexException) { }
        }
        public void Dispose() { mutex.ReleaseMutex(); mutex.Dispose(); }
    }

    // Hold every existing directory against renames while publishing or restoring files.
    internal sealed class DirectoryGuard : IDisposable
    {
        readonly Dictionary<string, SafeFileHandle> held = new Dictionary<string, SafeFileHandle>(Storage.Names);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr attributes,
                                                       FileMode disposition, uint flags, IntPtr template);

        internal void Hold(string path)
        {
            if (string.IsNullOrEmpty(path) || held.ContainsKey(path)) return;
            Hold(Path.GetDirectoryName(path));
            if (!Directory.Exists(path)) return;
            Storage.NoLinks(path);
            var handle = CreateFile(path, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open,
                                    0x02000000 | 0x00200000, IntPtr.Zero);
            if (handle.IsInvalid) { handle.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error()); }
            held.Add(path, handle);
            Storage.NoLinks(path);
        }

        internal void Prepare(string path)
        {
            Hold(path);
            Storage.EnsureDirectory(path);
            Hold(path);
        }

        public void Dispose()
        {
            foreach (SafeFileHandle handle in held.Values) handle.Dispose();
            held.Clear();
        }
    }
}
