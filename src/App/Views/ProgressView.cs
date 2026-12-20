using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// How far the project is: one big percentage with a mark for where it was planned to be by today, then each
/// milestone with its share, its own bar, where it stands and its tasks.
/// </summary>
public sealed class ProgressView : DockPanel, IProjectView, ISelects
{
    private readonly Session _session;
    private readonly TextBlock _percent = new() { FontSize = 54, FontFamily = Ui.Font("FigureFont"), FontWeight = FontWeights.SemiBold };
    private readonly ContentControl _bar = new();
    private readonly WrapPanel _state = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _summary = Ui.Muted("", 12);
    private readonly StackPanel _list = new() { Focusable = true, Background = Brushes.Transparent };
    private readonly StackPanel _detail = new();
    private readonly NotesPanel _notes;
    private readonly Dictionary<long, Border> _rows = new();
    private List<long> _order = new();
    private Dictionary<long, int> _minutes = new();
    private List<ProjectTask> _tasks = new();
    private Project? _project;
    private long? _selected;

    public ProgressView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _notes = new NotesPanel(session);
        _summary.TextWrapping = TextWrapping.Wrap;

        var number = new StackPanel { Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        number.Children.Add(_percent);
        number.Children.Add(Ui.Muted("done", 12));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_bar);
        words.Children.Add(_state);
        words.Children.Add(_summary);
        var add = Ui.Button("+  Add milestone", () => Edit(null), "Primary");
        add.VerticalAlignment = VerticalAlignment.Top;
        add.Margin = new Thickness(18, 0, 0, 0);
        var head = new DockPanel();
        Ui.Dock(head, number, System.Windows.Controls.Dock.Left);
        Ui.Dock(head, add, System.Windows.Controls.Dock.Right);
        head.Children.Add(words);
        var top = Ui.Card(head);
        top.Margin = new Thickness(0, 0, 0, 12);
        Ui.Dock(this, top, System.Windows.Controls.Dock.Top);

        var listPart = new DockPanel();
        Ui.Dock(listPart, Glance.Heading("Milestones"), System.Windows.Controls.Dock.Top);
        listPart.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var detail = new DockPanel();
        Ui.Dock(detail, _detail, System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Card(listPart, 12), Ui.Card(detail), 1.6, 1));

        _list.KeyDown += (_, e) =>
        {
            var at = _selected is { } id ? _order.IndexOf(id) : -1;
            if (e.Key == Key.Down && _order.Count > 0) { e.Handled = true; Choose(_order[Math.Min(at + 1, _order.Count - 1)]); }
            else if (e.Key == Key.Up && _order.Count > 0) { e.Handled = true; Choose(_order[Math.Max(at - 1, 0)]); }
            else if (e.Key == Key.Enter && at >= 0) { e.Handled = true; Ui.Try(() => Edit(Selected())); }
        };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private Milestone Selected() => _selected is { } id
        ? _session.Tracker.Milestones.Get(id) : throw new InvalidOperationException("Select a milestone first.");

    public void Reload(Project project)
    {
        if (_project?.Id != project.Id) _selected = null;
        _project = project;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var p = _session.Tracker.Milestones.Progress(project.Id, today);
        _minutes = _session.Tracker.Time.MinutesByTask(project.Id);
        _tasks = _session.Tracker.Tasks.List(project.Id);
        var behind = p.Behind > 0;
        _percent.Text = $"{p.Percent:0.#}%";
        _percent.Foreground = behind ? Glance.LateInk : Ui.Colour("Ink");
        _bar.Content = p.Milestones.Count == 0 ? Glance.Bar(p.Percent, behind ? Glance.LateInk : Ui.Colour("Meter"), 10, p.Planned) : Pipeline(p, today);

        _state.Children.Clear();
        if (p.Planned is { } planned)
        {
            _state.Children.Add(Glance.Chip(behind ? $"{p.Behind:0.#}% behind plan" : "On track", behind ? "Behind" : "On track", 12));
            _state.Children.Add(new TextBlock
            {
                Text = $"{planned:0.#}% was planned by today, from the milestones' target dates. The mark on the bar shows it.",
                FontSize = 12, Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            });
        }
        var lines = new List<string> { p.Milestones.Count == 0 ? p.Basis + ". Add milestones to weigh parts of the project." : p.Basis + "." };
        if (p.Milestones.Count > 0)
        {
            if (p.AssignedPercent < 100) lines.Add($"{100 - p.AssignedPercent}% of the project is not yet given to a milestone, so progress cannot reach 100%.");
            if (p.TasksWithoutMilestone > 0) lines.Add($"{Glance.Count(p.TasksWithoutMilestone, "task has", "tasks have")} no milestone and do not count.");
            if (p.Planned is null) lines.Add("Give milestones a target date to see whether the project is on track.");
        }
        var logged = _minutes.Values.Sum();
        if (logged > 0) lines.Add($"Time logged on its tasks: {TimeService.Hours(logged)}.");
        _summary.Text = string.Join("\n", lines);
        _summary.Margin = new Thickness(0, 6, 0, 0);

        _list.Children.Clear();
        _rows.Clear();
        _order = p.Milestones.Select(m => m.Milestone.Id).ToList();
        foreach (var m in p.Milestones)
        {
            var row = Row(m, today);
            _rows[m.Milestone.Id] = row;
            _list.Children.Add(row);
        }
        if (p.Milestones.Count == 0)
            _list.Children.Add(Ui.Muted("No milestones yet. A milestone is a part of the project with a share in percent, such as \"Design approval, 30%\". " +
                                        "Its tasks fill it up; marking it reached gives the whole share.", 12.5));
        if (_selected is { } s && !_rows.ContainsKey(s)) _selected = null;
        Mark();
        ShowDetail(p, today);
    }

    public void Select(long id) => Choose(_rows.ContainsKey(id) ? id : null);

    /// <summary>
    /// The project as a pipeline: one length of pipe per milestone, as long as its share, filled as far as it has
    /// earned, with a flange between lengths. What is not yet given to a milestone is a dashed length at the end.
    /// A mark shows where the work was planned to be by today. Click a length to open its milestone.
    /// </summary>
    private Grid Pipeline(Progress p, DateOnly today)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 2) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var lengths = p.Milestones.Select(m => (Id: (long?)m.Milestone.Id, Share: (double)m.Milestone.Percent, Name: m.Milestone.Name, Milestone: m)).ToList();
        if (p.AssignedPercent < 100) lengths.Add((null, 100 - p.AssignedPercent, "Not given to a milestone", null!));
        for (var i = 0; i < lengths.Count; i++)
        {
            var (id, share, name, m) = lengths[i];
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(share, 1), GridUnitType.Star) });
            var gap = i == 0 ? 0 : 4;
            var pipe = new Grid { Margin = new Thickness(gap, 0, 0, 0) };
            if (m is null)
                pipe.Children.Add(new System.Windows.Shapes.Rectangle
                {
                    Stroke = Ui.Colour("Wire"), StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 3, 2 }, RadiusX = 2, RadiusY = 2
                });
            else
            {
                var state = MilestoneService.State(m, today);
                var fill = state == "Late" ? Glance.LateInk : state == "Reached" ? Ui.Colour("SentInk") : Ui.Colour("Meter");
                var earned = share <= 0 ? 0 : Math.Clamp(m.Earned / share, 0, 1);
                pipe.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(earned, GridUnitType.Star) });
                pipe.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - earned, GridUnitType.Star) });
                var track = new Border { Background = Ui.Colour("LineSoft"), CornerRadius = new CornerRadius(2) };
                Grid.SetColumnSpan(track, 2);
                pipe.Children.Add(track);
                pipe.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(2) });
            }
            Grid.SetColumn(pipe, i);
            grid.Children.Add(pipe);
            if (i > 0)
            {
                // The flange between two lengths of pipe.
                var flange = new Border
                {
                    Width = 4, Background = Ui.Colour("Muted"), CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, -4, 0, -4)
                };
                Grid.SetColumn(flange, i);
                grid.Children.Add(flange);
            }
            var label = new StackPanel { Margin = new Thickness(gap, 6, 6, 0) };
            label.Children.Add(new TextBlock
            {
                Text = name, FontFamily = Ui.Font("DisplayFont"), FontSize = 13, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Ui.Colour(m is null ? "Faint" : "Ink")
            });
            label.Children.Add(new TextBlock
            {
                Text = m is null ? $"{share:0}%" : $"{m.Earned:0.#} of {share:0}%", FontFamily = Ui.Font("MonoFont"), FontSize = 10.5,
                Foreground = Ui.Colour("Faint"), TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetRow(label, 1);
            Grid.SetColumn(label, i);
            grid.Children.Add(label);
            if (id is { } chosen)
            {
                // The length and its words open the milestone.
                var hit = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"{name}: {m!.Earned:0.#} of {share:0}% earned. Click to open it." };
                Grid.SetColumn(hit, i);
                Grid.SetRowSpan(hit, 2);
                hit.MouseLeftButtonUp += (_, _) => Ui.Try(() => Choose(chosen));
                grid.Children.Add(hit);
            }
        }
        if (p.Planned is { } planned)
        {
            // Where the work was planned to be by today, across the whole pipeline.
            var mark = new Grid { Margin = new Thickness(0, -5, 0, -5), IsHitTestVisible = false };
            var at = Math.Clamp(planned / 100, 0, 1);
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(at, GridUnitType.Star) });
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - at, GridUnitType.Star) });
            var line = new Border { Background = Ui.Colour("Ink") };
            Grid.SetColumn(line, 1);
            mark.Children.Add(line);
            Grid.SetColumnSpan(mark, lengths.Count);
            grid.Children.Add(mark);
        }
        return grid;
    }

    // ---- the milestones ----

    private Border Row(MilestoneProgress m, DateOnly today)
    {
        var state = MilestoneService.State(m, today);
        var (ink, _) = Glance.Colours(state);
        var filled = m.Milestone.ReachedDate is not null ? 100 : m.TotalTasks == 0 ? 0 : 100.0 * m.DoneTasks / m.TotalTasks;

        var name = new TextBlock { Text = m.Milestone.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        chips.Children.Add(Glance.Chip(state));
        var share = Glance.Chip($"{m.Milestone.Percent}% of project", "Share");
        share.Margin = new Thickness(0);
        chips.Children.Add(share);
        var top = new DockPanel();
        Ui.Dock(top, chips, System.Windows.Controls.Dock.Right);
        top.Children.Add(name);

        var when = m.Milestone.ReachedDate is { } r ? $"Reached {Time.Show(r)}"
            : m.Milestone.TargetDate is { } d ? $"Target {Time.Show(d)} ({Days(d, today)})" : "No target date";
        var tasks = m.TotalTasks == 0 ? "No tasks yet" : $"{m.DoneTasks} of {m.TotalTasks} tasks done";
        var minutes = Logged(m.Milestone.Id);
        var facts = Ui.Muted($"{tasks}  ·  {when}  ·  earned {m.Earned:0.#} of {m.Milestone.Percent}%" +
                             (minutes > 0 ? $"  ·  {TimeService.Hours(minutes)} logged" : ""), 11.5);

        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(Glance.Bar(filled, ink, 6));
        body.Children.Add(facts);
        var row = new Border
        {
            Child = body, Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6),
            BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(1), Background = Brushes.Transparent, Cursor = Cursors.Hand
        };
        var id = m.Milestone.Id;
        row.MouseLeftButtonDown += (_, e) =>
        {
            Choose(id);
            _list.Focus();
            if (e.ClickCount == 2) Ui.Try(() => Edit(Selected()));
        };
        row.MouseRightButtonDown += (_, _) => Choose(id);
        row.ContextMenu = Ui.Menu();
        row.ContextMenuOpening += (_, _) => Ui.Try(() =>
        {
            var menu = row.ContextMenu;
            menu.Items.Clear();
            Ui.Entry(menu, "Edit…", () => Edit(_session.Tracker.Milestones.Get(id)), "Enter");
            var reached = _session.Tracker.Milestones.Get(id).ReachedDate is not null;
            Ui.Entry(menu, reached ? "Mark not reached" : "Mark reached today", () => SetReached(id, !reached));
            Ui.Entry(menu, "View history", () => _session.ShowHistory(TargetType.Milestone, id, m.Milestone.Name));
        });
        return row;
    }

    /// <summary>The time logged on the tasks of a milestone.</summary>
    private int Logged(long milestoneId) =>
        _tasks.Where(x => x.MilestoneId == milestoneId).Sum(x => _minutes.GetValueOrDefault(x.Id));

    private static string Days(DateOnly d, DateOnly today)
    {
        var days = d.DayNumber - today.DayNumber;
        return days switch { < -1 => $"{-days} days late", -1 => "1 day late", 0 => "today", 1 => "tomorrow", _ => $"in {days} days" };
    }

    private void Choose(long? id)
    {
        _selected = id;
        Mark();
        if (_project is not null)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            ShowDetail(_session.Tracker.Milestones.Progress(_project.Id, today), today);
        }
        if (id is { } i && _rows.TryGetValue(i, out var row)) row.BringIntoView();
    }

    private void Mark()
    {
        foreach (var (id, row) in _rows)
        {
            var on = id == _selected;
            row.Background = on ? Ui.Colour("Chosen") : Brushes.Transparent;
            row.BorderBrush = on ? Ui.Colour("Accent") : Ui.Colour("Line");
        }
    }

    // ---- the selected milestone ----

    private void ShowDetail(Progress p, DateOnly today)
    {
        _detail.Children.Clear();
        if (_selected is not { } id || p.Milestones.FirstOrDefault(x => x.Milestone.Id == id) is not { } m)
        {
            _detail.Children.Add(Ui.Muted("Select a milestone to see its tasks and notes.", 12.5));
            _notes.Clear("Milestone notes");
            return;
        }
        var t = _session.Tracker;
        var title = Ui.Text(m.Milestone.Name, true, 20);
        title.FontFamily = Ui.Font("DisplayFont");
        _detail.Children.Add(title);
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        chips.Children.Add(Glance.Chip(MilestoneService.State(m, today)));
        chips.Children.Add(Glance.Chip($"{m.Milestone.Percent}% of project", "Share"));
        _detail.Children.Add(chips);

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (m.Milestone.ReachedDate is null) actions.Children.Add(Ui.Button("✓  Mark reached today", () => SetReached(id, true), "Primary"));
        else actions.Children.Add(Ui.Button("Mark not reached", () => SetReached(id, false)));
        actions.Children.Add(Ui.Button("Edit…", () => Edit(Selected())));
        _detail.Children.Add(actions);

        var mine = _tasks.Where(x => x.MilestoneId == id).ToList();
        var minutes = Logged(id);
        _detail.Children.Add(Ui.Muted(mine.Count == 0 ? "No tasks in this milestone yet. Add one below, or mark the milestone reached when it is done."
            : $"Tasks: {m.DoneTasks} of {m.TotalTasks} done" + (minutes > 0 ? $", {TimeService.Hours(minutes)} logged" : "") +
              ". Tick a task when it is done; click its name to open it.", 12));
        var tasks = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var task in mine)
        {
            var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent };
            var taskId = task.Id;
            var done = task.Status == WorkStatus.Done;
            var box = new CheckBox { IsChecked = done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Focusable = false,
                ToolTip = done ? "Mark as not done" : "Mark as done" };
            box.Click += (_, _) => Ui.Try(() =>
            {
                _session.Tracker.Tasks.SetStatus(taskId, done ? WorkStatus.NotStarted : WorkStatus.Done);
                _selected = id;
                Dispatcher.BeginInvoke(new Action(() => Ui.Try(_session.Refresh)));
            });
            Ui.Dock(line, box, System.Windows.Controls.Dock.Left);
            var status = TaskService.Words(task.Status);
            var chip = Glance.Chip(task.IsOverdueOn(today) ? TaskService.When(task, today) : status, task.IsOverdueOn(today) ? "Late" : status, 10.5);
            chip.Margin = new Thickness(6, 0, 0, 0);
            Ui.Dock(line, chip, System.Windows.Controls.Dock.Right);
            if (_minutes.GetValueOrDefault(taskId) is var spent and > 0)
                Ui.Dock(line, new TextBlock { Text = TimeService.Hours(spent), FontSize = 11.5, Foreground = Ui.Colour("Muted"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
                    System.Windows.Controls.Dock.Right);
            var name = new TextBlock
            {
                Text = task.Title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Foreground = task.IsOpen ? Ui.Colour("Ink") : Ui.Colour("Muted"), Cursor = Cursors.Hand, ToolTip = "Open on the Tasks tab",
                TextDecorations = task.IsOpen ? null : TextDecorations.Strikethrough
            };
            name.MouseLeftButtonUp += (_, _) => _session.Go(m.Milestone.ProjectId, TargetType.Task, taskId);
            line.Children.Add(name);
            tasks.Children.Add(line);
        }
        _detail.Children.Add(new ScrollViewer { Content = tasks, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var quick = new TextBox();
        var milestoneId = id;
        void AddTask()
        {
            if (quick.Text.Trim().Length == 0) return;
            _session.Tracker.Tasks.Create(Current.Id, quick.Text, "", null, WorkStatus.NotStarted, milestoneId);
            _selected = milestoneId;
            _session.Refresh();
        }
        quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(AddTask); } };
        var adding = Ui.Hinted(quick, "Add a task to this milestone and press Enter");
        adding.Margin = new Thickness(0, 6, 0, 0);
        _detail.Children.Add(adding);
        _detail.Children.Add(new Border { Height = 1, Background = Ui.Colour("Line"), Margin = new Thickness(0, 10, 0, 10) });
        _notes.SetTarget(Current.Id, TargetType.Milestone, id, "Milestone notes");
    }

    // ---- changes ----

    private void SetReached(long id, bool reached)
    {
        var m = _session.Tracker.Milestones.Get(id);
        _session.Tracker.Milestones.Update(id, m.Name, m.Percent, m.TargetDate, reached ? DateOnly.FromDateTime(DateTime.Today) : null);
        _selected = id;
        _session.Refresh();
    }

    private void Edit(Milestone? m)
    {
        var project = Current;
        var others = _session.Tracker.Milestones.List(project.Id).Where(x => x.Id != m?.Id).Sum(x => x.Percent);
        var dialog = new FormDialog(m is null ? "Add milestone" : "Edit milestone");
        var name = dialog.AddText("Name", m?.Name ?? "");
        var share = dialog.AddText($"Share of the whole project, in percent ({100 - others}% is free)", m?.Percent.ToString() ?? (100 - others).ToString());
        var target = dialog.AddDate("Target date (optional)", m?.TargetDate);
        var reached = m is null ? null : dialog.AddDate("Reached on (leave empty if not reached)", m.ReachedDate);
        long? made = null;
        if (dialog.Run(() =>
            {
                if (!int.TryParse(share.Text.Trim().TrimEnd('%'), out var percent)) throw new ArgumentException("Enter the share as a whole number.");
                if (m is null) made = _session.Tracker.Milestones.Add(project.Id, name.Text, percent, Ui.Date(target)).Id;
                else _session.Tracker.Milestones.Update(m.Id, name.Text, percent, Ui.Date(target), Ui.Date(reached!));
            }))
        {
            _selected = made ?? m?.Id;
            _session.Refresh();
        }
    }
}
