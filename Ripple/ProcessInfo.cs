using System.ComponentModel;
using System.Diagnostics;

namespace Ripple;

internal static class ProcessInfo
{
    /// <summary>Process name without .exe, or null if it has already exited.</summary>
    public static string? Name(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>Full exe path, or null if it has exited or may not be read.</summary>
    public static string? Path(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.MainModule?.FileName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }
}
