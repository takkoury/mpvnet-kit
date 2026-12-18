using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace MpvNetKit.Setup
{
    // --extract writes only to a new tree. Never merge or recursively clean up a destination.
    internal static class PackageExtraction
    {
        private sealed class Manifest
        {
            public int schema { get; set; }
            public string version { get; set; }
            public FileEntry[] files { get; set; }
        }
        private sealed class FileEntry
        {
            public string path { get; set; }
            public string sha256 { get; set; }
        }

        private static readonly Regex Device = new Regex(
            @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$|(?:COM|LPT)[1-9¹²³]) *(\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

        private static void CheckName(string part)
        {
            if (part.Length == 0 || part.IndexOfAny(Invalid) >= 0 || part.EndsWith(".", StringComparison.Ordinal) ||
                part.EndsWith(" ", StringComparison.Ordinal) || Device.IsMatch(part))
                throw new InvalidDataException("路径中含有无效的 Windows 文件名：" + part);
        }

        // The full ZIP is already pinned and hashed. Check all names before any extraction.
        internal static Dictionary<string, string> Validate(ZipArchive archive, string version, string expectedManifest)
        {
            var entry = archive.GetEntry("manifest.json");
            if (entry == null || entry.Length > 2 * 1024 * 1024 || archive.GetEntry("Install.cmd") == null ||
                archive.GetEntry("tools/portable-release.json") == null)
                throw new InvalidDataException("离线安装包不完整。");
            string digest;
            using (var input = entry.Open()) digest = PackageBundle.Hash(input);
            if (expectedManifest != null && digest != expectedManifest)
                throw new InvalidDataException("安装清单校验失败。");

            Manifest manifest;
            using (var reader = new StreamReader(entry.Open(), new UTF8Encoding(false, true)))
                manifest = new JavaScriptSerializer().Deserialize<Manifest>(reader.ReadToEnd());
            if (manifest == null || manifest.schema != 1 || manifest.version != version ||
                manifest.files == null || manifest.files.Length + 1 != archive.Entries.Count)
                throw new InvalidDataException("安装清单版本或文件数量不一致。");
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["manifest.json"] = digest
            };
            foreach (var file in manifest.files)
            {
                if (file == null || string.IsNullOrEmpty(file.path) || hashes.ContainsKey(file.path) ||
                    !Regex.IsMatch(file.sha256 ?? "", @"\A[0-9a-f]{64}\z"))
                    throw new InvalidDataException("安装清单包含无效或重复的文件记录。");
                hashes.Add(file.path, file.sha256);
            }

            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in archive.Entries)
            {
                string name = item.FullName;
                int unixType = (item.ExternalAttributes >> 16) & 0xf000;
                if ((item.ExternalAttributes & 0x410) != 0 || (unixType != 0 && unixType != 0x8000) ||
                    !hashes.ContainsKey(name) || !files.Add(name) || folders.ContainsKey(name))
                    throw new InvalidDataException("安装包包含非常规文件或路径冲突：" + name);

                string parent = "";
                string[] parts = name.Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    CheckName(parts[i]);
                    if (i == parts.Length - 1) break;
                    parent = i == 0 ? parts[i] : parent + "/" + parts[i];
                    if (files.Contains(parent) || (folders.TryGetValue(parent, out string previous) && previous != parent))
                        throw new InvalidDataException("安装包目录名冲突：" + parent);
                    folders[parent] = parent;
                }
            }
            return hashes;
        }

        internal static void Extract(ZipArchive archive, Dictionary<string, string> checksums, string destination)
        {
            string root = (destination ?? "").Replace('/', '\\').TrimEnd('\\');
            if (!Regex.IsMatch(root, @"^[A-Za-z]:\\[^\\]"))
                throw new ArgumentException("请选择尚不存在的本地绝对目录。");
            foreach (string part in root.Substring(3).Split('\\')) CheckName(part);
            root = Path.GetFullPath(root);
            var locks = new Dictionary<string, SafeFileHandle>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var parents = new Stack<string>();
                for (var dir = Directory.GetParent(root); dir != null; dir = dir.Parent)
                    parents.Push(dir.FullName);
                foreach (string parent in parents) locks.Add(parent, LockDirectory(parent));
                locks.Add(root, CreateNewDirectory(root));
                foreach (var item in archive.Entries)
                {
                    var parts = item.FullName.Split('/');
                    string dir = root;
                    for (int i = 0; i < parts.Length - 1; i++)
                    {
                        dir = Path.Combine(dir, parts[i]);
                        if (!locks.ContainsKey(dir)) locks.Add(dir, CreateNewDirectory(dir));
                    }
                    string path = Path.Combine(dir, parts[parts.Length - 1]);
                    using (var input = item.Open())
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    {
                        input.CopyTo(output);
                        output.Position = 0;
                        if (output.Length != item.Length || PackageBundle.Hash(output) != checksums[item.FullName])
                            throw new InvalidDataException("解包文件校验失败：" + item.FullName);
                    }
                }
            }
            finally { foreach (var handle in locks.Values) handle.Dispose(); }
        }

        private static SafeFileHandle CreateNewDirectory(string path)
        {
            if (!CreateDirectory(path, IntPtr.Zero))
                throw new IOException("无法新建解包目录，请另选尚不存在的位置：" + path, new Win32Exception());
            return LockDirectory(path);
        }

        private static SafeFileHandle LockDirectory(string path)
        {
            // List access and no delete sharing keep all existing ancestors in place.
            const uint ListDirectory = 1, OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
            var handle = CreateFile(path, ListDirectory, FileShare.ReadWrite, IntPtr.Zero, OpenExisting,
                                    BackupSemantics | OpenReparsePoint, IntPtr.Zero);
            try
            {
                if (handle.IsInvalid || !GetFileInformationByHandle(handle, out EntryInfo info))
                    throw new IOException("不能访问解包目录，请检查上级目录是否存在：" + path, new Win32Exception());
                if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException("解包位置不能包含文件链接、目录链接或联接点：" + path);
                return handle;
            }
            catch { handle.Dispose(); throw; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EntryInfo
        {
            public FileAttributes Attributes;
            public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr security);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
            uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out EntryInfo info);
    }
}
