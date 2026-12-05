// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// Earth orientation parameters read from an IERS <c>finals2000A</c> file (<c>finals2000A.all</c>, <c>.data</c>,
/// <c>.daily</c>) of the IERS Rapid Service/Prediction Centre at USNO, or a <c>finals.all</c> file of the same layout:
/// the polar motion x_p, y_p and UT1 − UTC of IERS Bulletin A, daily, with their predictions (#340).
/// </summary>
/// <remarks>
/// <para>
/// Columns read (1-based, from the readme of the file): the date (1 to 6), the MJD (8 to 15), the I/P flag of the pole
/// (17), x_p (19 to 27) and y_p (38 to 46) in arcseconds, the I/P flag of UT1 (58) and UT1 − UTC (59 to 68) in seconds. The
/// nutation offsets dX, dY and the Bulletin B columns are not read. Rows without the three values before the first day
/// (blank lines) are skipped, a byte order mark is ignored, and the series ends at the first row after it that lacks one
/// of the three values (the blank tail past the predictions): a later row with values is refused.
/// </para>
/// <para>
/// Between the daily values, x_p, y_p and UT1 − TAI are interpolated by Lagrange's polynomial of 4 points, two on each side,
/// the window shifted inward in the first and last interval (the window of the IERS program <c>interp.f</c>), without its
/// diurnal and sub-diurnal ocean tide and libration terms, tenths of a mas in the pole and tens of µs in UT1, a few cm on the
/// ground (IERS Conventions 2010, §5.5.1 and §8.2, confirmed by S. Guillet, 2026-12-05). UT1 − UTC is read as UT1 − TAI, the TAI − UTC of the
/// library's leap second table removed at each node and that of the epoch added back, so that a leap second does not
/// enter the interpolation (interpolating UT1 − UTC itself across one is up to 0.97 s off, 450 m at the equator).
/// </para>
/// <para>
/// The file is supplied by the caller and refreshed as the SPICE kernels are: the library reads no network. Bulletin A
/// predicts a year ahead (<see cref="PredictionStart"/>); the 1σ errors its own formulas give, S_xy = 0.68 mas · d^0.8
/// and S_t = 0.25 ms · d^0.75 for d days (Bulletin A Vol. XXXIX No. 049, 2026-12-03, confirmed by S. Guillet, 2026-12-05), are
/// 0.3 m (pole) and 1.5 m (UT1) on the ground at 30 days, 2.4 m and 9.8 m at a year. The data are a work of the U.S. government, in the public domain
/// (confirmed by S. Guillet, 2026-12-04).
/// </para>
/// <para>Immutable once read: one instance serves any number of frames on any thread.</para>
/// </remarks>
public sealed class IersEarthOrientationParameters : IEarthOrientationParameters
{
    private const double ArcsecondsToRadians = System.Math.PI / 648000.0;
    private static readonly DateTime ModifiedJulianDateOrigin = new(1858, 11, 17, 0, 0, 0, DateTimeKind.Utc);

    // A jump of UT1 − TAI larger than this between two days is a leap second the library's table does not hold
    private const double MaximumDailyChangeOfUt1MinusTai = 0.5;

    private readonly double _firstMjd;
    private readonly double[] _xp;
    private readonly double[] _yp;
    private readonly double[] _ut1MinusTai;

    private IersEarthOrientationParameters(double firstMjd, double[] xp, double[] yp, double[] ut1MinusTai, Time? predictionStart)
    {
        _firstMjd = firstMjd;
        _xp = xp;
        _yp = yp;
        _ut1MinusTai = ut1MinusTai;
        Coverage = new Window(DateOfMjd(firstMjd), DateOfMjd(firstMjd + xp.Length - 1));
        PredictionStart = predictionStart;
    }

    /// <summary>
    /// The span of the series, in UTC: its first day to its last, at 0h UTC, both included. An epoch outside it throws.
    /// </summary>
    public Window Coverage { get; }

    /// <summary>
    /// The first day whose pole or UT1 is a prediction (flag P), at 0h UTC; null when the series holds none.
    /// </summary>
    public Time? PredictionStart { get; }

    /// <summary>
    /// Reads the series of a <c>finals2000A</c> file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The series.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FormatException">The file does not hold a series of the format, at its line (see
    /// <see cref="Parse(TextReader)"/>).</exception>
    /// <exception cref="IOException">The file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    public static IersEarthOrientationParameters Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var reader = File.OpenText(path);
        return Parse(reader);
    }

    /// <summary>
    /// Reads the series of the text of a <c>finals2000A</c> file.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The series.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text does not hold a series of the format (see
    /// <see cref="Parse(TextReader)"/>).</exception>
    public static IersEarthOrientationParameters Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Parse(new StringReader(text));
    }

    /// <summary>
    /// Reads the series of a reader of the text of a <c>finals2000A</c> file, read to its end.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The series.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="FormatException">A field that is not a number, a date that does not match its MJD, a gap or a
    /// date out of order, a row with values after the end of the series, a jump of UT1 − TAI above 0.5 s between two days
    /// (a leap second the library's table does not hold), or fewer than 4 days; the message names the line and the
    /// field.</exception>
    public static IersEarthOrientationParameters Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var xp = new List<double>();
        var yp = new List<double>();
        var ut1MinusTai = new List<double>();
        double firstMjd = 0.0;
        Time? predictionStart = null;
        bool ended = false;
        int lineNumber = 0;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            if (lineNumber == 1 && line.Length > 0 && line[0] == '\uFEFF')
            {
                line = line[1..];
            }

            string xpField = Field(line, 19, 27), ypField = Field(line, 38, 46), ut1Field = Field(line, 59, 68);
            if (xpField.Length == 0 || ypField.Length == 0 || ut1Field.Length == 0)
            {
                // Before the first day, a blank line is skipped; after it, the end of the series: a blank line, or a day
                // whose pole or UT1 is not given yet
                ended = xp.Count > 0;
                continue;
            }

            if (ended)
            {
                throw new FormatException($"Line {lineNumber}: a day with values after the end of the series, a row that lacks x_p, y_p or UT1 - UTC.");
            }

            double mjd = Number(line, lineNumber, 8, 15, "MJD");
            CheckDate(line, lineNumber, mjd);
            if (xp.Count == 0)
            {
                firstMjd = mjd;
            }
            else if (mjd != firstMjd + xp.Count)
            {
                throw new FormatException(
                    $"Line {lineNumber}: MJD {mjd.ToString(CultureInfo.InvariantCulture)} where {(firstMjd + xp.Count).ToString(CultureInfo.InvariantCulture)} was expected: the days must follow each other.");
            }

            double ut1MinusUtc = Number(line, lineNumber, 59, 68, "UT1-UTC");
            double node = ut1MinusUtc - TaiMinusUtc(mjd);
            if (ut1MinusTai.Count > 0 && System.Math.Abs(node - ut1MinusTai[^1]) > MaximumDailyChangeOfUt1MinusTai)
            {
                throw new FormatException(
                    $"Line {lineNumber}: UT1 - TAI jumps by {(node - ut1MinusTai[^1]).ToString("F3", CultureInfo.InvariantCulture)} s from the day before: a leap second the library's table does not hold.");
            }

            xp.Add(Number(line, lineNumber, 19, 27, "PM-x") * ArcsecondsToRadians);
            yp.Add(Number(line, lineNumber, 38, 46, "PM-y") * ArcsecondsToRadians);
            ut1MinusTai.Add(node);
            if (predictionStart == null && (Flag(line, 17) == 'P' || Flag(line, 58) == 'P'))
            {
                predictionStart = DateOfMjd(mjd);
            }
        }

        if (xp.Count < 4)
        {
            throw new FormatException($"The text holds {xp.Count} days of x_p, y_p and UT1 - UTC: the interpolation needs 4 at least.");
        }

        return new IersEarthOrientationParameters(firstMjd, xp.ToArray(), yp.ToArray(), ut1MinusTai.ToArray(), predictionStart);
    }

    /// <summary>
    /// Reads the series of a file, or returns false.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="result">The series, or null.</param>
    /// <returns>Whether the file was read: false for a null path, a file that does not exist or a text that is not a series of
    /// the format, as <c>Tle.TryLoad</c>.</returns>
    /// <exception cref="IOException">An existing file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    public static bool TryLoad(string path, [NotNullWhen(true)] out IersEarthOrientationParameters result)
    {
        result = null;
        if (path == null || !File.Exists(path))
        {
            return false;
        }

        try
        {
            result = Load(path);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the series of a text, or returns false.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="result">The series, or null.</param>
    /// <returns>Whether the text is a series of the format; false for a null text.</returns>
    public static bool TryParse([NotNullWhen(true)] string text, [NotNullWhen(true)] out IersEarthOrientationParameters result)
    {
        result = null;
        if (text == null)
        {
            return false;
        }

        try
        {
            result = Parse(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// UT1 − UTC in seconds at the epoch, converted to UTC whatever its scale.
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>UT1 − UTC (s): the interpolated UT1 − TAI plus the TAI − UTC of the epoch.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetDeltaUT1(Time utcEpoch)
    {
        var utc = utcEpoch.ConvertTo(TimeScale.UTC).DateTime;
        return Interpolate(_ut1MinusTai, Position(utcEpoch, utc)) + TimeScaleConversions.LeapSecondsAtUtc(utc).TotalSeconds;
    }

    /// <summary>
    /// The polar motion x_p in radians at the epoch, converted to UTC whatever its scale.
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>x_p (rad).</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetXp(Time utcEpoch)
    {
        var utc = utcEpoch.ConvertTo(TimeScale.UTC).DateTime;
        return Interpolate(_xp, Position(utcEpoch, utc));
    }

    /// <summary>
    /// The polar motion y_p in radians at the epoch, converted to UTC whatever its scale.
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>y_p (rad).</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetYp(Time utcEpoch)
    {
        var utc = utcEpoch.ConvertTo(TimeScale.UTC).DateTime;
        return Interpolate(_yp, Position(utcEpoch, utc));
    }

    // The epoch in days from the first node, checked against the coverage
    private double Position(Time epoch, DateTime utc)
    {
        if (!Coverage.Contains(epoch))
        {
            throw new InvalidOperationException(
                $"The epoch {epoch} is outside the Earth orientation parameters, {Coverage.StartDate} to {Coverage.EndDate}: load a file that covers it.");
        }

        return (utc - ModifiedJulianDateOrigin).Ticks / (double)TimeSpan.TicksPerDay - _firstMjd;
    }

    // Lagrange's polynomial of the 4 nodes around the position, two on each side, the window shifted inward at the ends
    private static double Interpolate(double[] nodes, double position)
    {
        int lower = System.Math.Clamp((int)System.Math.Floor(position), 0, nodes.Length - 2);
        int first = System.Math.Clamp(lower - 1, 0, nodes.Length - 4);
        double value = 0.0;
        for (int i = 0; i < 4; i++)
        {
            double weight = 1.0;
            for (int j = 0; j < 4; j++)
            {
                if (j != i)
                {
                    weight *= (position - (first + j)) / (i - j);
                }
            }

            value += weight * nodes[first + i];
        }

        return value;
    }

    // TAI − UTC at 0h UTC of the day of an MJD
    private static double TaiMinusUtc(double mjd) => TimeScaleConversions.LeapSecondsAtUtc(ModifiedJulianDateOrigin.AddDays(mjd)).TotalSeconds;

    private static Time DateOfMjd(double mjd) => new(ModifiedJulianDateOrigin.AddDays(mjd), TimeScale.UTC);

    // The text of the columns [first, last] (1-based) of a line, trimmed; empty when the line ends before them
    private static string Field(string line, int first, int last)
    {
        if (line.Length < first)
        {
            return string.Empty;
        }

        return line.Substring(first - 1, System.Math.Min(last, line.Length) - first + 1).Trim();
    }

    private static char Flag(string line, int column) => line.Length >= column ? line[column - 1] : ' ';

    private static double Number(string line, int lineNumber, int first, int last, string name)
    {
        string field = Field(line, first, last);
        if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
        {
            throw new FormatException($"Line {lineNumber}, columns {first} to {last} ({name}): '{field}' is not a number.");
        }

        return value;
    }

    // The date of columns 1 to 6 (two-digit year, 1900 + yy up to MJD 51543, 2000 + yy from 51544) must be the day of the MJD
    private static void CheckDate(string line, int lineNumber, double mjd)
    {
        if (mjd != System.Math.Floor(mjd) || mjd < 0.0 || mjd > 2973483.0)
        {
            throw new FormatException($"Line {lineNumber}, columns 8 to 15 (MJD): {mjd.ToString(CultureInfo.InvariantCulture)} is not a day of the calendar.");
        }

        var day = ModifiedJulianDateOrigin.AddDays(mjd);
        string date = Field(line, 1, 6);
        bool parsed = int.TryParse(Field(line, 1, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int year)
                      & int.TryParse(Field(line, 3, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out int month)
                      & int.TryParse(Field(line, 5, 6), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dayOfMonth);
        year += mjd <= 51543.0 ? 1900 : 2000;
        if (!parsed || year != day.Year || month != day.Month || dayOfMonth != day.Day)
        {
            throw new FormatException(
                $"Line {lineNumber}, columns 1 to 6 (date): '{date}' is not the day of MJD {mjd.ToString(CultureInfo.InvariantCulture)}, {day:yyyy-MM-dd}.");
        }
    }
}
