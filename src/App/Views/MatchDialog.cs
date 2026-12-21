using System.Threading.Tasks;

namespace ProjectFileTracker.Desktop;

/// <summary>Asks the user whether a missing item and a found item are the same.</summary>
public sealed class MatchDialog : Window
{
    private sealed record CandidateRow(long PromptId, string Path, string Size, string Modified, string Reason);

    private readonly Session _session;
    private readonly long _projectId;
    private readonly ComboBox _missing = DialogFrame.Tall(new ComboBox { Margin = new Thickness(0, 0, 0, 12) });
    private readonly Grid _old = new() { Margin = new Thickness(0, 0, 0, 16) };
    private readonly ContentControl _waiting = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DataGrid _candidates = Ui.EmptyTable();

    public MatchDialog(Session session, long projectId)
    {
        _session = session;
        _projectId = projectId;
        Ui.Dress(this);
        Title = "Confirm matches";
        Width = DialogFrame.Outer(940);
        Height = DialogFrame.Outer(520);
        MinWidth = 560;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = Application.Current.MainWindow;

        // Paths are mono, so that they line up and read as paths.
        var mono = new Style(typeof(TextBlock), Ui.Look("CellText"))
        {
            Setters = { new Setter(TextBlock.FontFamilyProperty, Ui.Font("MonoFont")), new Setter(TextBlock.FontSizeProperty, 12.0) }
        };
        var monoMuted = new Style(typeof(TextBlock), Ui.Look("CellMuted"))
        {
            Setters = { new Setter(TextBlock.FontFamilyProperty, Ui.Font("MonoFont")), new Setter(TextBlock.FontSizeProperty, 12.0) }
        };
        _candidates.Columns.Add(Column("Found item", "Path", 0, mono));
        _candidates.Columns.Add(Column("Size", "Size", 84, monoMuted));
        _candidates.Columns.Add(Column("Windows last modified", "Modified", 150, monoMuted));
        _candidates.Columns.Add(Column("Why it is suggested", "Reason", 260, Ui.Look("CellMuted")));

        var panel = new DockPanel();
        var intro = Ui.Muted("An item the app knew is missing, and an item like it was found. Is it the same one, moved or renamed?", 12.5);
        intro.Margin = new Thickness(0, 0, 0, 14);
        Ui.Dock(panel, intro, Dock.Top);
        var missingHead = PanelParts.Head(DialogFrame.FieldLabel("Missing item"), right: new UIElement[] { _waiting });
        missingHead.Margin = new Thickness(0, 0, 0, 2);
        Ui.Dock(panel, missingHead, Dock.Top);
        Ui.Dock(panel, _missing, Dock.Top);
        _old.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        _old.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Ui.Dock(panel, PanelParts.Inset(_old, new Thickness(16, 10, 16, 10)), Dock.Top);
        var pick = DialogFrame.FieldLabel("Possible matches: select one");
        pick.Margin = new Thickness(0, 16, 0, 8);
        Ui.Dock(panel, pick, Dock.Top);

        var confirm = Ui.Button("Same file, link it", Confirm, "Primary");
        var reject = Ui.Button("Not the same, keep Missing", Reject);
        var later = Ui.Button("Decide later", Close);
        Ui.Dock(panel, DialogFrame.Buttons(confirm, reject, later), Dock.Bottom);
        panel.Children.Add(PanelParts.Inset(_candidates, new Thickness(6)));
        DialogFrame.Apply(this, panel, true);
        _missing.SelectionChanged += (_, _) => Ui.Try(ShowCandidates);
        Loaded += (_, _) => Ui.Try(LoadMissing);
    }

    private static DataGridTextColumn Column(string header, string property, double width, Style look)
    {
        var column = Ui.Column(header, property, width, "CellMuted");
        column.ElementStyle = look;
        return column;
    }

    private (bool IsFolder, long Id)? Chosen => (_missing.SelectedItem as Choice<(bool, long)>)?.Value;

    /// <summary>Paths are shown from the project folder down, which is short enough to read.</summary>
    private string Short(string path) => Path.GetRelativePath(_session.Tracker.Projects.Get(_projectId).RootPath, path);

    private void LoadMissing()
    {
        var pending = _session.Tracker.Matches.Pending(_projectId);
        if (pending.Count == 0) { Close(); return; }
        _missing.Items.Clear();
        var groups = pending.GroupBy(p => (p.IsFolder, p.MissingId)).ToList();
        foreach (var g in groups)
        {
            var path = g.Key.IsFolder ? _session.Tracker.Files.Folder(g.Key.MissingId).CurrentPath
                : _session.Tracker.Files.File(g.Key.MissingId).CurrentPath;
            _missing.Items.Add(new Choice<(bool, long)>((g.Key.IsFolder, g.Key.MissingId), (g.Key.IsFolder ? "Folder: " : "File: ") + Short(path)));
        }
        _waiting.Content = PanelParts.Chip(groups.Count == 1 ? "1 waiting for you" : $"{groups.Count} waiting for you", "Muted", "Faint");
        _missing.SelectedIndex = 0;
    }

    /// <summary>A fact about the missing item: a faint name and a value in mono that can be selected and copied.</summary>
    private void Fact(string name, string value)
    {
        var row = _old.RowDefinitions.Count;
        _old.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = PanelParts.Label(name, 12, "Faint");
        label.VerticalAlignment = VerticalAlignment.Top;
        label.Margin = new Thickness(0, 4, 8, 4);
        var text = Ui.ReadOnly();
        text.Text = value;
        text.FontFamily = Ui.Font("MonoFont");
        text.FontSize = 12;
        text.Margin = new Thickness(0, 4, 0, 4);
        text.MaxHeight = 60;
        Grid.SetRow(label, row);
        Grid.SetRow(text, row);
        Grid.SetColumn(text, 1);
        _old.Children.Add(label);
        _old.Children.Add(text);
    }

    private void ShowCandidates()
    {
        _old.Children.Clear();
        _old.RowDefinitions.Clear();
        if (Chosen is not { } chosen) { _candidates.ItemsSource = null; return; }
        if (chosen.IsFolder)
        {
            var f = _session.Tracker.Files.Folder(chosen.Id);
            Fact("Old path", f.CurrentPath);
            Fact("Windows created", Time.Show(f.WindowsCreatedUtc));
        }
        else
        {
            var f = _session.Tracker.Files.File(chosen.Id);
            Fact("Old path", f.CurrentPath);
            Fact("Last seen", Time.Show(f.LastSeenAt));
            Fact("Size", Ui.Size(f.SizeBytes));
            Fact("Windows last modified", Time.Show(f.WindowsModifiedUtc));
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
