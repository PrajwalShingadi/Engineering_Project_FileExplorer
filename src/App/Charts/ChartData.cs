namespace ProjectFileTracker.Desktop;

/// <summary>
/// Where a milestone stands, as every chart colours it: reached in ink, due soon in amber, late in orange, coming in
/// grey (or as an outline on the schedule).
/// </summary>
public enum MilestoneMark { Reached, DueSoon, Late, Coming }

/// <summary>A milestone on a chart (milestone track, progress against plan, schedule).</summary>
/// <param name="Date">Where the milestone is drawn: its target date, or the day it was reached.</param>
/// <param name="ShortName">A shorter name for tight places such as the milestone track ("Inputs").</param>
/// <param name="Detail">The second line of its tip; when null the chart writes the state and the date.</param>
public sealed record ChartMilestone(long Id, string Name, DateTime Date, MilestoneMark State, string? ShortName = null, string? Detail = null);

/// <summary>Where a project stands against its plan (<see cref="ChartText.PlanState"/>).</summary>
public enum PlanTone { NotStarted, OnPlan, Behind, Ahead }
