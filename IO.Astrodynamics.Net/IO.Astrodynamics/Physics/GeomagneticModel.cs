// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The main magnetic field of the Earth from a generation of the International Geomagnetic Reference Field (IGRF) of
/// IAGA's Working Group V-MOD: the Gauss coefficients of its 5-year epochs and the secular variation of its last, read
/// from the coefficient table IAGA and NCEI publish for each generation (<c>igrfNNcoeffs.txt</c>; #1001, design PR #1005,
/// decided by S. Guillet, 2026-12-17).
/// </summary>
/// <remarks>
/// <para>
/// <b>Model.</b> The potential V = a Σₙ Σₘ (a/r)ⁿ⁺¹ (gₙᵐ cos mφ + hₙᵐ sin mφ) Pₙᵐ(cos θ), Pₙᵐ Schmidt quasi-normalised,
/// a = 6371.2 km, B = −∇V, at the geocentric radius r, colatitude θ and east longitude φ of the position in the Earth's
/// body-fixed frame. Between two epochs the coefficients are interpolated linearly in decimal years; after the last one
/// they follow its secular variation, to the end of <see cref="Coverage"/>, five years after it. IGRF-14: Beggan, C.D.,
/// Kloss, C., Amblard, P. et al., International Geomagnetic Reference Field: the fourteenth generation, Earth Planets
/// Space 78, 127 (2026), doi:10.1186/s40623-025-02360-0 (licence and citation confirmed by S. Guillet, 2026-12-17).
/// </para>
/// <para>
/// <b>Time.</b> An epoch is taken as the calendar decimal year of its UTC label, the year plus its elapsed days over the
/// days of that year (366 in a leap year), as the IGRF programs take "years A.D."; a label inside a leap second is the
/// second before it (LS1), a change of 3e-8 nT.
/// </para>
/// <para>
/// <b>Data.</b> Nothing is embedded: the user loads the file of the generation they choose, so that a new release never
/// changes a result silently (decided by S. Guillet, 2026-12-17). The library reads no network.
/// </para>
/// <para>
/// <b>Domain.</b> The IGRF represents the field of the Earth's core: the crustal field (hundreds of nT at the surface)
/// and the external fields (tens to thousands of nT in a magnetic storm, dominant beyond a few Earth radii) are not in
/// it. A position below 3485 km from the centre, the radius of the core, is refused.
/// </para>
/// <para>Immutable once read: one instance serves any number of calls on any thread.</para>
/// </remarks>
public sealed class GeomagneticModel
{
    // The reference radius of the IGRF, 6371.2 km, in m
    internal const double ReferenceRadius = 6371200.0;

    // The smallest distance from the centre of the Earth the model accepts, 3485 km in m: the radius of the core
    internal const double MinimumRadius = 3485000.0;

    private const double NanoTesla = 1e-9;

    // The highest degree a table may hold: the synthesis keeps its Legendre functions on the stack (IGRF-14: 13)
    internal const int MaximumTableDegree = 100;
    private static readonly Regex GenerationPattern = new(@"(\d+)(?:st|nd|rd|th)\s+Generation", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly double[] _epochs; // decimal years
    private readonly double[][] _g; // [epoch][index(n, m)], T
    private readonly double[][] _h;
    private readonly double[] _gRate; // T/year after the last epoch
    private readonly double[] _hRate;

    private GeomagneticModel(string name, int maximumDegree, double[] epochs, double[][] g, double[][] h, double[] gRate, double[] hRate)
    {
        Name = name;
        MaximumDegree = maximumDegree;
        _epochs = epochs;
        _g = g;
        _h = h;
        _gRate = gRate;
        _hRate = hRate;
        Coverage = new Window(DecimalYearToUtc(epochs[0]), DecimalYearToUtc(epochs[^1] + 5.0));
    }

    /// <summary>The name of the generation, "IGRF-14", read from the header of the file ("IGRF" when it names none).</summary>
    public string Name { get; }

    /// <summary>The highest degree of the coefficients, 13 for IGRF-14.</summary>
    public int MaximumDegree { get; }

    /// <summary>
    /// The span of the model, in UTC: its first epoch to five years after its last (the reach of its secular variation),
    /// 1900-01-01 to 2030-01-01 for IGRF-14, both included. An epoch outside it throws.
    /// </summary>
    public Window Coverage { get; }

    /// <summary>
    /// The datum of the IGRF programs, <see cref="ReferenceEllipsoid.Wgs84"/>: the datum of the north, east and down
    /// components of a position given without one.
    /// </summary>
    public ReferenceEllipsoid Datum => ReferenceEllipsoid.Wgs84;

    /// <summary>Reads the coefficient table of a generation of the IGRF (<c>igrfNNcoeffs.txt</c>).</summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FormatException">The file does not hold a table of the format (see <see cref="Parse(TextReader)"/>).</exception>
    /// <exception cref="IOException">The file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    public static GeomagneticModel Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var reader = File.OpenText(path);
        return Parse(reader);
    }

    /// <summary>Reads the text of the coefficient table of a generation of the IGRF.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text does not hold a table of the format (see <see cref="Parse(TextReader)"/>).</exception>
    public static GeomagneticModel Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Parse(new StringReader(text));
    }

    /// <summary>
    /// Reads a reader of the text of the coefficient table of a generation of the IGRF, to its end: lines starting with
    /// <c>#</c> (the first naming the generation), a line of column titles, the line <c>g/h n m</c> followed by the epochs
    /// (decimal years, 5 years apart) and a title for the secular variation, then one line per coefficient: <c>g</c> or
    /// <c>h</c>, the degree n, the order m, its value at each epoch (nT) and its secular variation (nT/year).
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="FormatException">No line of epochs, epochs that are not numbers 5 years apart in increasing order,
    /// a line of coefficients of another number of fields, a kind other than g and h, a degree below 1, an order outside
    /// [0, n], an h of order 0, a value that is not a finite number, a coefficient given twice, a g or an h missing for an
    /// (n, m) up to the highest degree, or no coefficient; the message names the line.</exception>
    public static GeomagneticModel Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        string name = "IGRF";
        double[] epochs = null;
        var values = new Dictionary<(char Kind, int N, int M), double[]>();
        int maximumDegree = 0;
        int lineNumber = 0;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            var trimmed = line.Trim().TrimStart('\uFEFF');
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed[0] == '#')
            {
                var match = GenerationPattern.Match(trimmed);
                if (name == "IGRF" && match.Success)
                {
                    name = "IGRF-" + match.Groups[1].Value;
                }

                continue;
            }

            var fields = trimmed.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (epochs == null)
            {
                if (fields.Length >= 3 && fields[0] == "g/h" && fields[1] == "n" && fields[2] == "m")
                {
                    epochs = ReadEpochs(fields, lineNumber);
                }

                // Lines before the line of epochs are titles (c/s deg ord IGRF ...)
                continue;
            }

            if (fields.Length != epochs.Length + 4)
            {
                throw Error(lineNumber, $"{fields.Length} fields, where a coefficient has {epochs.Length + 4} (g or h, n, m, {epochs.Length} epochs, the secular variation)");
            }

            if (fields[0] != "g" && fields[0] != "h")
            {
                throw Error(lineNumber, $"the kind '{fields[0]}' is neither g nor h");
            }

            if (!int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > MaximumTableDegree)
            {
                throw Error(lineNumber, $"the degree '{fields[1]}' is not a whole number from 1 to {MaximumTableDegree}");
            }

            if (!int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m > n)
            {
                throw Error(lineNumber, $"the order '{fields[2]}' is not a whole number in [0, {n}]");
            }

            if (fields[0] == "h" && m == 0)
            {
                throw Error(lineNumber, "an h coefficient has order 1 or more");
            }

            var row = new double[epochs.Length + 1];
            for (int i = 0; i < row.Length; i++)
            {
                if (!double.TryParse(fields[3 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out row[i]) || !double.IsFinite(row[i]))
                {
                    throw Error(lineNumber, $"the value '{fields[3 + i]}' is not a finite number");
                }
            }

            if (!values.TryAdd((fields[0][0], n, m), row))
            {
                throw Error(lineNumber, $"{fields[0]} of degree {n} and order {m} is given twice");
            }

            maximumDegree = System.Math.Max(maximumDegree, n);
        }

        if (epochs == null)
        {
            throw Error(lineNumber, "no line 'g/h n m' of the epochs");
        }

        if (values.Count == 0)
        {
            throw Error(lineNumber, "no coefficient");
        }

        // Every (n, m) up to the highest degree, g and h of order 1 or more: checked before the arrays are built
        int count = Index(maximumDegree, maximumDegree) + 1;
        if (values.Count != count + count - maximumDegree)
        {
            throw Error(lineNumber, MissingCoefficient(values, maximumDegree));
        }

        var g = new double[epochs.Length][];
        var h = new double[epochs.Length][];
        for (int e = 0; e < epochs.Length; e++)
        {
            g[e] = new double[count];
            h[e] = new double[count];
        }

        var gRate = new double[count];
        var hRate = new double[count];
        for (int n = 1; n <= maximumDegree; n++)
        {
            for (int m = 0; m <= n; m++)
            {
                var gRow = values[('g', n, m)];
                var hRow = m > 0 ? values[('h', n, m)] : null;

                int k = Index(n, m);
                for (int e = 0; e < epochs.Length; e++)
                {
                    g[e][k] = gRow[e] * NanoTesla;
                    h[e][k] = hRow is null ? 0.0 : hRow[e] * NanoTesla;
                }

                gRate[k] = gRow[epochs.Length] * NanoTesla;
                hRate[k] = hRow is null ? 0.0 : hRow[epochs.Length] * NanoTesla;
            }
        }

        return new GeomagneticModel(name, maximumDegree, epochs, g, h, gRate, hRate);
    }

    /// <summary>Reads a coefficient table of a generation of the IGRF, as <see cref="Load"/>, or returns false.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>False for a null path, a file that cannot be read or that does not hold a table of the format.</returns>
    public static bool TryLoad(string path, [NotNullWhen(true)] out GeomagneticModel result)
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

    /// <summary>Reads the text of a coefficient table, as <see cref="Parse(string)"/>, or returns false.</summary>
    /// <param name="text">The text.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>False for a null text or a text that does not hold a table of the format.</returns>
    public static bool TryParse([NotNullWhen(true)] string text, [NotNullWhen(true)] out GeomagneticModel result)
    {
        result = null;
        return text is not null && TryParse(new StringReader(text), out result);
    }

    /// <summary>Reads a reader of the text of a coefficient table, as <see cref="Parse(TextReader)"/>, or returns false.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>False for a null reader or a text that does not hold a table of the format.</returns>
    public static bool TryParse(TextReader reader, [NotNullWhen(true)] out GeomagneticModel result)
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

    /// <summary>
    /// The field at a position of the Earth in its body-fixed frame; any realisation of an Earth-fixed frame gives the same
    /// field to 0.003 nT. No data provider is read: only <see cref="MagneticField.Frame"/> and
    /// <see cref="MagneticField.ToFrame"/> read the Earth's frame.
    /// </summary>
    /// <param name="position">The position, m, in the Earth's body-fixed frame.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="datum">The datum of the north, east and down components; null: <see cref="Datum"/>, WGS84.</param>
    /// <returns>The field.</returns>
    /// <exception cref="ArgumentException">A component of <paramref name="position"/> is not finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The position is below 3485 km.</exception>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public MagneticField GetField(in Vector3 position, in Time epoch, ReferenceEllipsoid datum = null)
    {
        if (!(double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z)))
        {
            throw new ArgumentException("The position must be finite.", nameof(position));
        }

        CheckRadius(position.Magnitude(), nameof(position));
        datum ??= Datum;
        var coordinates = datum.ToPlanetodetic(position);
        return Field(position, coordinates, epoch);
    }

    /// <summary>The field at geodetic coordinates of the Earth, on the datum they carry.</summary>
    /// <param name="coordinates">The coordinates; a null <see cref="Planetodetic.Datum"/> is <see cref="Datum"/>, WGS84. At
    /// a pole, north is the direction of the meridian of their longitude.</param>
    /// <param name="epoch">The epoch.</param>
    /// <returns>The field.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A latitude not finite or outside [−π/2, π/2], a longitude or an
    /// altitude not finite, or a point below 3485 km (<c>coordinates</c>).</exception>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public MagneticField GetField(in Planetodetic coordinates, in Time epoch)
    {
        ReferenceEllipsoid.CheckCoordinates(coordinates, nameof(coordinates));
        var stamped = coordinates.Datum is null ? coordinates with { Datum = Datum } : coordinates;
        var position = stamped.Datum.ToCartesianCoordinates(stamped);
        CheckRadius(position.Magnitude(), nameof(coordinates));
        return Field(position, stamped, epoch);
    }

    /// <summary>The centred dipole of an epoch: the terms of degree 1.</summary>
    /// <param name="epoch">The epoch.</param>
    /// <returns>The dipole.</returns>
    /// <exception cref="InvalidOperationException">The epoch is outside <see cref="Coverage"/>.</exception>
    public GeomagneticDipole GetDipole(in Time epoch)
    {
        var (g, h) = Coefficients(epoch);
        return new GeomagneticDipole(epoch, g[Index(1, 0)], g[Index(1, 1)], h[Index(1, 1)]);
    }

    private MagneticField Field(in Vector3 position, in Planetodetic coordinates, in Time epoch)
    {
        var (g, h) = Coefficients(epoch);
        double r = position.Magnitude();
        double rho = System.Math.Sqrt(position.X * position.X + position.Y * position.Y);
        double cosTheta = position.Z / r;
        double sinTheta = rho / r;

        // The longitude of the coordinates: on the polar axis, the meridian along which north is taken (the limit of
        // the field along it is continuous; BGS's calculator takes the same)
        double cosPhi = System.Math.Cos(coordinates.Longitude);
        double sinPhi = System.Math.Sin(coordinates.Longitude);

        var (br, bTheta, bPhi) = Synthesis(g, h, MaximumDegree, r, cosTheta, sinTheta, cosPhi, sinPhi);

        // r̂, θ̂, φ̂ of the position in the body-fixed frame
        var rHat = position / r;
        var thetaHat = new Vector3(cosTheta * cosPhi, cosTheta * sinPhi, -sinTheta);
        var phiHat = new Vector3(-sinPhi, cosPhi, 0.0);
        var vector = rHat * br + thetaHat * bTheta + phiHat * bPhi;

        // The local frame of the geodetic normal of the coordinates
        double sinLat = System.Math.Sin(coordinates.Latitude);
        double cosLat = System.Math.Cos(coordinates.Latitude);
        var north = new Vector3(-sinLat * cosPhi, -sinLat * sinPhi, cosLat);
        var down = new Vector3(-cosLat * cosPhi, -cosLat * sinPhi, -sinLat);
        double bNorth = vector.Dot(north);
        double bEast = vector.Dot(phiHat);
        double bDown = vector.Dot(down);

        // Centred dipole coordinates (Laundal and Richmond, Space Sci. Rev. 206, 2017, §3.1, to be verified by S. Guillet):
        // z along the boreal pole of the dipole, y = ẑ × z / |ẑ × z|, x = y × z, the prime meridian the half-plane of the
        // geographic south pole
        var dipole = new GeomagneticDipole(epoch, g[Index(1, 0)], g[Index(1, 1)], h[Index(1, 1)]);
        var (axisX, axisY, axisZ) = dipole.Axes();
        double geomagneticLatitude = System.Math.Asin(System.Math.Clamp(rHat.Dot(axisZ), -1.0, 1.0));
        double geomagneticLongitude = System.Math.Atan2(rHat.Dot(axisY), rHat.Dot(axisX));

        return new MagneticField(epoch, position, vector, coordinates, bNorth, bEast, bDown, geomagneticLatitude,
            Angles.HalfOpen(geomagneticLongitude));
    }

    // B_r, B_θ, B_φ (T) of the coefficients at r (m), θ and φ. Schmidt quasi-normalised Pₙᵐ and dPₙᵐ/dθ by the recursions
    // of the Gauss-normalised functions times the Schmidt factors; on the polar axis Pₙᵐ / sin θ takes its limit
    // dPₙᵐ/dθ / cos θ (non-zero for m = 1 only).
    internal static (double Br, double BTheta, double BPhi) Synthesis(double[] g, double[] h, int maximumDegree, double r,
        double cosTheta, double sinTheta, double cosPhi, double sinPhi)
    {
        int size = maximumDegree + 1;
        Span<double> p = stackalloc double[size * size];
        Span<double> dp = stackalloc double[size * size];
        Span<double> cosM = stackalloc double[size];
        Span<double> sinM = stackalloc double[size];
        cosM[0] = 1.0;
        sinM[0] = 0.0;
        for (int m = 1; m < size; m++)
        {
            cosM[m] = cosM[m - 1] * cosPhi - sinM[m - 1] * sinPhi;
            sinM[m] = sinM[m - 1] * cosPhi + cosM[m - 1] * sinPhi;
        }

        p[0] = 1.0;
        dp[0] = 0.0;
        double ratio = ReferenceRadius / r;
        double power = ratio * ratio;
        double br = 0.0, bTheta = 0.0, bPhi = 0.0;
        double schmidtZonal = 1.0;
        for (int n = 1; n < size; n++)
        {
            power *= ratio;
            schmidtZonal *= (2.0 * n - 1.0) / n;
            double schmidt = schmidtZonal;
            for (int m = 0; m <= n; m++)
            {
                int k = n * size + m;
                if (n == m)
                {
                    int j = (n - 1) * size + (m - 1);
                    p[k] = sinTheta * p[j];
                    dp[k] = sinTheta * dp[j] + cosTheta * p[j];
                }
                else
                {
                    int j1 = (n - 1) * size + m;
                    double kappa = n > 1 ? ((n - 1.0) * (n - 1.0) - (double)m * m) / ((2.0 * n - 1.0) * (2.0 * n - 3.0)) : 0.0;
                    double p2 = n > 1 && m <= n - 2 ? p[(n - 2) * size + m] : 0.0;
                    double dp2 = n > 1 && m <= n - 2 ? dp[(n - 2) * size + m] : 0.0;
                    p[k] = cosTheta * p[j1] - kappa * p2;
                    dp[k] = cosTheta * dp[j1] - sinTheta * p[j1] - kappa * dp2;
                }

                if (m > 0)
                {
                    schmidt *= System.Math.Sqrt((n - m + 1.0) * (m == 1 ? 2.0 : 1.0) / (n + m));
                }

                double pn = p[k] * schmidt;
                double dpn = dp[k] * schmidt;
                int index = Index(n, m);
                double gc = g[index] * cosM[m] + h[index] * sinM[m];
                br += (n + 1) * power * gc * pn;
                bTheta -= power * gc * dpn;
                if (m > 0)
                {
                    double q = sinTheta != 0.0 ? pn / sinTheta : dpn / cosTheta;
                    bPhi += power * m * (g[index] * sinM[m] - h[index] * cosM[m]) * q;
                }
            }
        }

        return (br, bTheta, bPhi);
    }

    // The coefficients at an epoch: linear between the epochs, the secular variation after the last
    private (double[] G, double[] H) Coefficients(in Time epoch)
    {
        CheckCoverage(epoch);

        double year = DecimalYear(epoch);
        int count = _gRate.Length;
        var g = new double[count];
        var h = new double[count];
        int last = _epochs.Length - 1;
        if (year >= _epochs[last])
        {
            double dt = year - _epochs[last];
            for (int k = 0; k < count; k++)
            {
                g[k] = _g[last][k] + dt * _gRate[k];
                h[k] = _h[last][k] + dt * _hRate[k];
            }

            return (g, h);
        }

        int i = System.Math.Clamp((int)System.Math.Floor((year - _epochs[0]) / 5.0), 0, last - 1);
        double t = (year - _epochs[i]) / 5.0;
        for (int k = 0; k < count; k++)
        {
            g[k] = (1.0 - t) * _g[i][k] + t * _g[i + 1][k];
            h[k] = (1.0 - t) * _h[i][k] + t * _h[i + 1][k];
        }

        return (g, h);
    }

    // An epoch outside the coverage throws, before anything else is read
    internal void CheckCoverage(in Time epoch)
    {
        if (epoch < Coverage.StartDate || epoch > Coverage.EndDate)
        {
            throw new InvalidOperationException(
                $"The epoch {epoch} is outside the coverage of {Name}, {Coverage.StartDate} to {Coverage.EndDate}.");
        }
    }

    // The calendar decimal year of the UTC label of an epoch (inside a leap second, the second before)
    internal static double DecimalYear(in Time epoch)
    {
        var utc = epoch.ToUtc().DateTime;
        var start = new DateTime(utc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var next = start.AddYears(1);
        return utc.Year + (double)(utc - start).Ticks / (next - start).Ticks;
    }

    private static Time DecimalYearToUtc(double year)
    {
        int whole = (int)System.Math.Floor(year);
        var start = new DateTime(whole, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var ticks = (long)System.Math.Round((year - whole) * (start.AddYears(1) - start).Ticks);
        return new Time(start.AddTicks(ticks), TimeScale.UTC);
    }

    private static void CheckRadius(double radius, string parameterName)
    {
        if (radius < MinimumRadius)
        {
            throw new ArgumentOutOfRangeException(parameterName, radius,
                $"The position is {radius.ToString("R", CultureInfo.InvariantCulture)} m from the centre of the Earth, below the radius of its core, {MinimumRadius.ToString(CultureInfo.InvariantCulture)} m, where the model does not represent the field.");
        }
    }

    // The first coefficient missing from a table of a highest degree
    private static string MissingCoefficient(Dictionary<(char Kind, int N, int M), double[]> values, int maximumDegree)
    {
        for (int n = 1; n <= maximumDegree; n++)
        {
            for (int m = 0; m <= n; m++)
            {
                if (!values.ContainsKey(('g', n, m)))
                {
                    return $"g of degree {n} and order {m} is missing";
                }

                if (m > 0 && !values.ContainsKey(('h', n, m)))
                {
                    return $"h of degree {n} and order {m} is missing";
                }
            }
        }

        return "a coefficient is missing";
    }

    // The index of (n, m), n from 1, in the arrays of coefficients
    private static int Index(int n, int m) => n * (n + 1) / 2 + m - 1;

    private static FormatException Error(int lineNumber, string message) =>
        new($"Line {lineNumber.ToString(CultureInfo.InvariantCulture)} of the IGRF coefficient table: {message}.");

    private static double[] ReadEpochs(string[] fields, int lineNumber)
    {
        // g/h n m e1 ... eN sv: the last field titles the secular variation
        if (fields.Length < 5)
        {
            throw Error(lineNumber, "no epoch");
        }

        var epochs = new double[fields.Length - 4];

        for (int i = 0; i < epochs.Length; i++)
        {
            if (!double.TryParse(fields[3 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out epochs[i]) || !double.IsFinite(epochs[i]))
            {
                throw Error(lineNumber, $"the epoch '{fields[3 + i]}' is not a number");
            }

            if (i > 0 && epochs[i] != epochs[i - 1] + 5.0)
            {
                throw Error(lineNumber, $"the epoch {fields[3 + i]} does not follow {fields[2 + i]} by 5 years");
            }
        }

        return epochs;
    }
}
