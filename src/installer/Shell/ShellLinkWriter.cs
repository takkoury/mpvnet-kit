using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace MpvNetKit.Setup
{
    // Build only the current instance's expected link. Never ask the Shell
    // to load or resolve an existing, potentially unrelated shortcut.
    internal static class ShellLinkWriter
    {
        internal static byte[] Build(string target, string arguments, string icon, string description)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                const uint noLinkInfo = 0x100, noObjectTracking = 0x40000;
                const uint noPathTracking = 0x100000, noKnownFolderTracking = 0x200000;
                ((IShellLinkDataList)link).SetFlags(noLinkInfo | noObjectTracking | noPathTracking | noKnownFolderTracking);
                SetTarget(link, target);
                link.SetArguments(arguments);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetIconLocation(icon, 0);
                link.SetDescription(description);

                IStream stream = SHCreateMemStream(IntPtr.Zero, 0);
                if (stream == null) throw new OutOfMemoryException();
                try
                {
                    ((IPersistStream)link).Save(stream, true);
                    stream.Stat(out var info, 1);
                    var data = new byte[checked((int)info.cbSize)];
                    stream.Seek(0, 0, IntPtr.Zero);
                    stream.Read(data, data.Length, IntPtr.Zero);
                    return data;
                }
                finally { Marshal.ReleaseComObject(stream); }
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        // SetPath expands %VARIABLE% inside real folder names. Supply an
        // absolute item id instead. File System Bind Data lets the Shell parse
        // a new destination even before the transaction publishes the EXE.
        private static void SetTarget(IShellLinkW link, string path)
        {
            IBindCtx context;
            CreateBindCtx(0, out context);
            try
            {
                context.RegisterObjectParam("File System Bind Data", new FileBindData());
                IntPtr item;
                SHParseDisplayName(path, context, out item, 0, IntPtr.Zero);
                try { link.SetIDList(item); }
                finally { Marshal.FreeCoTaskMem(item); }
            }
            finally { Marshal.ReleaseComObject(context); }
        }

        [DllImport("ole32.dll", ExactSpelling = true, PreserveSig = false)]
        private static extern void CreateBindCtx(uint reserved, out IBindCtx context);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern void SHParseDisplayName(string path, IBindCtx context, out IntPtr item, uint flags, IntPtr attrs);

        [DllImport("shlwapi.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Interface)]
        private static extern IStream SHCreateMemStream(IntPtr buffer, uint size);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("45E2B4AE-B1C3-11D0-B92F-00A0C90312E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkDataList
        {
            void AddDataBlock(IntPtr block);
            void CopyDataBlock(uint signature, out IntPtr block);
            void RemoveDataBlock(uint signature);
            void GetFlags(out uint flags);
            void SetFlags(uint flags);
        }

        [ComImport, Guid("00000109-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPersistStream
        {
            void GetClassID(out Guid id);
            [PreserveSig] int IsDirty();
            void Load(IStream stream);
            void Save(IStream stream, bool clearDirty);
            void GetSizeMax(out long size);
        }

        [ComImport, Guid("01E18D10-4D8B-11D2-855D-006008059367"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileSystemBindData
        {
            void SetFindData(ref FindData value);
            void GetFindData(out FindData value);
        }

        // WIN32_FIND_DATAW. Only the attributes matter for a new file.
        [StructLayout(LayoutKind.Sequential, Size = 592)]
        private struct FindData { public FileAttributes Attributes; }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class FileBindData : IFileSystemBindData
        {
            private FindData data = new FindData { Attributes = FileAttributes.Normal };
            public void SetFindData(ref FindData value) { data = value; }
            public void GetFindData(out FindData value) { value = data; }
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath(IntPtr file, int count, IntPtr data, uint flags);
            void GetIDList(out IntPtr item);
            void SetIDList(IntPtr item);
            void GetDescription(IntPtr text, int count);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory(IntPtr path, int count);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments(IntPtr text, int count);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetHotkey(out ushort key);
            void SetHotkey(ushort key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation(IntPtr path, int count, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr owner, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
