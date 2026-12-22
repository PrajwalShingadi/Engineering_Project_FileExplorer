using System.Runtime.InteropServices;

namespace ProjectFileTracker.Core;

/// <summary>
/// Windows' own libraries are loaded by their full path in Windows' folder, so a file of the same name placed
/// beside the app is not picked up instead.
/// </summary>
public static class SystemLibraries
{
    /// <summary>Zero when this is not Windows or Windows has no such library: it is then loaded the usual way.</summary>
    public static IntPtr Load(string name)
    {
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero;
        var file = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(file) ? NativeLibrary.Load(file) : IntPtr.Zero;
    }
}
