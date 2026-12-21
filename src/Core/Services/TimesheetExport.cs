using System.Globalization;

namespace ProjectFileTracker.Core.Services;

/// <summary>
/// The timesheet of a period as an Excel workbook: a summary, every entry, a grid of tasks by day (for up to a
/// month), the time per task, per day and per month. Hours are numbers and totals are formulas, so the file can be
/// sorted, filtered and summed in Excel.
/// </summary>
public static class TimesheetExport
{
    private static readonly CultureInfo Words = CultureInfo.InvariantCulture;

    /// <param name="scope">What the time is of: a project's name, or "All projects".</param>
    public static Xlsx Build(IReadOnlyCollection<TimeEntry> entries, IReadOnlyDictionary<long, string> projectNames, string scope,
        DateOnly from, DateOnly to, double hoursPerWeek, DateTime nowUtc)
    {
        if (to < from) throw new ArgumentException("The period ends before it starts.");
        var list = entries.Where(e => e.WorkDate >= from && e.WorkDate <= to)
            .OrderBy(e => e.WorkDate).ThenBy(e => e.StartUtc ?? DateTime.MaxValue).ThenBy(e => e.Id).ToList();
        string Where(long? id) => id is { } p ? projectNames.TryGetValue(p, out var n) ? n : "Removed project" : "General";
        var hoursPerDay = hoursPerWeek / 5;
        static bool Weekend(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var minutes = list.Sum(e => e.MinutesAt(nowUtc));
        var capacity = TimeService.Capacity(from, to, hoursPerWeek);
        var book = new Xlsx();

        // Summary
        var summary = book.AddSheet("Summary", header: false);
        summary.Widths.AddRange(new double[] { 22, 44 });
        summary.Rows.Add(new object?[] { ("Timesheet", Xlsx.Style.Title) });
        summary.Rows.Add(new object?[] { null });
        summary.Add("Of", scope)
            .Add("From", from)
            .Add("To", to)
            .Add(new Xlsx.Bold("Time logged (h)"), new Xlsx.Hours(minutes / 60.0))
            .Add("Working time (h)", new Xlsx.Hours(capacity))
            .Add(new Xlsx.Bold("Utilization"), new Xlsx.Percent(capacity > 0 ? minutes / 60.0 / capacity : 0))
            .Add("Working days", TimeService.WorkingDays(from, to))
            .Add("Entries", list.Count)
            .Add("Hours a week", new Xlsx.Hours(hoursPerWeek))
            .Add("Made", nowUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm", Words));
        summary.Rows.Add(new object?[] { null });
        summary.Add("Working time is Monday to Friday. Holidays and leave are not taken off.");

        // Every entry
        var all = book.AddSheet("Entries");
        all.Widths.AddRange(new double[] { 17, 6, 7, 7, 26, 36, 9, 44 });
        all.Add("Date", "Day", "Start", "End", "Project", "Task", "Hours", "Note");
        foreach (var e in list)
            all.Add(e.WorkDate, e.WorkDate.ToString("ddd", Words),
                e.StartUtc is { } s ? TimeOnly.FromDateTime(s.ToLocalTime()) : null,
                e.EndUtc is { } end ? TimeOnly.FromDateTime(end.ToLocalTime()) : null,
                Where(e.ProjectId), e.TaskTitle, new Xlsx.Hours(e.MinutesAt(nowUtc) / 60.0),
                e.Running ? (e.Note + " (timer running)").Trim() : e.Note);
        all.Add(new Xlsx.Bold("Total"), null, null, null, null, null, Sum("G", 2, list.Count + 1), null);

        // Tasks by day, as on a paper timesheet, for a week or a month.
        var days = to.DayNumber - from.DayNumber + 1;
        if (days <= 31)
        {
            var grid = book.AddSheet("Grid");
            var rows = TimeService.Sheet(list, from, days, nowUtc);
            grid.Widths.AddRange(new double[] { 24, 34 });
            grid.Widths.AddRange(Enumerable.Repeat(9.0, days));
            grid.Widths.Add(10);
            var head = new List<object?> { "Project", "Task" };
            for (var i = 0; i < days; i++) head.Add(from.AddDays(i).ToString("ddd d MMM", Words));
            head.Add("Total");
            grid.Rows.Add(head.ToArray());
            var last = Xlsx.Column(days + 1);
            for (var r = 0; r < rows.Count; r++)
            {
                var cells = new List<object?> { Where(rows[r].ProjectId), rows[r].Title };
                cells.AddRange(rows[r].Minutes.Select(m => m > 0 ? new Xlsx.Hours(m / 60.0) : (object?)null));
                cells.Add(new Xlsx.Formula($"SUM(C{r + 2}:{last}{r + 2})", Xlsx.Style.TotalHours));
                grid.Rows.Add(cells.ToArray());
            }
            var total = new List<object?> { new Xlsx.Bold("Total"), null };
            for (var c = 2; c < days + 3; c++) total.Add(Sum(Xlsx.Column(c), 2, rows.Count + 1));
            grid.Rows.Add(total.ToArray());
            var target = new List<object?> { "Working time", null };
            for (var i = 0; i < days; i++) target.Add(Weekend(from.AddDays(i)) ? null : new Xlsx.Hours(hoursPerDay));
            target.Add(new Xlsx.Hours(capacity));
            grid.Rows.Add(target.ToArray());
        }

        // Time per task
        var tasks = book.AddSheet("By task");
        tasks.Widths.AddRange(new double[] { 26, 40, 10, 10 });
        tasks.Add("Project", "Task", "Hours", "Share");
        var totals = list.GroupBy(e => (e.ProjectId, e.TaskId, Title: e.TaskId is null ? e.TaskTitle : ""))
            .Select(g => (g.Key.ProjectId, Title: g.MaxBy(e => e.Id)!.TaskTitle, Minutes: g.Sum(e => e.MinutesAt(nowUtc))))
            .OrderByDescending(x => x.Minutes).ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var t in totals)
            tasks.Add(Where(t.ProjectId), t.Title, new Xlsx.Hours(t.Minutes / 60.0), new Xlsx.Percent(minutes > 0 ? (double)t.Minutes / minutes : 0));
        tasks.Add(new Xlsx.Bold("Total"), null, Sum("C", 2, totals.Count + 1), new Xlsx.Formula(totals.Count > 0 ? $"SUM(D2:D{totals.Count + 1})" : "0", Xlsx.Style.TotalPercent));

        // Time per day, against the working time of each day.
        var byDay = book.AddSheet("By day");
        byDay.Widths.AddRange(new double[] { 17, 6, 10, 14, 12 });
        byDay.Add("Date", "Day", "Hours", "Working time", "Difference");
        var daily = TimeService.Daily(list, nowUtc);
        var row = 2;
        for (var d = from; d <= to; d = d.AddDays(1), row++)
            byDay.Add(d, d.ToString("ddd", Words), new Xlsx.Hours(daily.GetValueOrDefault(d) / 60.0), new Xlsx.Hours(Weekend(d) ? 0 : hoursPerDay),
                new Xlsx.Formula($"C{row}-D{row}"));
        byDay.Add(new Xlsx.Bold("Total"), null, Sum("C", 2, row - 1), Sum("D", 2, row - 1), Sum("E", 2, row - 1));

        // Month by month, when the period has more than one.
        if (from.Year != to.Year || from.Month != to.Month)
        {
            var months = book.AddSheet("By month");
            months.Widths.AddRange(new double[] { 18, 14, 14, 10, 12 });
            months.Add("Month", "Working days", "Working time", "Logged", "Utilization");
            var r = 2;
            for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1), r++)
            {
                var first = m < from ? from : m;
                var lastDay = m.AddMonths(1).AddDays(-1) > to ? to : m.AddMonths(1).AddDays(-1);
                var logged = daily.Where(x => x.Key >= first && x.Key <= lastDay).Sum(x => x.Value);
                months.Add(m.ToString("MMMM yyyy", Words), TimeService.WorkingDays(first, lastDay), new Xlsx.Hours(TimeService.Capacity(first, lastDay, hoursPerWeek)),
                    new Xlsx.Hours(logged / 60.0), new Xlsx.Formula($"IF(C{r}>0,D{r}/C{r},0)", Xlsx.Style.Percent));
            }
            months.Add(new Xlsx.Bold("Total"), new Xlsx.Formula($"SUM(B2:B{r - 1})", Xlsx.Style.Whole), Sum("C", 2, r - 1), Sum("D", 2, r - 1),
                new Xlsx.Formula($"IF(C{r}>0,D{r}/C{r},0)", Xlsx.Style.TotalPercent));
        }
        return book;
    }

    /// <summary>A file name for the export of a period: "Timesheet 2026-W51.xlsx", "Timesheet 2026-12.xlsx", "Timesheet 2026.xlsx".</summary>
    public static string FileName(string scope, DateOnly from, DateOnly to)
    {
        var period = from.DayOfWeek == DayOfWeek.Monday && to == from.AddDays(6)
            ? $"{ISOWeek.GetYear(from.ToDateTime(TimeOnly.MinValue))}-W{ISOWeek.GetWeekOfYear(from.ToDateTime(TimeOnly.MinValue)):00}"
            : from.Day == 1 && to == from.AddMonths(1).AddDays(-1) ? from.ToString("yyyy-MM", Words)
            : from == new DateOnly(from.Year, 1, 1) && to == new DateOnly(from.Year, 12, 31) ? from.Year.ToString(Words)
            : from == to ? from.ToString("yyyy-MM-dd", Words)
            : $"{from.ToString("yyyy-MM-dd", Words)} to {to.ToString("yyyy-MM-dd", Words)}";
        var name = $"Timesheet {scope} {period}";
        foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })) name = name.Replace(c, ' ');
        return string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries)) + ".xlsx";
    }

    private static Xlsx.Formula Sum(string column, int first, int last) =>
        new(last >= first ? $"SUM({column}{first}:{column}{last})" : "0", Xlsx.Style.TotalHours);
}
