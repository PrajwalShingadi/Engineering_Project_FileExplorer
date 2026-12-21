namespace ProjectFileTracker.Desktop;

/// <summary>
/// Which project is which, the same on every screen: each project gets one of the five project hues (Project1 to
/// Project5 in Theme.xaml) by its place in the project list, and a two-letter code from its name ("Sample Substation
/// Upgrade" is SS). The hues tell projects apart and never mean a state.
/// </summary>
public static class ProjectHues
{
    /// <summary>The colour key of a project, or Faint for general tasks (no project).</summary>
    public static string Key(Tracker tracker, long? projectId)
    {
        if (projectId is not { } id) return "Faint";
        var list = tracker.Projects.List();
        var index = list.FindIndex(p => p.Id == id);
        return index < 0 ? "Faint" : Key(index);
    }

    /// <summary>The colour key for the project at this place in the project list.</summary>
    public static string Key(int index) => "Project" + (index % 5 + 1);

    /// <summary>Two letters from the name: the first letters of the first two words, or the first two letters.</summary>
    public static string Code(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count >= 2) return (words[0][..1] + words[1][..1]).ToUpperInvariant();
        if (words.Count == 1) return (words[0].Length >= 2 ? words[0][..2] : words[0]).ToUpperInvariant();
        return "–";
    }
}
