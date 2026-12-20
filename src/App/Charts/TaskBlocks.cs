namespace ProjectFileTracker.Desktop;

public enum TaskBlockState { Done, Open, Overdue, Cancelled }

/// <summary>A task as one block.</summary>
/// <param name="Detail">The tip's second line ("18 days late"); when null the tip says the state.</param>
public sealed record TaskBlock(long Id, string Title, TaskBlockState State, string? Detail = null);

/// <summary>
/// One squircle block per task, seven to a row: done in ink, overdue in orange with a soft glow, open in grey, and
/// cancelled as an outline. Blocks are in that order (done, overdue, open, cancelled), each group in the order given.
/// A click returns the task's id.
/// </summary>
public sealed class TaskBlocks : ChartElement
{
    private IReadOnlyList<TaskBlock> _tasks = Array.Empty<TaskBlock>();
    private int _perRow = 7, _maxRows;
    private double _blockHeight = 24, _gap = 6, _radius = 9;
    private readonly List<(TaskBlock Task, Rect Rect)> _blocks = new();
    private (int Count, Rect Rect)? _more;

    /// <summary>Raised with the task's id when its block is clicked.</summary>
    public event Action<long>? TaskClicked;

    public IReadOnlyList<TaskBlock> Tasks { get => _tasks; set { _tasks = value ?? Array.Empty<TaskBlock>(); Changed(); } }

    public int PerRow { get => _perRow; set { _perRow = Math.Max(1, value); Changed(); } }

    /// <summary>At most this many rows (0: as many as needed). The last block then says how many more there are.</summary>
    public int MaxRows { get => _maxRows; set { _maxRows = Math.Max(0, value); Changed(); } }

    public double BlockHeight { get => _blockHeight; set { _blockHeight = value; Changed(); } }

    public double Gap { get => _gap; set { _gap = value; Changed(); } }

    public double Radius { get => _radius; set { _radius = value; Changed(); } }

    private static int Rank(TaskBlockState s) => s switch
    {
        TaskBlockState.Done => 0,
        TaskBlockState.Overdue => 1,
        TaskBlockState.Open => 2,
        _ => 3
    };

    private int RowCount()
    {
        var rows = Math.Max(1, (int)Math.Ceiling(_tasks.Count / (double)_perRow));
        return _maxRows > 0 ? Math.Min(rows, _maxRows) : rows;
    }

    protected override Size MeasureOverride(Size available)
    {
        var rows = RowCount();
        return new Size(WidthFrom(available, 212), rows * _blockHeight + (rows - 1) * _gap);
    }

    protected override void Build(Size size)
    {
        _blocks.Clear();
        _more = null;
        var ordered = _tasks.OrderBy(t => Rank(t.State)).ToList(); // OrderBy keeps the given order within a state
        var rows = RowCount();
        var room = rows * _perRow;
        var shown = ordered.Count > room ? room - 1 : ordered.Count;
        var width = Math.Max(1, (size.Width - (_perRow - 1) * _gap) / _perRow);
        Rect Cell(int i) => new((i % _perRow) * (width + _gap), (i / _perRow) * (_blockHeight + _gap), width, _blockHeight);
        for (var i = 0; i < shown; i++) _blocks.Add((ordered[i], Cell(i)));
        if (shown < ordered.Count) _more = (ordered.Count - shown, Cell(shown));
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        // Glows first, so that no glow lies over a neighbouring block.
        foreach (var (task, rect) in _blocks)
            if (task.State == TaskBlockState.Overdue)
            {
                var glow = Rect.Inflate(rect, 8, 8);
                dc.DrawGeometry(Glow("Accent", 0.22), null, Squircle.Shape(glow, _radius + 8));
            }
        foreach (var (task, rect) in _blocks)
        {
            switch (task.State)
            {
                case TaskBlockState.Done: dc.DrawGeometry(Paint("Ink"), null, Squircle.Shape(rect, _radius)); break;
                case TaskBlockState.Overdue: dc.DrawGeometry(Paint("Accent"), null, Squircle.Shape(rect, _radius)); break;
                case TaskBlockState.Open: dc.DrawGeometry(Paint("DotMid"), null, Squircle.Shape(rect, _radius)); break;
                default: Squircle.Draw(dc, null, Stroke("DotMid", 1.5), rect, _radius); break;
            }
            if (Equals(HoverKey, task.Id) && TaskClicked is not null)
                Squircle.Draw(dc, null, Stroke("Muted", 1.5), Rect.Inflate(rect, 3, 3), _radius + 3);
        }
        if (_more is { } more)
        {
            dc.DrawGeometry(Paint("DotOff"), null, Squircle.Shape(more.Rect, _radius));
            var t = Typeset("+" + more.Count.ToString(ChartText.Words), 10.5, "Muted", mono: true);
            dc.DrawText(t, new Point(more.Rect.X + (more.Rect.Width - t.Width) / 2, more.Rect.Y + (more.Rect.Height - t.Height) / 2));
        }
    }

    protected override void OnHoverChanged() => InvalidateVisual();

    protected override Hit? HitAt(Point point)
    {
        foreach (var (task, rect) in _blocks)
            if (Rect.Inflate(rect, _gap / 2, _gap / 2).Contains(point))
            {
                var id = task.Id;
                return new Hit(id, task.Title, task.Detail ?? Word(task.State), TaskClicked is null ? null : () => TaskClicked?.Invoke(id));
            }
        if (_more is { } more && more.Rect.Contains(point))
            return new Hit("more", more.Count == 1 ? "1 more task" : $"{more.Count} more tasks");
        return null;
    }

    public static string Word(TaskBlockState s) => s switch
    {
        TaskBlockState.Done => "Done",
        TaskBlockState.Overdue => "Overdue",
        TaskBlockState.Open => "Open",
        _ => "Cancelled"
    };

    protected override string Summary()
    {
        if (_tasks.Count == 0) return "No tasks";
        var parts = new[] { TaskBlockState.Done, TaskBlockState.Overdue, TaskBlockState.Open, TaskBlockState.Cancelled }
            .Select(s => (s, n: _tasks.Count(t => t.State == s)))
            .Where(p => p.n > 0)
            .Select(p => $"{p.n} {Word(p.s).ToLowerInvariant()}");
        return string.Join(", ", parts);
    }
}
