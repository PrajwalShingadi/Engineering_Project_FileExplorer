using System.Threading.Tasks;

namespace ProjectFileTracker.Desktop;

/// <summary>Asks the user whether a missing item and a found item are the same.</summary>
public sealed class MatchDialog : Window
{
    private sealed record CandidateRow(long PromptId, string Path, string Size, string Modified, string Reason);

    private readonly Session _session;
    private readonly long _projectId;
    private readonly ComboBox _missing = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox _old = Ui.ReadOnly();
    private readonly DataGrid _candidates = Ui.Table(("Found item", "Path", 0), ("Size", "Size", 80),
        ("Windows last modified", "Modified", 140), ("Why it is suggested", "Reason", 260));

    public MatchDialog(Session session, long projectId)
    {
        _session = session;
        _projectId = projectId;
        Ui.Dress(this);
        Title = "Confirm matches";
        Width = 940;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = Application.Current.MainWindow;

        var panel = new DockPanel { Margin = new Thickness(18) };
        Ui.Dock(panel, Ui.Text("Missing item", true), Dock.Top);
        Ui.Dock(panel, _missing, Dock.Top);
        Ui.Dock(panel, _old, Dock.Top);
        Ui.Dock(panel, Ui.Text("Possible matches (select one)", true), Dock.Top);
        var buttons = Ui.Bar(
            Ui.Button("Same file, link it", Confirm, "Primary"),
            Ui.Button("Not the same, keep Missing", Reject),
            Ui.Button("Decide later", Close));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 8, 0, 0);
        Ui.Dock(panel, buttons, Dock.Bottom);
        panel.Children.Add(Ui.Card(_candidates, 6));
        _old.TextWrapping = TextWrapping.Wrap;
        Content = panel;
        _missing.SelectionChanged += (_, _) => Ui.Try(ShowCandidates);
        Loaded += (_, _) => Ui.Try(LoadMissing);
    }

    private (bool IsFolder, long Id)? Chosen => (_missing.SelectedItem as Choice<(bool, long)>)?.Value;

    /// <summary>Paths are shown from the project folder down, which is short enough to read.</summary>
    private string Short(string path) => Path.GetRelativePath(_session.Tracker.Projects.Get(_projectId).RootPath, path);

    private void LoadMissing()
    {
        var pending = _session.Tracker.Matches.Pending(_projectId);
        if (pending.Count == 0) { Close(); return; }
        _missing.Items.Clear();
        foreach (var g in pending.GroupBy(p => (p.IsFolder, p.MissingId)))
        {
            var path = g.Key.IsFolder ? _session.Tracker.Files.Folder(g.Key.MissingId).CurrentPath
                : _session.Tracker.Files.File(g.Key.MissingId).CurrentPath;
            _missing.Items.Add(new Choice<(bool, long)>((g.Key.IsFolder, g.Key.MissingId), (g.Key.IsFolder ? "Folder: " : "File: ") + Short(path)));
        }
        _missing.SelectedIndex = 0;
    }

    private void ShowCandidates()
    {
        if (Chosen is not { } chosen) { _candidates.ItemsSource = null; _old.Text = ""; return; }
        if (chosen.IsFolder)
        {
            var f = _session.Tracker.Files.Folder(chosen.Id);
            _old.Text = $"Old path: {f.CurrentPath}\nWindows created: {Time.Show(f.WindowsCreatedUtc)}";
        }
        else
        {
            var f = _session.Tracker.Files.File(chosen.Id);
            _old.Text = $"Old path: {f.CurrentPath}\nLast seen: {Time.Show(f.LastSeenAt)}\nSize: {Ui.Size(f.SizeBytes)}\n" +
                        $"Windows last modified: {Time.Show(f.WindowsModifiedUtc)}";
        }
        var rows = _session.Tracker.Matches.Pending(_projectId)
            .Where(p => p.IsFolder == chosen.IsFolder && p.MissingId == chosen.Id)
            .Select(p =>
            {
                var info = new FileInfo(p.CandidatePath);
                var isFile = info.Exists;
                var there = isFile || Directory.Exists(p.CandidatePath);
                return new CandidateRow(p.Id, Short(p.CandidatePath), isFile ? Ui.Size(info.Length) : "",
                    there ? Time.Show(File.GetLastWriteTimeUtc(p.CandidatePath)) : "not found", p.Reason);
            }).ToList();
        _candidates.ItemsSource = rows;
        _candidates.SelectedIndex = rows.Count == 1 ? 0 : -1;
    }

    private void Confirm()
    {
        if (_candidates.SelectedItem is not CandidateRow row) { Ui.Info("Select the item that is the same one."); return; }
        Answer(() =>
        {
            try { _session.Tracker.Matches.Confirm(row.PromptId); }
            catch
            {
                _session.Tracker.Scans.Scan(_projectId, false); // bring the list up to date before showing the message
                throw;
            }
        });
    }

    private void Reject()
    {
        if (Chosen is not { } chosen) return;
        Answer(() => _session.Tracker.Matches.Reject(_projectId, chosen.IsFolder, chosen.Id));
    }

    /// <summary>An answer is followed by a check of the files, which can take a while, so both run in the background.</summary>
    private async void Answer(Action work)
    {
        IsEnabled = false;
        Title = "Confirm matches (checking files…)";
        Exception? problem = null;
        try { await Task.Run(work); }
        catch (Exception e) { problem = e; }
        IsEnabled = true;
        Title = "Confirm matches";
        Ui.Try(() =>
        {
            _session.Refresh();
            if (IsVisible) LoadMissing();
        });
        if (problem is not null and not OperationCanceledException) Ui.Error(problem);
    }
}
