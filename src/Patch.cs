using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

/// 差异补丁：使用 Windows 自带的 msdelta。补丁内含目标文件的校验值，来源不符或内容损坏时应用会失败。
public static unsafe class Patch
{
    [StructLayout(LayoutKind.Sequential)] struct In { public byte* Start; public IntPtr Size; public int Editable; }
    [StructLayout(LayoutKind.Sequential)] struct Out { public byte* Start; public IntPtr Size; }
    [DllImport("msdelta.dll", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool ApplyDeltaB(long flags, In source, In delta, out Out target);
    [DllImport("msdelta.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool DeltaFree(byte* p);
    static byte[] Take(Out o) { try { long n = (long)o.Size; if (n <= 0 || n > 64 << 20) throw new InvalidOperationException("补丁内容异常"); var b = new byte[n]; Marshal.Copy((IntPtr)o.Start, b, 0, (int)n); return b; } finally { DeltaFree(o.Start); } }
    public static byte[] Apply(byte[] old, byte[] delta)
    {
        fixed (byte* a = old) fixed (byte* d = delta) { Out o; if (!ApplyDeltaB(0, new In { Start = a, Size = (IntPtr)old.Length }, new In { Start = d, Size = (IntPtr)delta.Length }, out o)) throw new Win32Exception(); return Take(o); }
    }
#if CLI
    [DllImport("msdelta.dll", SetLastError = true)] static extern bool CreateDeltaB(long types, long set, long reset, In source, In target, In so, In to, In go, IntPtr time, uint hash, out Out delta);
    public static byte[] Create(byte[] old, byte[] now, long types)
    {
        fixed (byte* a = old) fixed (byte* b = now) { var none = new In(); Out o; if (!CreateDeltaB(types, 0, 0, new In { Start = a, Size = (IntPtr)old.Length }, new In { Start = b, Size = (IntPtr)now.Length }, none, none, none, IntPtr.Zero, 0x8003, out o)) throw new Win32Exception(); return Take(o); }
    }
#endif
}
