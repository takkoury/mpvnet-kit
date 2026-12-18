using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace MpvNetKit.Setup
{
    // .NET Framework's WPF has an OpenFileDialog but no folder counterpart.
    // Use the same system Common Item Dialog as the playlist input helper.
    static class SetupPicker
    {
        [DllImport("shell32.dll", ExactSpelling = true)]
        static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);

        static string PackageFolder()
        {
            var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr path = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(ref downloads, 0, IntPtr.Zero, out path) == 0)
                {
                    string folder = Marshal.PtrToStringUni(path);
                    if (Directory.Exists(folder)) return folder;
                }
            }
            finally { Marshal.FreeCoTaskMem(path); }
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        internal static string Player(Window owner, string directory)
        {
            var dialog = new OpenFileDialog {
                Title = "选择已有的 mpv.net 播放器",
                InitialDirectory = directory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Filter = "mpv.net 播放器 (mpvnet.exe)|mpvnet.exe",
                CheckFileExists = true, Multiselect = false, RestoreDirectory = true
            };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }

        internal static string Package(Window owner)
        {
            var dialog = new OpenFileDialog {
                Title = "选择匹配的离线安装包", InitialDirectory = PackageFolder(),
                Filter = "mpvnet-kit 安装包 (*.exe)|*.exe",
                CheckFileExists = true, Multiselect = false, RestoreDirectory = true
            };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem folder);
            void SetFolder(IShellItem folder);
            void GetFolder(out IShellItem folder);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint format, out IntPtr name);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        // Walk down from the drive root so a link is never used as the starting
        // folder, even when only an ancestor of the typed location is a link.
        internal static string ExistingFolder(string value, bool portable = false)
        {
            string path = (value ?? "").Trim().Replace('/', '\\');
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\') return null;
            string folder = null;
            try
            {
                path = Path.GetFullPath(path);
                string root = Path.GetPathRoot(path);
                var drive = new DriveInfo(root).DriveType;
                if (drive != DriveType.Fixed && !(portable && drive == DriveType.Removable)) return null;
                if (!Directory.Exists(root)) return null;
                folder = root;
                foreach (string part in path.Substring(root.Length).Split('\\'))
                {
                    if (part.Length == 0) break;
                    string next = Path.Combine(folder, part);
                    var attributes = File.GetAttributes(next);
                    if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) !=
                        FileAttributes.Directory) break;
                    folder = next;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException ||
                e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                // Invalid input or a non-existent child. The editable field is
                // left untouched until the user confirms a folder.
            }
            return folder;
        }

        internal static string Folder(Window owner, string current, bool portable = false)
        {
            var type = Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), true);
            var dialog = (IFileDialog)Activator.CreateInstance(type);
            IShellItem initial = null, result = null;
            IntPtr name = IntPtr.Zero;
            try
            {
                const uint pickFolders = 0x20, fileSystem = 0x40, pathMustExist = 0x800, noChangeDir = 0x8;
                uint flags;
                dialog.GetOptions(out flags);
                dialog.SetOptions(flags | pickFolders | fileSystem | pathMustExist | noChangeDir);
                dialog.SetTitle(portable ? "选择空文件夹或已有便携版目录" : "选择安装位置");
                dialog.SetOkButtonLabel(portable ? "选择文件夹" : "选择空文件夹");
                string start = ExistingFolder(current, portable) ??
                    ExistingFolder(Environment.GetFolderPath(portable ? Environment.SpecialFolder.UserProfile :
                        Environment.SpecialFolder.LocalApplicationData));
                if (start != null)
                {
                    Guid iid = typeof(IShellItem).GUID;
                    SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out initial);
                    dialog.SetFolder(initial);
                }
                int code = dialog.Show(new WindowInteropHelper(owner).Handle);
                if (code == unchecked((int)0x800704C7)) return null; // ERROR_CANCELLED
                Marshal.ThrowExceptionForHR(code);
                dialog.GetResult(out result);
                result.GetDisplayName(0x80058000, out name); // SIGDN_FILESYSPATH
                return Marshal.PtrToStringUni(name);
            }
            finally
            {
                if (name != IntPtr.Zero) Marshal.FreeCoTaskMem(name);
                if (result != null) Marshal.FinalReleaseComObject(result);
                if (initial != null) Marshal.FinalReleaseComObject(initial);
                Marshal.FinalReleaseComObject(dialog);
            }
        }
    }
}
