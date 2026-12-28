// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// The space weather measured day by day, from which <see cref="Nrlmsise00Model(SpaceWeatherTable)"/> takes the values of each
/// epoch: those measured for the days already measured, and a rule for the days to come. Read from the file that GFZ
/// publishes (<c>Kp_ap_Ap_SN_F107_since_1932.txt</c>), or built from the values of the caller.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rule.</b> On a day up to <see cref="LastMeasuredDay"/>, the model gets the flux of the day before, as its F10.7 asks;
/// the mean of the measured fluxes among the 81 days centred on the day (40 before, 40 after), as its F10.7A asks; and the Ap
/// of the day. On a later day it gets the last flux measured, the mean flux of the last day measured, and the mean Ap of
/// the last 81 days measured: a magnetic storm lasts one to three days, so its Ap is not held. The values change at 0 h UTC.
/// </para>
/// <para>
/// <b>What is measured.</b> A day is measured once both its flux and its Ap are. The incomplete days at the end, the current day of
/// GFZ's file among them, are ignored, and so are those before the first complete one; between them, a missing value is that
/// of the day before. A table of fewer than 81 days takes its means over the days it has.
/// </para>
/// <para>
/// <b>Data.</b> Nothing is embedded and the library reads no network: the application loads the file, and renews it. The
/// indices Kp and Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0, Matzka, J., Stolle, C., Yamazaki, Y., Bronkalla, O.,
/// Morschhauser, A., The geomagnetic Kp index and derived indices of geomagnetic activity, Space Weather 19 (2021),
/// doi:10.1029/2020SW002641. F10.7: Dominion Radio Astrophysical Observatory and Natural Resources Canada.
/// </para>
/// <para>Immutable: one instance serves any number of models, on any thread.</para>
/// </remarks>
public sealed class SpaceWeatherTable
{
    // The mean flux of the model covers 81 days, 40 on each side of the day; the mean Ap of the days to come as many
    private const int HalfWindow = 40;
    private const int MeanDays = 2 * HalfWindow + 1;

    // A line of GFZ's file: YYY MM DD days days_m Bsr dB Kp1..Kp8 ap1..ap8 Ap SN F10.7obs F10.7adj D
    private const int FieldCount = 28;
    private const int ApField = 23;
    private const int ObservedFluxField = 25;

    // The values of each day from FirstDay, a missing one that of the day before. Shared by the tables of KnownUntil:
    // nothing is read past _last.
    private readonly double[] _flux;
    private readonly double[] _ap;
    private readonly bool[] _measured;
    private readonly int _last;
    private readonly double _apAhead;

    /// <summary>Builds a table from the values of each day.</summary>
    /// <param name="days">The days, consecutive, in order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="days"/> is null.</exception>
    /// <exception cref="ArgumentException">The days are not consecutive, a flux is not finite and above 0, an Ap is not finite
    /// and 0 or more, or no day has both.</exception>
    public SpaceWeatherTable(IEnumerable<SpaceWeatherDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var flux = new List<double>();
        var ap = new List<double>();
        var measured = new List<bool>();
        DateOnly? previous = null;
        foreach (var day in days)
        {
            if (previous.HasValue && day.Date.DayNumber != previous.Value.DayNumber + 1)
            {
                throw new ArgumentException($"The day {Text(day.Date)} follows {Text(previous.Value)}: the days must be consecutive.", nameof(days));
            }

            if (day.F107 is { } f && !(double.IsFinite(f) && f > 0.0))
            {
                throw new ArgumentException($"The flux of {Text(day.Date)} must be finite and above 0.", nameof(days));
            }

            if (day.Ap is { } a && !(double.IsFinite(a) && a >= 0.0))
            {
                throw new ArgumentException($"The Ap of {Text(day.Date)} must be finite and 0 or more.", nameof(days));
            }

            previous = day.Date;
            bool complete = day.F107.HasValue && day.Ap.HasValue;
            if (flux.Count == 0)
            {
                if (!complete)
                {
                    continue;
                }

                FirstDay = day.Date;
            }

            flux.Add(day.F107 ?? flux[^1]);
            ap.Add(day.Ap ?? ap[^1]);
            measured.Add(complete);
        }

        if (flux.Count == 0)
        {
            throw new ArgumentException("No day has both a flux and an Ap.", nameof(days));
        }

        _flux = flux.ToArray();
        _ap = ap.ToArray();
        _measured = measured.ToArray();
        _last = Array.LastIndexOf(_measured, true);
        _apAhead = ApAhead();
    }

    private SpaceWeatherTable(SpaceWeatherTable table, int last)
    {
        FirstDay = table.FirstDay;
        _flux = table._flux;
        _ap = table._ap;
        _measured = table._measured;
        _last = last;
        _apAhead = ApAhead();
    }

    /// <summary>
    /// The first day that has both values, in UTC. The table gives the space weather from the next day on, whose F10.7 is
    /// the flux of this one.
    /// </summary>
    public DateOnly FirstDay { get; }

    /// <summary>The last day that has both values, in UTC: the values of the days after it come from the rule.</summary>
    public DateOnly LastMeasuredDay => FirstDay.AddDays(_last);

    /// <summary>
    /// This table without the days after <paramref name="day"/>, as it was known once that day was measured: a forecast of the
    /// past is computed again without what was measured since, and two computations made on two days take the same values.
    /// </summary>
    /// <param name="day">The last day to keep, in UTC; one after <see cref="LastMeasuredDay"/> gives this table.</param>
    /// <returns>The table.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="day"/> is before <see cref="FirstDay"/>.</exception>
    /// <remarks>GFZ first publishes provisional values, then replaces them: a table read later holds the final ones.</remarks>
    public SpaceWeatherTable KnownUntil(DateOnly day)
    {
        if (day < FirstDay)
        {
            throw new ArgumentOutOfRangeException(nameof(day), Text(day), $"The first day measured is {Text(FirstDay)}.");
        }

        return day >= LastMeasuredDay ? this : new SpaceWeatherTable(this, Array.LastIndexOf(_measured, true, day.DayNumber - FirstDay.DayNumber));
    }

    /// <summary>The space weather that the model gets at an epoch (see the rule in the remarks of the type).</summary>
    /// <param name="epoch">The epoch, in any time scale: its day is that of its UTC label.</param>
    /// <returns>The space weather, its <see cref="SpaceWeather.ApArray"/> the Ap of the day in every element.</returns>
    /// <exception cref="InvalidOperationException">The epoch is not after <see cref="FirstDay"/>.</exception>
    public SpaceWeather GetSpaceWeather(in Time epoch) => OnDay(DateOnly.FromDateTime(epoch.ToUtc().DateTime).DayNumber);

    // The space weather of the day of a DateOnly.DayNumber
    internal SpaceWeather OnDay(int dayNumber)
    {
        int day = dayNumber - FirstDay.DayNumber;
        if (day < 1)
        {
            throw new InvalidOperationException(
                $"The space weather table starts on {Text(FirstDay)}, and gives no value on {Text(DateOnly.FromDayNumber(dayNumber))}: the model takes " +
                "the flux of the day before.");
        }

        bool ahead = day > _last;
        double ap = ahead ? _apAhead : _ap[day];
        return new SpaceWeather
        {
            F107 = _flux[ahead ? _last : day - 1],
            F107A = MeanFlux(ahead ? _last : day),
            Ap = ap,
            ApArray = new ApArray { A = [ap, ap, ap, ap, ap, ap, ap] }
        };
    }

    /// <summary>Whether <paramref name="other"/> gives the same space weather at every epoch.</summary>
    internal bool HasSameValues(SpaceWeatherTable other) =>
        ReferenceEquals(this, other) ||
        (other != null && FirstDay == other.FirstDay && _last == other._last &&
         _flux.AsSpan(0, _last + 1).SequenceEqual(other._flux.AsSpan(0, _last + 1)) &&
         _ap.AsSpan(0, _last + 1).SequenceEqual(other._ap.AsSpan(0, _last + 1)));

    // The mean of the fluxes measured among the 81 days centred on a day
    private double MeanFlux(int day) => Mean(_flux, System.Math.Max(0, day - HalfWindow), System.Math.Min(_last, day + HalfWindow));

    // The mean Ap of the last 81 days measured
    private double ApAhead() => Mean(_ap, System.Math.Max(0, _last - MeanDays + 1), _last);

    private static double Mean(double[] values, int first, int last)
    {
        double sum = 0.0;
        for (int i = first; i <= last; i++)
        {
            sum += values[i];
        }

        return sum / (last - first + 1);
    }

    /// <summary>Reads GFZ's file of the daily indices (<c>Kp_ap_Ap_SN_F107_since_1932.txt</c>).</summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FormatException">The file is not of the format (see <see cref="Parse(TextReader)"/>).</exception>
    /// <exception cref="IOException">The file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    public static SpaceWeatherTable Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var reader = File.OpenText(path);
        return Parse(reader);
    }

    /// <summary>Reads the text of GFZ's file of the daily indices.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text is not of the format (see <see cref="Parse(TextReader)"/>).</exception>
    public static SpaceWeatherTable Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Parse(new StringReader(text));
    }

    /// <summary>
    /// Reads a reader of the text of GFZ's file of the daily indices, to its end: lines starting with <c>#</c>, then one line for
    /// each day, 28 fields separated by blanks: the year, the month, the day, four counts of days, Kp and ap every 3 hours
    /// (8 each), the daily Ap, the sunspot number, F10.7 observed and adjusted, and whether the values are final. The date, Ap
    /// and the observed F10.7 are read, a missing value written −1. The sunspot numbers, under another licence, are not.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="FormatException">A line that does not have 28 fields, a date that is none or that does not follow the one
    /// before, an Ap or a flux that is not a finite number, or no day with both; the message names the line.</exception>
    public static SpaceWeatherTable Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var days = new List<SpaceWeatherDay>();
        bool complete = false;
        int lineNumber = 0;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            var trimmed = line.Trim().TrimStart('\uFEFF');
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            var fields = trimmed.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != FieldCount)
            {
                throw Error(lineNumber, $"{fields.Length} fields, where a day has {FieldCount}");
            }

            if (!DateOnly.TryParseExact($"{fields[0]}-{fields[1]}-{fields[2]}", "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw Error(lineNumber, $"'{fields[0]} {fields[1]} {fields[2]}' is not a date");
            }

            if (days.Count > 0 && date.DayNumber != days[^1].Date.DayNumber + 1)
            {
                throw Error(lineNumber, $"the day {Text(date)} follows {Text(days[^1].Date)}");
            }

            double ap = Value(fields[ApField], "Ap", lineNumber);
            double flux = Value(fields[ObservedFluxField], "F10.7", lineNumber);
            var day = new SpaceWeatherDay(date, flux > 0.0 ? flux : null, ap >= 0.0 ? ap : null);
            complete |= day.F107.HasValue && day.Ap.HasValue;
            days.Add(day);
        }

        return complete ? new SpaceWeatherTable(days) : throw Error(lineNumber, "no day has both an Ap and an F10.7");
    }

    /// <summary>Reads GFZ's file of the daily indices, as <see cref="Load"/>, or returns false.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="result">The table, or null.</param>
    /// <returns>False for a null path, a file that cannot be read or that is not of the format.</returns>
    public static bool TryLoad([NotNullWhen(true)] string path, [NotNullWhen(true)] out SpaceWeatherTable result)
    {
        result = null;
        if (path is null)
        {
            return false;
        }

        try
        {
            result = Load(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Reads the text of GFZ's file of the daily indices, as <see cref="Parse(string)"/>, or returns false.</summary>
    /// <param name="text">The text.</param>
    /// <param name="result">The table, or null.</param>
    /// <returns>False for a null text or a text that is not of the format.</returns>
    public static bool TryParse([NotNullWhen(true)] string text, [NotNullWhen(true)] out SpaceWeatherTable result)
    {
        result = null;
        return text is not null && TryParse(new StringReader(text), out result);
    }

    /// <summary>Reads a reader of the text of GFZ's file of the daily indices, as <see cref="Parse(TextReader)"/>, or returns false.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="result">The table, or null.</param>
    /// <returns>False for a null reader or a text that is not of the format.</returns>
    public static bool TryParse(TextReader reader, [NotNullWhen(true)] out SpaceWeatherTable result)
    {
        result = null;
        if (reader is null)
        {
            return false;
        }

        try
        {
            result = Parse(reader);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static double Value(string field, string name, int lineNumber) =>
        double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : throw Error(lineNumber, $"the {name} '{field}' is not a finite number");

    private static FormatException Error(int lineNumber, string message) => new($"Space weather table, line {lineNumber}: {message}.");

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
