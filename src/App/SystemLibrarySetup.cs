using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ProjectFileTracker.Desktop;

internal static class SystemLibrarySetup
{
    /// <summary>Runs before any other code of the app, so every Windows call of it loads from Windows' folder.</summary>
    [ModuleInitializer]
    internal static void Start() =>
        NativeLibrary.SetDllImportResolver(typeof(SystemLibrarySetup).Assembly, (name, _, _) => SystemLibraries.Load(name));
}
