using ProjectFileTracker.Core.Services;

namespace ProjectFileTracker.Core;

/// <summary>Names one thing on the map. Records are found by their number, so a rename keeps them selected.</summary>
/// <param name="Path">Only for an item that is waiting for a match answer and so has no record yet.</param>
public readonly record struct MapKey(long ProjectId, TargetType Type, long Id, string Path = "");

/// <summary>
/// Which folders the user has closed. A folder that is seen for the first time starts closed when it holds
/// many items, so that a big folder does not push everything else out of sight.
/// </summary>
public sealed class FoldState
{
    public const int AutoClose = 10;
    public HashSet<long> Closed { get; } = new();
    public HashSet<long> Known { get; } = new();
    /// <summary>Projects whose missing items are shown. Missing items of other projects are hidden.</summary>
    public HashSet<long> ShowMissing { get; } = new();
}

/// <summary>A project, folder or file with whatever is inside it.</summary>
public sealed class MapBranch(long projectId, BrowseEntry entry, bool isProject)
{
    public long ProjectId { get; } = projectId;
    public BrowseEntry Entry { get; } = entry;
    public bool IsProject { get; } = isProject;
    public List<MapBranch> Children { get; } = new();

    /// <summary>For a project or folder: whether its branches are shown.</summary>
    public bool Open { get; set; } = !isProject;
    /// <summary>For a closed project or folder: how many folders and files are on disk inside it.</summary>
    public int Inside { get; set; }
    /// <summary>Whether there is something to open or close: a project always, a folder when it holds something.</summary>
    public bool CanFold => IsProject || (Entry.IsFolder && Entry.Id is not null && (Open ? Children.Count > 0 : Inside > 0));
    public double Percent { get; set; }
    public int Questions { get; set; }
    /// <summary>For a project: how many missing items are hidden from the map.</summary>
    public int HiddenMissing { get; set; }

    public MapKey Key => IsProject ? new MapKey(ProjectId, TargetType.Project, ProjectId)
        : new MapKey(ProjectId, Entry.IsFolder ? TargetType.Folder : TargetType.File, Entry.Id ?? 0, Entry.Id is null ? Entry.FullPath : "");
}

/// <param name="Parent">Index of the node this one branches from, or -1 for a project.</param>
public sealed record PlacedNode(MapBranch Branch, int Column, int Row, int Parent)
{
    /// <summary>Index of the lowest node branching from this one, or -1 when nothing does.</summary>
    public int LastChild { get; set; } = -1;
}

/// <summary>
/// Places a tree as branches running to the right. A node shares its row with its first branch,
/// and each further branch starts below everything inside the one before.
/// </summary>
public sealed class MapLayout
{
    private readonly Dictionary<MapKey, int> _index = new();

    /// <summary>In reading order: the rows never go back up.</summary>
    public List<PlacedNode> Nodes { get; } = new();
    public int Rows { get; private set; }
    public int Columns { get; private set; }

    public static MapLayout Arrange(IEnumerable<MapBranch> projects, int emptyRowsBetween = 1)
    {
        var map = new MapLayout();
        var row = 0;
        foreach (var project in projects)
        {
            if (map.Nodes.Count > 0) row += emptyRowsBetween;
            row = map.Place(project, 0, row, -1);
        }
        map.Rows = row;
        return map;
    }

    /// <summary>Returns the first row free below this branch.</summary>
    private int Place(MapBranch branch, int column, int row, int parent)
    {
        var index = Nodes.Count;
        Nodes.Add(new PlacedNode(branch, column, row, parent));
        _index.TryAdd(branch.Key, index);
        Columns = Math.Max(Columns, column + 1);
        if (branch.Children.Count == 0) return row + 1;
        var next = row;
        foreach (var child in branch.Children)
        {
            Nodes[index].LastChild = Nodes.Count;
            next = Place(child, column + 1, next, index);
        }
        return next;
    }

    public int IndexOf(MapKey key) => _index.TryGetValue(key, out var i) ? i : -1;

    /// <summary>The nodes whose row lies in a range, as a first index and the index after the last.</summary>
    public (int First, int End) InRows(int from, int to) => (FirstAtOrBelow(from), FirstAtOrBelow(to + 1));

    private int FirstAtOrBelow(int row)
    {
        int low = 0, high = Nodes.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Nodes[middle].Row < row) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    /// <summary>
    /// The nodes whose branch lines can cross a view that starts at this node, though they are above it themselves.
    /// </summary>
    public IEnumerable<int> Above(int index)
    {
        if (index >= Nodes.Count) yield break;
        for (var i = Nodes[index].Parent; i >= 0; i = Nodes[i].Parent) yield return i;
    }

    // ---- moving with the arrow keys ----

    public int Left(int i) => Nodes[i].Parent >= 0 ? Nodes[i].Parent : i;
    public int Right(int i) => Nodes[i].LastChild >= 0 ? i + 1 : i;
    public int Up(int i) => Step(i, -1);
    public int Down(int i) => Step(i, 1);

    /// <summary>The next node in the same column; failing that, the next node in reading order.</summary>
    private int Step(int i, int direction)
    {
        for (var j = i + direction; j >= 0 && j < Nodes.Count; j += direction)
            if (Nodes[j].Column == Nodes[i].Column) return j;
        return Math.Clamp(i + direction, 0, Nodes.Count - 1);
    }

    /// <summary>Where each column starts: after the widest node of the column before, plus room for the lines.</summary>
    public double[] ColumnStarts(Func<PlacedNode, double> width, double lines)
    {
        var widest = new double[Columns];
        foreach (var node in Nodes) widest[node.Column] = Math.Max(widest[node.Column], width(node));
        var starts = new double[Columns];
        for (var c = 1; c < Columns; c++) starts[c] = starts[c - 1] + widest[c - 1] + lines;
        return starts;
    }
}
