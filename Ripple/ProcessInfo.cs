using System.ComponentModel;
using System.Diagnostics;
using System.IO;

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

    /// <summary>Path of any running process with this name.</summary>
    public static string? PathOf(string name)
    {
        string? path = null;
        foreach (var process in Process.GetProcessesByName(name))
        {
            path ??= Path(process.Id);
            process.Dispose();
        }
        return path;
    }

    /// <summary>The program's own name for itself, such as "Google Chrome", or null.</summary>
    public static string? Description(string path)
    {
        string? text = File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
