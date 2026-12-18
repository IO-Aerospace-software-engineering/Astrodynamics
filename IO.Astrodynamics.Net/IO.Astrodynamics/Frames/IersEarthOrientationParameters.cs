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
/// <c>.daily</c>) of the IERS Rapid Service/Prediction Centre at USNO: the polar motion x_p, y_p, UT1 − UTC and the
/// celestial pole offsets dX, dY of IERS Bulletin A, daily, with their predictions (#340, #993), plus the sub-daily
/// variations of the IERS Conventions 2010.
/// </summary>
/// <remarks>
/// <para>
/// Columns read (1-based, from the readme of the file): the date (1 to 6), the MJD (8 to 15), the I/P flag of the pole
/// (17), x_p (19 to 27) and y_p (38 to 46) in arcseconds, the I/P flag of UT1 (58), UT1 − UTC (59 to 68) in seconds, and
/// the celestial pole offsets dX (98 to 106) and dY (117 to 125) in milliarcseconds (#993). The Bulletin B columns are
/// not read: before 2023 they are further from the IERS 20 C04 series than Bulletin A, and their offsets before 1984 are
/// of another reference (design of #993, decided by S. Guillet, 2026-12-17). Rows without the three values of the pole
/// and UT1 before the first day (blank lines) are skipped, a byte order mark is ignored, and the series ends at the first
/// row after it that lacks one of the three values (the blank tail past the predictions): a later row with values is
/// refused.
/// </para>
/// <para>
/// The offsets are read as given, relative to IAU 2006/2000A, as those of 20 C04 (the readme of the file labels them
/// "wrt IAU2000A Nutation"; the data match C04's without conversion, design of #993; the reference confirmed by
/// S. Guillet, 2026-12-18). They end before the pole and UT1 (90 days after the last observed day, against a year): past their last
/// day the last value is held, before their first day the first, so <see cref="Coverage"/> stays that of the pole and
/// UT1. A row with one offset and not the other, a day with offsets after a day without them, or fewer than 4 days of
/// offsets is refused; so is an offset above 20 mas, which no <c>finals2000A</c> file holds (8.7 mas at most since 1973)
/// and which marks a <c>finals.all</c> file (IAU 1980), whose same columns hold the nutation corrections dψ, dε, up to
/// 125 mas: a <c>finals.all</c> file is not read (#993).
/// </para>
/// <para>
/// Between the daily values, x_p, y_p, UT1 − TAI, dX and dY are interpolated by Lagrange's polynomial of 4 points, two on
/// each side, the window shifted inward in the first and last interval (the window of the IERS program <c>interp.f</c>).
/// UT1 − UTC is read as UT1 − TAI, the TAI − UTC of the library's leap second table removed at each node and that of the
/// epoch added back, so that a leap second does not enter the interpolation (interpolating UT1 − UTC itself across one is
/// up to 0.97 s off, 450 m at the equator).
/// </para>
/// <para>
/// The values returned include the sub-daily variations the daily series leave out (IERS Conventions 2010, Eq. 5.11,
/// §5.5.1.1, §5.5.3.1; #993): the diurnal and semi-diurnal ocean tides of x_p, y_p and UT1 (Tables 8.2a, 8.2b, 8.3a and
/// 8.3b, the 71 terms of <c>interp.f</c>'s <c>PMUT1_OCEANS</c>), the diurnal libration of the pole (Table 5.1a,
/// <c>PM_GRAVI</c>) and the libration of UT1 (Table 5.1b, the Conventions' <c>UTLIBR</c>), added after the interpolation
/// as <c>interp.f</c> adds them, at the UTC MJD of the interpolation: up to 0.95 mas in the pole and 90 µs in UT1, 4.8 cm
/// on the ground (RMS 1.7 cm). Their coefficients are those of the IERS routines (licence of the IERS Conventions
/// software and of <c>interp.f</c> for this use confirmed by S. Guillet, 2026-12-17).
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
    private const double MilliarcsecondsToRadians = ArcsecondsToRadians / 1000.0;

    // No finals2000A file holds an offset above 8.7 mas (1973 to 2027); the dψ of a finals.all file reaches 125 mas
    private const double MaximumOffset = 20.0;
    private static readonly DateTime ModifiedJulianDateOrigin = new(1858, 11, 17, 0, 0, 0, DateTimeKind.Utc);

    // A jump of UT1 − TAI larger than this between two days is a leap second the library's table does not hold
    private const double MaximumDailyChangeOfUt1MinusTai = 0.5;

    private readonly double _firstMjd;
    private readonly double[] _xp;
    private readonly double[] _yp;
    private readonly double[] _ut1MinusTai;

    // The offsets of the days firstOffsetDay to firstOffsetDay + dx.Length - 1 of the series; empty for a file without any
    private readonly int _firstOffsetDay;
    private readonly double[] _dx;
    private readonly double[] _dy;

    private IersEarthOrientationParameters(double firstMjd, double[] xp, double[] yp, double[] ut1MinusTai, int firstOffsetDay,
        double[] dx, double[] dy, Time? predictionStart)
    {
        _firstMjd = firstMjd;
        _xp = xp;
        _yp = yp;
        _ut1MinusTai = ut1MinusTai;
        _firstOffsetDay = firstOffsetDay;
        _dx = dx;
        _dy = dy;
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
    /// (a leap second the library's table does not hold), or fewer than 4 days; a row with dX and not dY or the reverse, a
    /// day with offsets after a day of the series without them, fewer than 4 days of offsets, or an offset above 20 mas (a
    /// <c>finals.all</c> file, whose columns hold dψ, dε of IAU 1980); the message names the line and the field.</exception>
    public static IersEarthOrientationParameters Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var xp = new List<double>();
        var yp = new List<double>();
        var ut1MinusTai = new List<double>();
        var dx = new List<double>();
        var dy = new List<double>();
        int firstOffsetDay = 0;
        bool offsetsEnded = false;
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

            ReadOffsets(line, lineNumber, xp.Count, dx, dy, ref firstOffsetDay, ref offsetsEnded);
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

        if (dx.Count is > 0 and < 4)
        {
            throw new FormatException($"The text holds {dx.Count} days of dX, dY: the interpolation needs 4 at least.");
        }

        return new IersEarthOrientationParameters(firstMjd, xp.ToArray(), yp.ToArray(), ut1MinusTai.ToArray(), firstOffsetDay,
            dx.ToArray(), dy.ToArray(), predictionStart);
    }

    // The offsets of a day of the series (its index), in radians: the days that hold them must follow each other
    private static void ReadOffsets(string line, int lineNumber, int day, List<double> dx, List<double> dy, ref int firstOffsetDay,
        ref bool offsetsEnded)
    {
        string dxField = Field(line, 98, 106), dyField = Field(line, 117, 125);
        if (dxField.Length == 0 && dyField.Length == 0)
        {
            offsetsEnded = dx.Count > 0;
            return;
        }

        if (dxField.Length == 0 || dyField.Length == 0)
        {
            throw new FormatException($"Line {lineNumber}: {(dxField.Length == 0 ? "dY without dX" : "dX without dY")}, columns 98 to 106 and 117 to 125.");
        }

        if (offsetsEnded)
        {
            throw new FormatException($"Line {lineNumber}: a day with dX, dY after a day of the series without them.");
        }

        double x = Number(line, lineNumber, 98, 106, "dX");
        double y = Number(line, lineNumber, 117, 125, "dY");
        if (System.Math.Abs(x) > MaximumOffset || System.Math.Abs(y) > MaximumOffset)
        {
            throw new FormatException(
                $"Line {lineNumber}, columns 98 to 125: an offset of {System.Math.Max(System.Math.Abs(x), System.Math.Abs(y)).ToString(CultureInfo.InvariantCulture)} mas, above the 20 mas of any finals2000A file: a finals.all file, whose columns hold dpsi, deps of IAU 1980; read a finals2000A file.");
        }

        if (dx.Count == 0)
        {
            firstOffsetDay = day;
        }

        dx.Add(x * MilliarcsecondsToRadians);
        dy.Add(y * MilliarcsecondsToRadians);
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
    /// <returns>UT1 − UTC (s): the interpolated UT1 − TAI plus the TAI − UTC of the epoch, plus the sub-daily ocean tide and
    /// libration terms of UT1.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetDeltaUT1(Time utcEpoch) => Read(utcEpoch).DeltaUt1;

    /// <summary>
    /// The polar motion x_p in radians at the epoch, converted to UTC whatever its scale.
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>x_p (rad): the interpolated value plus the sub-daily ocean tide and libration terms.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetXp(Time utcEpoch) => Read(utcEpoch).Xp;

    /// <summary>
    /// The polar motion y_p in radians at the epoch, converted to UTC whatever its scale.
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>y_p (rad): the interpolated value plus the sub-daily ocean tide and libration terms.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetYp(Time utcEpoch) => Read(utcEpoch).Yp;

    /// <summary>
    /// The celestial pole offset dX in radians at the epoch, converted to UTC whatever its scale: Bulletin A's, relative to
    /// IAU 2006/2000A, the last value held past the last day of the offsets and the first before the first (#993).
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>dX (rad); 0 for a file without offsets.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetDX(Time utcEpoch) => Read(utcEpoch).DX;

    /// <summary>
    /// The celestial pole offset dY in radians at the epoch, converted to UTC whatever its scale: Bulletin A's, relative to
    /// IAU 2006/2000A, the last value held past the last day of the offsets and the first before the first (#993).
    /// </summary>
    /// <param name="utcEpoch">The epoch.</param>
    /// <returns>dY (rad); 0 for a file without offsets.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public double GetDY(Time utcEpoch) => Read(utcEpoch).DY;

    /// <summary>
    /// The five values of an epoch, the sub-daily terms evaluated once; each public getter returns one of them, bit for bit.
    /// </summary>
    internal EarthOrientationValues Read(Time utcEpoch)
    {
        var utc = utcEpoch.ConvertTo(TimeScale.UTC).DateTime;
        CheckCoverage(utcEpoch);
        double mjd = (utc - ModifiedJulianDateOrigin).Ticks / (double)TimeSpan.TicksPerDay;
        double position = mjd - _firstMjd;
        IersSubdailyTerms.Evaluate(mjd, out double xpTide, out double ypTide, out double ut1Tide);
        double dx = 0.0, dy = 0.0;
        if (_dx.Length > 0)
        {
            double offsetPosition = System.Math.Clamp(position - _firstOffsetDay, 0.0, _dx.Length - 1);
            dx = Interpolate(_dx, offsetPosition);
            dy = Interpolate(_dy, offsetPosition);
        }

        return new EarthOrientationValues(
            Interpolate(_xp, position) + xpTide,
            Interpolate(_yp, position) + ypTide,
            Interpolate(_ut1MinusTai, position) + TimeScaleConversions.LeapSecondsAtUtc(utc).TotalSeconds + ut1Tide,
            dx,
            dy);
    }

    private void CheckCoverage(Time epoch)
    {
        if (!Coverage.Contains(epoch))
        {
            throw new InvalidOperationException(
                $"The epoch {epoch} is outside the Earth orientation parameters, {Coverage.StartDate} to {Coverage.EndDate}: load a file that covers it.");
        }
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
