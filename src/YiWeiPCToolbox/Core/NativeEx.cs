using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace YiWeiPCToolbox.Core;

/// <summary>v1.1 新增的 Win32 互操作：图标提取、回收站删除、TCP/UDP 连接表。</summary>
internal static class NativeEx
{
    // ───────────── 图标 ─────────────
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    public const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_LARGEICON = 0x0;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    // ───────────── 回收站删除 ─────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    /// <summary>把文件或文件夹移到回收站（可在回收站中找回）。返回 0 表示成功。</summary>
    public static int MoveToRecycleBin(IEnumerable<string> paths)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0) return 0;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = string.Join("\0", list) + "\0\0",
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI),
        };
        return SHFileOperation(ref op);
    }

    // ───────────── TCP / UDP 连接表 ─────────────
    public const int AF_INET = 2, AF_INET6 = 23;
    public const int TCP_TABLE_OWNER_PID_ALL = 5;
    public const int UDP_TABLE_OWNER_PID = 1;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPROW_OWNER_PID
    {
        public uint state, localAddr, localPort, remoteAddr, remotePort, owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] localAddr;
        public uint localScopeId, localPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] remoteAddr;
        public uint remoteScopeId, remotePort, state, owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_UDPROW_OWNER_PID
    {
        public uint localAddr, localPort, owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_UDP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] localAddr;
        public uint localScopeId, localPort, owningPid;
    }

    public delegate uint TableQuery(IntPtr buffer, ref int size);

    /// <summary>读取一张 IP Helper 表，按行结构体解析（自动处理缓冲区大小）。</summary>
    public static List<T> ReadTable<T>(TableQuery query) where T : struct
    {
        var list = new List<T>();
        var size = 0;
        query(IntPtr.Zero, ref size); // 返回 ERROR_INSUFFICIENT_BUFFER，同时给出所需大小
        for (var attempt = 0; attempt < 4; attempt++)
        {
            size += 4096;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                var ret = query(buf, ref size);
                if (ret == 122) continue; // 表在两次调用之间变大了，重试
                if (ret != 0) return list;
                var count = Marshal.ReadInt32(buf);
                var rowSize = Marshal.SizeOf<T>();
                var ptr = buf + 4;
                for (var i = 0; i < count; i++)
                {
                    list.Add(Marshal.PtrToStructure<T>(ptr));
                    ptr += rowSize;
                }
                return list;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        return list;
    }

    public static int NetPort(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));
}

/// <summary>从 exe / dll / ico 或文件类型提取图标，转换为 WPF 可用的冻结位图（可跨线程）。</summary>
public static class IconHelper
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>解析 DisplayIcon 形式的 "path,index"。</summary>
    public static ImageSource? FromSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(spec, out var cached)) return cached;
        }
        ImageSource? img = null;
        try
        {
            var s = Environment.ExpandEnvironmentVariables(spec.Trim());
            var index = 0;
            var comma = s.LastIndexOf(',');
            if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out var idx))
            {
                index = idx;
                s = s[..comma];
            }
            s = s.Trim().Trim('"');
            if (File.Exists(s)) img = Extract(s, index) ?? FromShell(s);
        }
        catch
        {
            img = null;
        }
        lock (Cache) Cache[spec] = img;
        return img;
    }

    private static ImageSource? Extract(string file, int index)
    {
        var large = new IntPtr[1];
        if (NativeEx.ExtractIconEx(file, index, large, null, 1) == 0 || large[0] == IntPtr.Zero) return null;
        try { return ToImage(large[0]); }
        finally { NativeEx.DestroyIcon(large[0]); }
    }

    public static ImageSource? FromShell(string path)
    {
        var info = new NativeEx.SHFILEINFO();
        var r = NativeEx.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<NativeEx.SHFILEINFO>(), NativeEx.SHGFI_ICON | NativeEx.SHGFI_LARGEICON);
        if (r == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try { return ToImage(info.hIcon); }
        finally { NativeEx.DestroyIcon(info.hIcon); }
    }

    private static ImageSource ToImage(IntPtr hIcon)
    {
        var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        bmp.Freeze();
        return bmp;
    }
}
