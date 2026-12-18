namespace ProjectFileTracker.Core;

/// <summary>A file or folder as the app last recorded it.</summary>
public sealed record StoredItem(long Id, bool IsFolder, string Path, FileIdentity Identity, long Size, DateTime ModifiedUtc, string? Sha256, bool Present);

public sealed record Candidate(DiskItem Item, string Reason);

public sealed record MatchPlan(
    List<(StoredItem Stored, DiskItem Disk)> Links,
    List<(StoredItem Stored, List<Candidate> Candidates)> Prompts,
    List<StoredItem> Missing,
    List<DiskItem> New);

/// <summary>
/// All matching rules (spec section 8.4) live here. It only decides; it never writes anything.
/// Order: same place and same file ID, then file ID elsewhere, then replaced in place, then content hash.
/// </summary>
public static class Matcher
{
    public const string SameIdMoved = "Same file ID, now under a new name or place";
    public const string NewAtOldName = "A new item is using the old name";
    public const string SameIdSeveral = "Same file ID found in more than one place";
    public const string SameContent = "Same content (hash)";
    public const string BackAtOldPlace = "An item with the same name is back at the old place";

    public static MatchPlan Plan(
        IReadOnlyList<StoredItem> stored,
        IReadOnlyList<DiskItem> disk,
        IReadOnlyList<MatchPromptRow> prompts,
        Func<DiskItem, string?> hash)
    {
        var plan = new MatchPlan(new(), new(), new(), new());
        var used = new HashSet<DiskItem>(ReferenceEqualityComparer.Instance);
        // Records already linked or asked about. Kept as a set: removing from a list took long with thousands of files.
        var closed = new HashSet<StoredItem>(ReferenceEqualityComparer.Instance);
        List<StoredItem> Open() => stored.Where(s => !closed.Contains(s)).ToList();

        var byPath = new Dictionary<(bool, string), DiskItem>(new PathKeyComparer());
        foreach (var d in disk) byPath[(d.IsFolder, d.Path)] = d;
        var byId = disk.Where(d => d.Identity.IsUsable).ToLookup(d => (d.IsFolder, d.Identity));
        var knownIds = stored.Where(s => s.Identity.IsUsable).Select(s => (s.IsFolder, s.Identity)).ToHashSet();

        bool Rejected(StoredItem s, DiskItem d) => prompts.Any(p =>
            p.Status == PromptStatus.Rejected && p.IsFolder == s.IsFolder && p.MissingId == s.Id &&
            (d.Identity.IsUsable
                ? p.CandidateVolumeSerial == d.Identity.VolumeSerial && p.CandidateFileId == d.Identity.FileId
                : PathUtil.Same(p.CandidatePath, d.Path)));

        void Link(StoredItem s, DiskItem d) { plan.Links.Add((s, d)); used.Add(d); closed.Add(s); }
        void Prompt(StoredItem s, List<Candidate> c) { plan.Prompts.Add((s, c)); foreach (var x in c) used.Add(x.Item); closed.Add(s); }

        // 1. Still where it was, with the same file ID.
        foreach (var s in Open())
            if (byPath.TryGetValue((s.IsFolder, s.Path), out var d) && !used.Contains(d) && d.Identity == s.Identity)
                Link(s, d);

        // 2. Questions already waiting for the user stay as they are; nothing links by itself.
        foreach (var s in Open())
        {
            var waiting = prompts.Where(p => p.Status == PromptStatus.Pending && p.IsFolder == s.IsFolder && p.MissingId == s.Id).ToList();
            if (waiting.Count == 0) continue;
            var still = new List<Candidate>();
            foreach (var p in waiting)
            {
                var identity = new FileIdentity(p.CandidateVolumeSerial, p.CandidateFileId);
                var d = identity.IsUsable ? byId[(s.IsFolder, identity)].FirstOrDefault(x => !still.Any(c => c.Item == x)) : null;
                if (d is null) byPath.TryGetValue((s.IsFolder, p.CandidatePath), out d);
                if (d is null || still.Any(c => ReferenceEquals(c.Item, d))) continue;
                if (plan.Links.Any(l => ReferenceEquals(l.Disk, d))) continue;
                still.Add(new Candidate(d, p.Reason));
            }
            if (still.Count > 0) Prompt(s, still);
        }

        // 3. Same file ID somewhere else.
        foreach (var s in Open())
        {
            if (!s.Identity.IsUsable) continue;
            var found = byId[(s.IsFolder, s.Identity)].Where(d => !used.Contains(d) && !Rejected(s, d)).ToList();
            if (found.Count > 1)
            {
                Prompt(s, found.Select(d => new Candidate(d, SameIdSeveral)).ToList());
            }
            else if (found.Count == 1)
            {
                // Renamed, and something brand new now has the old name: ask, so notes never follow the wrong item.
                if (s.Present && byPath.TryGetValue((s.IsFolder, s.Path), out var replacement) && !used.Contains(replacement)
                    && !ReferenceEquals(replacement, found[0]) && !knownIds.Contains((replacement.IsFolder, replacement.Identity)))
                    Prompt(s, new() { new(found[0], SameIdMoved), new(replacement, NewAtOldName) });
                else
                    Link(s, found[0]);
            }
        }

        // 4. Same path, new file ID: how Word and Excel usually save.
        foreach (var s in Open())
            if (s.Present && byPath.TryGetValue((s.IsFolder, s.Path), out var d) && !used.Contains(d))
                Link(s, d);

        // 5. Content hash (files), or a name that reappeared. These always need the user to confirm.
        var cache = new Dictionary<DiskItem, string?>(ReferenceEqualityComparer.Instance);
        string? Hash(DiskItem d) => cache.TryGetValue(d, out var h) ? h : cache[d] = hash(d);
        var suggestions = new List<(StoredItem, List<Candidate>)>();
        foreach (var s in Open())
        {
            var found = new List<Candidate>();
            if (!s.IsFolder && s.Sha256 is not null && s.Size > 0)
                found.AddRange(disk.Where(d => !d.IsFolder && !used.Contains(d) && d.Size == s.Size && !Rejected(s, d) && Hash(d) == s.Sha256)
                    .Select(d => new Candidate(d, SameContent)));
            if (!s.Present && byPath.TryGetValue((s.IsFolder, s.Path), out var back) && !used.Contains(back) && !Rejected(s, back)
                && !found.Any(c => ReferenceEquals(c.Item, back)))
                found.Add(new Candidate(back, BackAtOldPlace));
            if (found.Count > 0) suggestions.Add((s, found));
        }
        foreach (var (s, c) in suggestions) Prompt(s, c);

        plan.Missing.AddRange(Open());
        plan.New.AddRange(disk.Where(d => !used.Contains(d)));
        return plan;
    }

    private sealed class PathKeyComparer : IEqualityComparer<(bool, string)>
    {
        public bool Equals((bool, string) a, (bool, string) b) => a.Item1 == b.Item1 && PathUtil.Same(a.Item2, b.Item2);
        public int GetHashCode((bool, string) k) => HashCode.Combine(k.Item1, PathUtil.Comparer.GetHashCode(k.Item2));
    }
}
