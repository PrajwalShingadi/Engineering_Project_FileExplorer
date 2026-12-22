using System.Globalization;

namespace ProjectFileTracker.Core;

/// <summary>
/// A small text file beside the database that says what went wrong, so a problem can be looked into later.
/// It stays on this PC. Writing it never fails the app.
/// </summary>
public static class ErrorLog
{
    public const string FileName = "errors.log";
    public const string OldFileName = "errors.old.log";
    private const long Limit = 512 * 1024;
    private static readonly object Gate = new();
    private static string? _folder;
    private static string _last = "";

    /// <summary>Where the log goes. Until this is called, nothing is written.</summary>
    public static void Start(string? folder)
    {
        lock (Gate) (_folder, _last) = (folder, "");
    }

    public static void Write(string doing, Exception e)
    {
        lock (Gate)
        {
            var what = $"{doing}: {e}";
            // The same failure, tried again and again, is written once.
            if (_folder is null || what == _last) return;
            try
            {
                Directory.CreateDirectory(_folder);
                var file = Path.Combine(_folder, FileName);
                if (File.Exists(file) && new FileInfo(file).Length > Limit) File.Move(file, Path.Combine(_folder, OldFileName), true);
                var version = typeof(ErrorLog).Assembly.GetName().Version?.ToString(2);
                var when = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                File.AppendAllText(file, $"{when}  version {version}  {what}{Environment.NewLine}{Environment.NewLine}");
                _last = what;
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException) { }
        }
    }
}
