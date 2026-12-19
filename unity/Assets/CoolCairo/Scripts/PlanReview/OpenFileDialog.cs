using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CoolCairo
{
    // The Windows "Open" window. Null when cancelled, and on other systems.
    public static class OpenFileDialog
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int size;
            public IntPtr owner, instance;
            public string filter;
            public IntPtr customFilter;
            public int customFilterSize, filterIndex;
            public IntPtr file;
            public int fileSize;
            public IntPtr fileTitle;
            public int fileTitleSize;
            public string initialDir, title;
            public int flags;
            public short fileOffset, fileExtension;
            public string defaultExtension;
            public IntPtr customData, hook;
            public string template;
            public IntPtr reserved;
            public int reservedInt, flagsEx;
        }

        const int Explorer = 0x80000, FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 0x8, HideReadOnly = 0x4, MaxPath = 4096;

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
        static extern bool GetOpenFileName(ref OpenFileName o);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

        // filter: pairs of "what it says" and "*.a;*.b", each followed by \0.
        public static string Ask(string title, string filter, string folder)
        {
            var buffer = Marshal.AllocHGlobal(MaxPath * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                var o = new OpenFileName
                {
                    owner = GetActiveWindow(), filter = filter + "\0", file = buffer, fileSize = MaxPath, title = title,
                    initialDir = Directory.Exists(folder) ? Path.GetFullPath(folder) : null,
                    flags = Explorer | FileMustExist | PathMustExist | NoChangeDir | HideReadOnly,
                };
                o.size = Marshal.SizeOf(o);
                return GetOpenFileName(ref o) ? Marshal.PtrToStringUni(buffer) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
#else
        public static string Ask(string title, string filter, string folder) => null;
#endif
    }
}
