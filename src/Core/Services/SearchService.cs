namespace ProjectFileTracker.Core.Services;

/// <param name="Where">The folder an item is in, or what kind of record it is.</param>
/// <param name="Match">"Name", or the part of a note or description that matched.</param>
public sealed record SearchHit(long ProjectId, string ProjectName, TargetType Type, long Id, string Name, string Where,
    string? FullPath, KindInfo? Kind, string Match, bool Missing)
{
    public bool ByName => Match == SearchService.NameMatch;
}

/// <param name="More">There were more results than are listed.</param>
public sealed record SearchResult(List<SearchHit> Hits, bool More);

/// <summary>Looks through names and notes in one project or all of them. It never opens or reads the user's files.</summary>
public sealed class SearchService(SqliteConnection db, ProjectService projects, FileService files,
    EmailService emails, TaskService tasks, MilestoneService milestones, DatedEventService dates)
{
    public const string NameMatch = "Name";

    public SearchResult Search(string query, long? projectId = null, int limit = 300)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new SearchResult(new(), false);
        var hits = new List<SearchHit>();

        foreach (var project in projects.List().Where(p => projectId is null || p.Id == projectId))
        {
            var byTarget = db.Query("SELECT TargetType,TargetId,Body FROM Note WHERE ProjectId=? ORDER BY Id DESC",
                    r => (Type: r.Enum<TargetType>("TargetType"), Id: r.Long("TargetId"), Body: r.Text("Body")), project.Id)
                .ToLookup(n => (n.Type, n.Id), n => n.Body);

            // Every word must be found, in the name or spread over the name, the other text and the notes.
            void Consider(TargetType type, long id, string name, Func<string> where, string? path, Func<KindInfo?> kind, bool missing, params string[] more)
            {
                string match;
                if (words.All(w => Has(name, w))) match = NameMatch;
                else
                {
                    var texts = more.Where(t => t.Length > 0).Concat(byTarget[(type, id)]).ToList();
                    if (!words.All(w => Has(name, w) || texts.Any(t => Has(t, w)))) return;
                    var word = words.First(w => !Has(name, w));
                    match = Snippet(texts.First(t => Has(t, word)), word);
                }
                hits.Add(new SearchHit(project.Id, project.Name, type, id, name, where(), path, kind(), match, missing));
            }

            string Inside(string path)
            {
                var parent = PathUtil.Parent(path);
                return PathUtil.Same(parent, project.RootPath) ? "Project folder" : Path.GetRelativePath(project.RootPath, parent);
            }

            Consider(TargetType.Project, project.Id, project.Name, () => "Project", project.RootPath, () => FileKinds.Folder, false, project.Description);
            foreach (var f in files.Folders(project.Id))
                Consider(TargetType.Folder, f.Id, f.Name, () => Inside(f.CurrentPath), f.CurrentPath, () => FileKinds.Folder, f.Status == ItemStatus.Missing);
            foreach (var f in files.Files(project.Id))
                Consider(TargetType.File, f.Id, f.FileName, () => Inside(f.CurrentPath), f.CurrentPath, () => FileKinds.Of(f.FileName),
                    f.Status == ItemStatus.Missing);
            // A mail's name is already found as a file, so only its notes can add a result here.
            foreach (var e in emails.List(project.Id))
                if (!words.All(w => Has(e.Title, w)))
                    Consider(TargetType.Email, e.Id, e.Title, () => "Mail", e.FilePath, () => FileKinds.Of(e.FilePath), e.FileStatus == ItemStatus.Missing);
            foreach (var t in tasks.List(project.Id))
                Consider(TargetType.Task, t.Id, t.Title, () => "Task", null, () => null, false, t.Description);
            foreach (var m in milestones.List(project.Id))
                Consider(TargetType.Milestone, m.Id, m.Name, () => "Milestone", null, () => null, false);
            foreach (var d in dates.List(project.Id))
                Consider(TargetType.DatedEvent, d.Id, d.Kind, () => "Date: " + Time.Show(d.EnteredDate), null, () => null, false);
        }

        var ordered = hits.OrderBy(h => h.Missing).ThenByDescending(h => h.ByName)
            .ThenBy(h => h.ProjectName, NaturalComparer.Instance).ThenBy(h => h.Name, NaturalComparer.Instance).ToList();
        return new SearchResult(ordered.Take(limit).ToList(), ordered.Count > limit);
    }

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string Snippet(string text, string word)
    {
        text = text.ReplaceLineEndings(" ");
        var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        var start = Math.Max(0, at - 30);
        var length = Math.Min(text.Length - start, 100);
        return (start > 0 ? "…" : "") + text.Substring(start, length) + (start + length < text.Length ? "…" : "");
    }
}
