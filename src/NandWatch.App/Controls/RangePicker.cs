namespace NandWatch.App.Controls;

/// <summary>
/// The range picker in a chart's panel head, AI Usage Native's: a drop-down
/// of day ranges, 0 meaning all of the history. One per chart: it changes
/// that chart only.
/// </summary>
public static class RangePicker
{
    public static string Label(int days) => days == 0 ? "All days" : days == 1 ? "Last day" : $"Last {days} days";

    public static OnyxPicker Create(string automationName, int[] options, int current, Action<int> onChange) =>
        new(automationName, [.. options.Select(Label)], Array.IndexOf(options, current), i => onChange(options[i]));
}
