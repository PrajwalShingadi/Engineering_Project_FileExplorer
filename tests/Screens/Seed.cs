using System;
using System.IO;
using ProjectFileTracker.Core;

/// <summary>
/// Puts a project like a real one into the app's own data, for timing how the built app starts and closes.
/// Only for a test machine: it uses the place where the app really keeps its data.
/// </summary>
internal static class Seed
{
    public static void Run(string work)
    {
        // It replaces the app's data, so never on anyone's own PC.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("Seed runs only on the build server.");
        var data = Path.GetDirectoryName(Tracker.DefaultDatabaseFile)!;
        if (Directory.Exists(data)) Directory.Delete(data, true);
        var root = Path.Combine(work, "Large project");
        if (!Directory.Exists(root))
        {
            for (var d = 0; d < 40; d++)
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, "Area " + d, "Drawings")).FullName;
                for (var f = 0; f < 100; f++) File.WriteAllText(Path.Combine(folder, $"Document {f}.pdf"), $"{d} {f}");
            }
            // Large files with real contents: their fingerprints are read in the background after the app starts.
            var random = new Random(1);
            var block = new byte[1 << 20];
            for (var i = 0; i < 4; i++)
            {
                using var big = File.Create(Path.Combine(root, $"Backup {i}.zip"));
                for (var mb = 0; mb < 700; mb++)
                {
                    random.NextBytes(block);
                    big.Write(block);
                }
            }
        }
        using var tracker = new Tracker(Tracker.DefaultDatabaseFile);
        var project = tracker.Projects.AddExisting("Large project", root);
        tracker.Scans.Scan(project.Id, false);
        tracker.Scans.CancelAndWait();
    }
}
