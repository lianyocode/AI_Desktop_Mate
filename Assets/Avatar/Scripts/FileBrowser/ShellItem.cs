#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
#define WDS_WINDOWS
#endif

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A Windows Shell item (file, folder, drive, or virtual folder such as the Recycle Bin),
    /// accessed through P/Invoke and COM interop. On other platforms every call returns nothing.
    /// </summary>
    public sealed class ShellItem
    {
        public static readonly Guid FolderDocuments = new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
        public static readonly Guid FolderRecycleBin = new Guid("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
        /// <summary>"Applications": every app in the Start menu's All apps list (desktop and Store apps).</summary>
        public static readonly Guid FolderApps = new Guid("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
        const string ComputerFolderParsingName = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

#if WDS_WINDOWS
        public static bool IsSupported => true;

        readonly Native.IShellItem item;
        string name, parsing, editing, fsPath;
        bool fsPathRead, attrsRead;
        uint attrs;

        ShellItem(Native.IShellItem item) { this.item = item; }

        // ------------------------------------------------------------ creation

        public static ShellItem FromKnownFolder(Guid folderId)
        {
            Native.EnsureCom();
            var iid = typeof(Native.IShellItem).GUID;
            int hr = Native.SHGetKnownFolderItem(ref folderId, 0, IntPtr.Zero, ref iid, out var si);
            return hr == 0 && si != null ? new ShellItem(si) : null;
        }

        public static ShellItem FromPath(string path)
        {
            Native.EnsureCom();
            var iid = typeof(Native.IShellItem).GUID;
            int hr = Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var si);
            return hr == 0 && si != null ? new ShellItem(si) : null;
        }

        // ------------------------------------------------------------ properties

        /// <summary>Name as Explorer shows it (e.g. "Local Disk (C:)", "Documents").</summary>
        public string Name => name ?? (name = DisplayName(Native.SIGDN_NORMALDISPLAY) ?? "");

        /// <summary>Unique parsing path (a file path, or "::{CLSID}" for virtual folders).</summary>
        public string ParsingPath => parsing ?? (parsing = DisplayName(Native.SIGDN_DESKTOPABSOLUTEPARSING) ?? Name);

        /// <summary>Path as shown in Explorer's address bar.</summary>
        public string EditingPath => editing ?? (editing = DisplayName(Native.SIGDN_DESKTOPABSOLUTEEDITING) ?? Name);

        /// <summary>Real file-system path, or null for virtual items.</summary>
        public string FileSystemPath
        {
            get
            {
                if (!fsPathRead) { fsPath = DisplayName(Native.SIGDN_FILESYSPATH); fsPathRead = true; }
                return fsPath;
            }
        }

        /// <summary>True for folders you can browse into (zip files count as files).</summary>
        public bool IsFolder
        {
            get
            {
                ReadAttributes();
                return (attrs & Native.SFGAO_FOLDER) != 0 && (attrs & Native.SFGAO_STREAM) == 0;
            }
        }

        public bool IsComputerFolder => string.Equals(ParsingPath, ComputerFolderParsingName, StringComparison.OrdinalIgnoreCase);

        void ReadAttributes()
        {
            if (attrsRead) return;
            attrsRead = true;
            item.GetAttributes(Native.SFGAO_FOLDER | Native.SFGAO_STREAM, out attrs); // S_FALSE still fills attrs
        }

        string DisplayName(uint sigdn)
        {
            if (item.GetDisplayName(sigdn, out IntPtr ptr) != 0 || ptr == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(ptr); }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }

        // ------------------------------------------------------------ navigation

        public ShellItem GetParent()
        {
            return item.GetParent(out var parent) == 0 && parent != null ? new ShellItem(parent) : null;
        }

        /// <summary>Lists the folder's contents (as Explorer shows them; hidden items excluded).
        /// Returns null and an error message if the folder can't be opened.</summary>
        public List<ShellItem> GetChildren(int max, out string error)
        {
            error = null;
            var result = new List<ShellItem>();
            var bhid = Native.BHID_EnumItems;
            var iid = typeof(Native.IEnumShellItems).GUID;
            int hr = item.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out object enumObj);
            if (hr != 0 || !(enumObj is Native.IEnumShellItems en))
            {
                error = hr == unchecked((int)0x80070005) ? "Access denied." : "Can't open this folder (0x" + hr.ToString("X8") + ").";
                return null;
            }
            try
            {
                while (result.Count < max && en.Next(1, out var child, out uint fetched) == 0 && fetched == 1 && child != null)
                    result.Add(new ShellItem(child));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[File Browser] Enumeration stopped early: " + e.Message);
            }
            finally
            {
                Marshal.ReleaseComObject(en);
            }
            return result;
        }

        // ------------------------------------------------------------ icons and thumbnails

        /// <summary>The item's real thumbnail (images, videos, documents) or its shell icon, as a texture.</summary>
        public Texture2D GetImage(int size)
        {
            if (!(item is Native.IShellItemImageFactory factory)) return null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                int hr = factory.GetImage(new Native.SIZE { cx = size, cy = size }, Native.SIIGBF_RESIZETOFIT, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                return Native.HBitmapToTexture(hbm);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[File Browser] Couldn't get image for " + Name + ": " + e.Message);
                return null;
            }
            finally
            {
                if (hbm != IntPtr.Zero) Native.DeleteObject(hbm);
            }
        }

        // ------------------------------------------------------------ opening

        /// <summary>Opens the item in its default Windows app (same as double-clicking it in Explorer).</summary>
        public void Open()
        {
            string target = FileSystemPath ?? ParsingPath;
            IntPtr result = Native.ShellExecuteW(IntPtr.Zero, "open", target, null, null, Native.SW_SHOWNORMAL);
            if (result.ToInt64() <= 32)
                Debug.LogWarning("[File Browser] Windows couldn't open " + target + " (code " + result.ToInt64() + ").");
        }

        /// <summary>Starts the item the way the Start menu does. Works for Store apps and other virtual
        /// items too (it invokes the item's own ID list). Returns false if Windows refused.</summary>
        public bool Launch()
        {
            IntPtr pidl = IntPtr.Zero;
            try
            {
                if (Native.SHGetIDListFromObject(item, out pidl) != 0 || pidl == IntPtr.Zero)
                {
                    Open();
                    return true;
                }
                var info = new Native.SHELLEXECUTEINFO
                {
                    cbSize = Marshal.SizeOf(typeof(Native.SHELLEXECUTEINFO)),
                    fMask = Native.SEE_MASK_INVOKEIDLIST,
                    lpIDList = pidl,
                    nShow = Native.SW_SHOWNORMAL
                };
                if (Native.ShellExecuteExW(ref info)) return true;
                Debug.LogWarning("[Start] Windows couldn't start " + Name + " (error " + Marshal.GetLastWin32Error() + ").");
                return false;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Start] Couldn't start " + Name + ": " + e.Message);
                return false;
            }
            finally
            {
                if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            }
        }

        // ============================================================ native declarations

        static class Native
        {
            public const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct SHELLEXECUTEINFO
            {
                public int cbSize;
                public uint fMask;
                public IntPtr hwnd;
                [MarshalAs(UnmanagedType.LPWStr)] public string lpVerb;
                [MarshalAs(UnmanagedType.LPWStr)] public string lpFile;
                [MarshalAs(UnmanagedType.LPWStr)] public string lpParameters;
                [MarshalAs(UnmanagedType.LPWStr)] public string lpDirectory;
                public int nShow;
                public IntPtr hInstApp;
                public IntPtr lpIDList;
                [MarshalAs(UnmanagedType.LPWStr)] public string lpClass;
                public IntPtr hkeyClass;
                public uint dwHotKey;
                public IntPtr hIconOrMonitor;
                public IntPtr hProcess;
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO info);

            [DllImport("shell32.dll", PreserveSig = true)]
            public static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object punk, out IntPtr ppidl);

            public const uint SIGDN_NORMALDISPLAY = 0x00000000;
            public const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
            public const uint SIGDN_DESKTOPABSOLUTEEDITING = 0x8004C000;
            public const uint SIGDN_FILESYSPATH = 0x80058000;

            public const uint SFGAO_FOLDER = 0x20000000;
            public const uint SFGAO_STREAM = 0x00400000;

            public const uint SIIGBF_RESIZETOFIT = 0x00;
            public const int SW_SHOWNORMAL = 1;

            public static readonly Guid BHID_EnumItems = new Guid("94F60519-2850-4924-AA5A-D15E84868039");

            [StructLayout(LayoutKind.Sequential)]
            public struct SIZE { public int cx, cy; }

            [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IShellItem
            {
                [PreserveSig] int BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
                [PreserveSig] int GetParent(out IShellItem ppsi);
                [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
                [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
                [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
            }

            [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IEnumShellItems
            {
                [PreserveSig] int Next(uint celt, out IShellItem rgelt, out uint pceltFetched);
                [PreserveSig] int Skip(uint celt);
                [PreserveSig] int Reset();
                [PreserveSig] int Clone(out IEnumShellItems ppenum);
            }

            [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IShellItemImageFactory
            {
                [PreserveSig] int GetImage(SIZE size, uint flags, out IntPtr phbm);
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
            public static extern int SHGetKnownFolderItem([In] ref Guid rfid, uint dwFlags, IntPtr hToken, [In] ref Guid riid, out IShellItem ppv);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
            public static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [In] ref Guid riid, out IShellItem ppv);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr ShellExecuteW(IntPtr hwnd, string lpOperation, string lpFile, string lpParameters, string lpDirectory, int nShowCmd);

            [DllImport("ole32.dll")]
            static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

            static bool comReady;

            // Unity's main thread normally has COM initialised already; this is a harmless safety net.
            public static void EnsureCom()
            {
                if (comReady) return;
                comReady = true;
                CoInitializeEx(IntPtr.Zero, 0x2 /* COINIT_APARTMENTTHREADED */);
            }

            // ---- HBITMAP -> Texture2D

            [StructLayout(LayoutKind.Sequential)]
            struct BITMAP
            {
                public int bmType, bmWidth, bmHeight, bmWidthBytes;
                public ushort bmPlanes, bmBitsPixel;
                public IntPtr bmBits;
            }

            [StructLayout(LayoutKind.Sequential)]
            struct BITMAPINFOHEADER
            {
                public uint biSize;
                public int biWidth, biHeight;
                public ushort biPlanes, biBitCount;
                public uint biCompression, biSizeImage;
                public int biXPelsPerMeter, biYPelsPerMeter;
                public uint biClrUsed, biClrImportant;
            }

            [StructLayout(LayoutKind.Sequential)]
            struct BITMAPINFO
            {
                public BITMAPINFOHEADER bmiHeader;
                public uint bmiColors0, bmiColors1, bmiColors2, bmiColors3; // room for colour masks
            }

            [DllImport("gdi32.dll")] static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);
            [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);
            [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
            [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
            [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

            public static Texture2D HBitmapToTexture(IntPtr hbm)
            {
                if (GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out BITMAP bm) == 0) return null;
                int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
                if (w <= 0 || h <= 0) return null;

                var info = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                        biWidth = w,
                        biHeight = h, // positive = bottom-up rows, the same order Unity textures use
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0 // BI_RGB
                    }
                };
                var bgra = new byte[w * h * 4];
                IntPtr dc = GetDC(IntPtr.Zero);
                int lines;
                try { lines = GetDIBits(dc, hbm, 0, (uint)h, bgra, ref info, 0 /* DIB_RGB_COLORS */); }
                finally { ReleaseDC(IntPtr.Zero, dc); }
                if (lines == 0) return null;

                // Shell bitmaps are premultiplied BGRA; thumbnails of opaque images may have alpha 0 everywhere.
                bool hasAlpha = false;
                for (int i = 3; i < bgra.Length; i += 4) { if (bgra[i] != 0) { hasAlpha = true; break; } }

                var pixels = new Color32[w * h];
                for (int p = 0, i = 0; p < pixels.Length; p++, i += 4)
                {
                    byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = hasAlpha ? bgra[i + 3] : (byte)255;
                    if (hasAlpha && a > 0 && a < 255)
                    {
                        r = (byte)Math.Min(255, r * 255 / a);
                        g = (byte)Math.Min(255, g * 255 / a);
                        b = (byte)Math.Min(255, b * 255 / a);
                    }
                    pixels[p] = new Color32(r, g, b, a);
                }

                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4
                };
                tex.SetPixels32(pixels);
                tex.Apply(true, true);
                return tex;
            }
        }

#else
        // ---------------------------------------------------------------- other platforms
        public static bool IsSupported => false;
        ShellItem() { }
        public static ShellItem FromKnownFolder(Guid folderId) => null;
        public static ShellItem FromPath(string path) => null;
        public string Name => "";
        public string ParsingPath => "";
        public string EditingPath => "";
        public string FileSystemPath => null;
        public bool IsFolder => false;
        public bool IsComputerFolder => false;
        public ShellItem GetParent() => null;
        public List<ShellItem> GetChildren(int max, out string error) { error = "File browsing is only available on Windows."; return null; }
        public Texture2D GetImage(int size) => null;
        public void Open() { }
        public bool Launch() => false;
#endif
    }
}
