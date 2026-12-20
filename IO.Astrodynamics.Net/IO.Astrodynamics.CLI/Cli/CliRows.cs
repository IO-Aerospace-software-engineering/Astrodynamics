using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// The bound on the rows of the commands that write one row per step of a window, <c>ephemeris</c> and
/// <c>orientation</c> (#1043, decided by S. Guillet, 2026-12-20): their number is counted from the window and the step
/// before any kernel is read, and above <c>--max-rows</c>, 1000000 by default, the command is refused.
/// </summary>
internal static class CliRows
{
    /// <summary>The default of <c>--max-rows</c>.</summary>
    internal const long DefaultMaximum = 1_000_000;

    /// <summary>The text of the default of <c>--max-rows</c>, as the help writes it.</summary>
    internal const string DefaultMaximumText = "1000000";

    /// <summary>The value of <c>--max-rows</c> that removes the limit.</summary>
    internal const string None = "none";

    private static readonly Regex IntegerRegex = new(@"^\s*(?<sign>[+-]?)(?<digits>[0-9]+)\s*\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// The limit of a <c>--max-rows</c>: a positive integer, or null for <c>none</c> (in any case), which removes it; 0, a
    /// negative integer or any other text is an input error naming <c>--max-rows</c>. An integer beyond
    /// <see cref="long.MaxValue"/> is <see cref="long.MaxValue"/>, more rows than any window gives.
    /// </summary>
    internal static long? Maximum(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new CliInputException("--max-rows: a positive integer or none is required.");
        if (string.Equals(text.Trim(), None, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var match = IntegerRegex.Match(text);
        if (!match.Success)
        {
            throw new CliInputException(
                $"--max-rows: '{text}' is not a number of rows: a positive integer, written without separator, or none to remove the limit.");
        }

        var negative = match.Groups["sign"].Value == "-";
        var digits = match.Groups["digits"].Value.TrimStart('0');
        if (negative || digits.Length == 0)
        {
            throw new CliInputException($"--max-rows: the limit must be above zero, '{text}' was given.");
        }

        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var maximum) ? maximum : long.MaxValue;
    }

    /// <summary>
    /// The number of points of <see cref="Window.Sample"/> of <paramref name="window"/> at <paramref name="step"/>, without
    /// its end (<c>includeEnd</c> false), the epochs the commands read, without enumerating them: <c>Sample</c> gives
    /// <c>start + i·step</c> in the calendar of the start's scale for i = 0, 1, ... up to the last tick of the calendar,
    /// while the point is not after the end, compared as an instant. Those points increase with i, so the last one is
    /// found by a bisection on the same test, the same points as the enumeration, a leap second of a UTC window included.
    /// </summary>
    /// <param name="window">The window, its end not before its start.</param>
    /// <param name="step">The step, above zero.</param>
    internal static long Count(in Window window, TimeSpan step)
    {
        if (step <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(step), step, "The step must be positive.");
        var start = window.StartDate;
        var end = window.EndDate;
        long stepTicks = step.Ticks;

        // The bound of Window.Sample: the number of steps from the start to the calendar's last tick
        long maximumIndex = (DateTime.MaxValue.Ticks - start.DateTime.Ticks) / stepTicks;

        // The last index whose point is not after the end: the start (index 0) is not
        long low = 0;
        long high = maximumIndex;
        while (low < high)
        {
            long middle = low + (high - low + 1) / 2;
            if (start.Add(TimeSpan.FromTicks(stepTicks * middle)) > end)
            {
                high = middle - 1;
            }
            else
            {
                low = middle;
            }
        }

        return low + 1;
    }

    /// <summary>The number of rows read before they are written, <see cref="InBatches{T}"/>.</summary>
    internal const int BatchSize = 10000;

    /// <summary>
    /// The rows of <paramref name="rows"/>, read <see cref="BatchSize"/> at a time before they are written: the reads of a
    /// batch run together, as the whole window was read before, which keeps the throughput of that read (one day at 1 s,
    /// 86400 rows, read and written row by row took about 20 % longer, 10 % longer in batches of 1000 for the orientations,
    /// measured for #1043), the memory bounded by the batch, and a reader that closes the output stops the command within
    /// one batch. Each row is read as before. A read that throws gives the rows read before it, then its exception.
    /// </summary>
    internal static IEnumerable<T> InBatches<T>(IEnumerable<T> rows)
    {
        var batch = new List<T>(BatchSize);
        using var enumerator = rows.GetEnumerator();
        while (true)
        {
            batch.Clear();
            ExceptionDispatchInfo failure = null;
            try
            {
                while (batch.Count < BatchSize && enumerator.MoveNext())
                {
                    batch.Add(enumerator.Current);
                }
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }

            foreach (var row in batch)
            {
                yield return row;
            }

            failure?.Throw();
            if (batch.Count < BatchSize)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Refuses a window whose rows at <paramref name="step"/> are more than <paramref name="maximum"/> (null: no limit),
    /// with an input error that names the count, the window, the step and <c>--max-rows</c>. It is reported under
    /// <c>--step</c>: a step given in the wrong unit (<c>1s</c> for <c>1d</c>) is the mistake the limit stops.
    /// </summary>
    internal static void Require(in Window window, TimeSpan step, long? maximum)
    {
        if (maximum is not { } limit)
        {
            return;
        }

        var count = Count(window, step);
        if (count > limit)
        {
            throw new CliInputException(
                $"--step: {count.ToString(CultureInfo.InvariantCulture)} rows from {window.StartDate} to {window.EndDate} at {CliOutput.Real(step.TotalSeconds)} s, above the limit of {limit.ToString(CultureInfo.InvariantCulture)}: give a larger step or --max-rows <n> or --max-rows none.");
        }
    }
}
