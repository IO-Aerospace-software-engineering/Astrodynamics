// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// A geoid (or quasi-geoid) model of the Earth read from a grid of the ISG 2.0 format of the International Service for the
/// Geoid (#998): the undulation N of the geoid above the reference ellipsoid of the model, at the nodes of a grid of
/// geodetic longitudes and latitudes, interpolated bicubically.
/// </summary>
/// <remarks>
/// <para>
/// The library embeds no geoid (decided by S. Guillet, 2026-12-17): the caller loads the grid of their choice, so the
/// accuracy of a result does not drift with a release. EGM2008 (NGA's 2.5′ grid, tide free, WGS84) is converted to ISG
/// by <c>tools/geoid_reference/geoid_measure.py isg</c>; the bicubic of that grid is within 1.0 mm RMS and 2.2 cm of NGA's
/// 1′ grid, that of its nodes every 15′ within 5.6 cm RMS and 1.65 m (<c>docs/reference/geoid.md</c>).
/// </para>
/// <para>
/// What is read (ISG format v2.0, 2020-06-25, confirmed by S. Guillet, 2026-12-18): a grid (<c>data format</c>) of geodetic
/// coordinates (<c>coord type</c>) in degrees or dms (<c>coord units</c>), of undulations in meters (<c>data units</c>),
/// ordered from north to south and west to east (<c>data ordering</c>), on WGS84 or GRS80 (<c>ref ellipsoid</c>), in a
/// tide system the header names (<c>tide system</c>); <c>nodata</c> marks the knots without a value; the values of a row
/// separated by blanks (the format allows no tabs). An extent of nrows − 1 steps is a grid of nodes, the rule of the
/// format; one of nrows steps a grid of cells, its nodes their centres (Example 1 of the format). Anything else is a
/// <see cref="FormatException"/> naming its line.
/// </para>
/// <para>Immutable once read: one instance serves any number of reads on any thread.</para>
/// </remarks>
public sealed partial class GeoidModel
{
    private readonly float[][] _values;    // the rows, row 0 at the northernmost nodes, column 0 at the westernmost
    private readonly int _rows;
    private readonly int _columns;         // columns stored
    private readonly int _period;          // columns in 360°, for a global grid; 0 for a regional one
    private readonly double _latitudeMax;  // deg, the latitude of the northernmost nodes
    private readonly double _longitudeMin; // deg, the longitude of the westernmost nodes
    private readonly double _step;         // deg, the latitude step
    private readonly double _stepLongitude; // deg, the longitude step

    private GeoidModel(string name, Coordinates.ReferenceEllipsoid datum, TideSystem tideSystem, bool isQuasiGeoid, string referenceFrame,
        string heightDatum, float[][] values, int rows, int columns, double latitudeMax, double longitudeMin, double step,
        double stepLongitude, int period)
    {
        Name = name;
        Datum = datum;
        TideSystem = tideSystem;
        IsQuasiGeoid = isQuasiGeoid;
        ReferenceFrame = referenceFrame;
        HeightDatum = heightDatum;
        _values = values;
        _rows = rows;
        _columns = columns;
        _latitudeMax = latitudeMax;
        _longitudeMin = longitudeMin;
        _step = step;
        _stepLongitude = stepLongitude;
        _period = period;
    }

    /// <summary>The name of the model, the ISG keyword <c>model name</c>.</summary>
    public string Name { get; }

    /// <summary>The tide system of the undulations, the ISG keyword <c>tide system</c>.</summary>
    public TideSystem TideSystem { get; }

    /// <summary>
    /// Whether the model is a quasi-geoid (ISG <c>data type</c> <c>quasi-geoid</c>): its undulations are height anomalies,
    /// and a height above it a normal height.
    /// </summary>
    public bool IsQuasiGeoid { get; }

    /// <summary>
    /// The reference frame of the coordinates of the model as its header writes it (ISG <c>ref frame</c>), or null when
    /// the header gives none (<c>---</c>). The library converts no frame: a model on another frame than the coordinates it
    /// is given (NAD83 or ETRS89 against ITRF or GNSS coordinates) is off by decimetres to metres.
    /// </summary>
    public string ReferenceFrame { get; }

    /// <summary>
    /// The height datum of a hybrid or geometric model as its header writes it (ISG <c>height datum</c>), the levelling
    /// system its heights belong to, or null when the header gives none (<c>---</c>).
    /// </summary>
    public string HeightDatum { get; }

    /// <summary>
    /// Reads a model from an ISG 2.0 file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FormatException">The file is not a grid the library reads, at its line (see
    /// <see cref="Parse(TextReader)"/>).</exception>
    /// <exception cref="IOException">The file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    /// <exception cref="UnauthorizedAccessException">The process may not read the file, as <see cref="File.OpenText"/>
    /// throws.</exception>
    public static GeoidModel Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var reader = File.OpenText(path);
        return Parse(reader);
    }

    /// <summary>
    /// Reads a model from the text of an ISG 2.0 file.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text is not a grid the library reads (see
    /// <see cref="Parse(TextReader)"/>).</exception>
    public static GeoidModel Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Parse(new StringReader(text));
    }

    /// <summary>
    /// Reads a model from a reader of the text of an ISG 2.0 file, read to its end.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="FormatException">No <c>begin_of_head</c> or <c>end_of_head</c>; a header line without a separator,
    /// a keyword repeated, a required keyword missing (<c>data type</c>, <c>data units</c>, <c>data format</c>,
    /// <c>ref ellipsoid</c>, <c>tide system</c>, <c>coord type</c>, <c>coord units</c>, the extent, the steps,
    /// <c>nrows</c>, <c>ncols</c>, <c>nodata</c>, <c>ISG format</c>); sparse data, projected coordinates, feet, another
    /// data ordering, another ellipsoid than WGS84 or GRS80, another tide system than the three, another format version
    /// than 2.0; an extent outside [−90°, 90°] or longer than 360°, steps not positive or that do not divide it, a
    /// <c>nrows</c> or <c>ncols</c> that does not match it; a data line that does not hold <c>ncols</c> numbers, a value
    /// that is not a number, more or fewer rows than <c>nrows</c>; the message names the line.</exception>
    public static GeoidModel Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return IsgReader.Read(reader);
    }

    /// <summary>
    /// Reads a model from a file, or returns false.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>Whether the file was read: false for a null path, a file that does not exist or a text that is not a grid the
    /// library reads, as <c>IersEarthOrientationParameters.TryLoad</c>.</returns>
    /// <exception cref="IOException">An existing file cannot be read, as <see cref="File.OpenText"/> throws.</exception>
    /// <exception cref="UnauthorizedAccessException">The process may not read the file, as <see cref="File.OpenText"/>
    /// throws.</exception>
    public static bool TryLoad(string path, [NotNullWhen(true)] out GeoidModel result)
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
    /// Reads a model from a text, or returns false.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>Whether the text is a grid the library reads; false for a null text.</returns>
    public static bool TryParse([NotNullWhen(true)] string text, [NotNullWhen(true)] out GeoidModel result)
    {
        result = null;
        return text != null && TryParse(new StringReader(text), out result);
    }

    /// <summary>
    /// Reads a model from a reader, read to its end, or returns false.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="result">The model, or null.</param>
    /// <returns>Whether the text is a grid the library reads; false for a null reader.</returns>
    public static bool TryParse([NotNullWhen(true)] TextReader reader, [NotNullWhen(true)] out GeoidModel result)
    {
        result = null;
        if (reader == null)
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
    /// Checks a longitude and a latitude given to a public member (the rule of #1002): a longitude not finite, a latitude
    /// outside [−π/2, π/2] or not finite throws <see cref="ArgumentOutOfRangeException"/> naming it.
    /// </summary>
    internal static void CheckAngles(double longitude, double latitude)
    {
        if (!double.IsFinite(longitude))
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "The longitude must be finite.");
        }

        if (!(latitude >= -Constants.HalfPi && latitude <= Constants.HalfPi))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "The latitude must be in [-pi/2, pi/2].");
        }
    }

    /// <summary>
    /// The undulation on the model's own ellipsoid at a longitude and a latitude on it (rad), or NaN where the model holds
    /// no value (outside a regional grid, a <c>nodata</c> corner). The angles are checked by the caller.
    /// </summary>
    internal double UndulationOnModelDatum(double longitude, double latitude)
    {
        double latitudeDeg = latitude * Constants.Rad2Deg;
        double fi = (_latitudeMax - latitudeDeg) / _step;
        double offset = longitude * Constants.Rad2Deg - _longitudeMin;
        offset -= 360.0 * System.Math.Floor(offset / 360.0);    // [0, 360)
        double fj = offset / _stepLongitude;
        // Nodes within 1e-7 of a step of the grid's edges are on it (0.5 mm at 2.5′): the rounding of an angle converted
        // to radians and back, and of the latitude a datum change finds for a point given on another datum's edge
        const double edge = 1e-7;
        if (fi < -edge || fi > _rows - 1 + edge)
        {
            return double.NaN;
        }

        if (_period == 0 && fj > _columns - 1 + edge)
        {
            if (360.0 / _stepLongitude - fj >= edge)
            {
                return double.NaN;
            }

            fj = 0.0; // the western edge of a regional grid, reached from just below it
        }

        fi = System.Math.Clamp(fi, 0.0, _rows - 1);
        int i = System.Math.Min((int)System.Math.Floor(fi), _rows - 2);
        double u = fi - i;
        int j;
        double v;
        if (_period == 0)
        {
            fj = System.Math.Min(fj, _columns - 1);
            j = System.Math.Min((int)System.Math.Floor(fj), _columns - 2);
            v = fj - j;
        }
        else
        {
            j = (int)System.Math.Floor(fj);
            v = fj - j;
            j %= _period;
        }

        // A point within 1e-9 of a step of a node line is on it: the weights across it are then exactly 0, so that a
        // nodata knot beyond it does not take the value away (a node next to nodata is its own value)
        const double snap = 1e-9;
        if (u < snap)
        {
            u = 0.0;
        }
        else if (u > 1.0 - snap && i < _rows - 2)
        {
            i++;
            u = 0.0;
        }

        if (v < snap)
        {
            v = 0.0;
        }
        else if (v > 1.0 - snap && (_period > 0 || j < _columns - 2))
        {
            j++;
            v = 0.0;
        }

        // The four corners, those of zero weight left out
        double bilinear = 0.0;
        for (int a = 0; a < 2; a++)
        {
            for (int b = 0; b < 2; b++)
            {
                double weight = (a == 0 ? 1.0 - u : u) * (b == 0 ? 1.0 - v : v);
                if (weight == 0.0)
                {
                    continue;
                }

                double corner = Node(i + a, j + b);
                if (double.IsNaN(corner))
                {
                    return double.NaN;
                }

                bilinear += weight * corner;
            }
        }

        // Catmull-Rom (Keys, a = -1/2) on the 4 x 4 stencil, through the pole and across the antimeridian on a global
        // grid; the bilinear of the corners where a node of non-zero weight leaves the grid or is nodata
        Span<double> wu = stackalloc double[4];
        Span<double> wv = stackalloc double[4];
        CatmullRom(u, wu);
        CatmullRom(v, wv);
        double sum = 0.0;
        for (int a = 0; a < 4; a++)
        {
            for (int b = 0; b < 4; b++)
            {
                double weight = wu[a] * wv[b];
                if (weight == 0.0)
                {
                    continue;
                }

                double node = StencilNode(i - 1 + a, j - 1 + b);
                if (double.IsNaN(node))
                {
                    return bilinear;
                }

                sum += weight * node;
            }
        }

        return sum;
    }

    private static void CatmullRom(double x, Span<double> w)
    {
        double x2 = x * x, x3 = x2 * x;
        w[0] = -0.5 * x3 + x2 - 0.5 * x;
        w[1] = 1.5 * x3 - 2.5 * x2 + 1.0;
        w[2] = -1.5 * x3 + 2.0 * x2 + 0.5 * x;
        w[3] = 0.5 * x3 - 0.5 * x2;
    }

    // A node of the grid at a row and a column inside it (columns wrapped on a global grid), NaN for nodata
    private double Node(int row, int column)
    {
        if (_period > 0)
        {
            column = ((column % _period) + _period) % _period;
        }
        else if (column < 0 || column >= _columns)
        {
            return double.NaN;
        }

        return _values[row][column];
    }

    // A node of the stencil: across a pole the node of the row on the other side, at longitude + 180°, on a global grid
    // that reaches the pole; NaN outside the grid
    private double StencilNode(int row, int column)
    {
        if (row >= 0 && row < _rows)
        {
            return Node(row, column);
        }

        if (_period == 0 || _period % 2 != 0)
        {
            return double.NaN;
        }

        bool northPole = row < 0 && System.Math.Abs(_latitudeMax - 90.0) < 1e-9;
        bool southPole = row >= _rows && System.Math.Abs(_latitudeMax - (_rows - 1) * _step + 90.0) < 1e-9;
        if (!northPole && !southPole)
        {
            return double.NaN;
        }

        // The stencil reaches one row beyond an edge at most: row 1 or rows − 2 across the pole, in a grid of 2 rows or more
        int mirrored = northPole ? -row : 2 * (_rows - 1) - row;
        return Node(mirrored, column + _period / 2);
    }

    /// <summary>The reader of the ISG 2.0 text format.</summary>
    private static class IsgReader
    {
        private static readonly string[] RequiredKeys =
        [
            "data type", "data units", "data format", "ref ellipsoid", "tide system", "coord type", "coord units",
            "lat min", "lat max", "lon min", "lon max", "delta lat", "delta lon", "nrows", "ncols", "nodata", "isg format"
        ];

        internal static GeoidModel Read(TextReader reader)
        {
            int lineNumber = 0;
            string line;
            bool head = false;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (lineNumber == 1 && line.Length > 0 && line[0] == '\uFEFF')
                {
                    line = line[1..];
                }

                if (line.TrimStart().StartsWith("begin_of_head", StringComparison.Ordinal))
                {
                    head = true;
                    break;
                }
            }

            if (!head)
            {
                throw new FormatException("The text holds no line beginning with begin_of_head: not an ISG file.");
            }

            var keys = new Dictionary<string, (string Value, int Line)>(StringComparer.Ordinal);
            bool ended = false;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                string trimmed = line.Trim();
                if (trimmed.StartsWith("end_of_head", StringComparison.Ordinal))
                {
                    ended = true;
                    break;
                }

                if (trimmed.Length == 0)
                {
                    continue;
                }

                int separator = trimmed.IndexOfAny([':', '=']);
                if (separator <= 0)
                {
                    throw new FormatException($"Line {lineNumber}: a header line without a keyword and a separator (':' or '='): \"{trimmed}\".");
                }

                string key = NormalizeKey(trimmed[..separator]);
                if (!keys.TryAdd(key, (trimmed[(separator + 1)..].Trim(), lineNumber)))
                {
                    throw new FormatException($"Line {lineNumber}: the keyword \"{key}\" is repeated.");
                }
            }

            if (!ended)
            {
                throw new FormatException("The text holds no line beginning with end_of_head after begin_of_head.");
            }

            foreach (var required in RequiredKeys)
            {
                if (!keys.ContainsKey(required))
                {
                    throw new FormatException($"The header lacks the keyword \"{required}\".");
                }
            }

            Expect(keys, "isg format", "2.0", "the library reads the ISG format 2.0");
            Expect(keys, "data format", "grid", "the library reads grids, not sparse data");
            Expect(keys, "coord type", "geodetic", "the library reads geodetic coordinates, not projected ones");
            Expect(keys, "data units", "meters", "the library reads undulations in meters");
            if (keys.TryGetValue("data ordering", out var ordering) && !IsNull(ordering.Value) &&
                Simplify(ordering.Value) is not ("ntoswtoe" or "nswe"))
            {
                throw new FormatException($"Line {ordering.Line}: data ordering \"{ordering.Value}\": the library reads the grids ordered from north to south and west to east (\"N-to-S, W-to-E\").");
            }

            var dataType = keys["data type"];
            bool isQuasiGeoid = Simplify(dataType.Value) switch
            {
                "geoid" => false,
                "quasigeoid" => true,
                _ => throw new FormatException($"Line {dataType.Line}: data type \"{dataType.Value}\": geoid or quasi-geoid.")
            };
            var ellipsoid = keys["ref ellipsoid"];
            var datum = Simplify(ellipsoid.Value) switch
            {
                "wgs84" => Coordinates.ReferenceEllipsoid.Wgs84,
                "grs80" or "grs1980" => Coordinates.ReferenceEllipsoid.Grs80,
                _ => throw new FormatException($"Line {ellipsoid.Line}: ref ellipsoid \"{ellipsoid.Value}\": the library reads WGS84 and GRS80.")
            };
            var tide = keys["tide system"];
            TideSystem tideSystem = Simplify(tide.Value) switch
            {
                "tidefree" or "nontidal" => TideSystem.TideFree,
                "zerotide" => TideSystem.ZeroTide,
                "meantide" => TideSystem.MeanTide,
                _ => throw new FormatException($"Line {tide.Line}: tide system \"{tide.Value}\": tide-free, zero-tide or mean-tide.")
            };
            var units = keys["coord units"];
            bool dms = Simplify(units.Value) switch
            {
                "deg" => false,
                "dms" => true,
                _ => throw new FormatException($"Line {units.Line}: coord units \"{units.Value}\": the library reads deg and dms.")
            };

            double latMin = Angle(keys, "lat min", dms), latMax = Angle(keys, "lat max", dms);
            double lonMin = Angle(keys, "lon min", dms), lonMax = Angle(keys, "lon max", dms);
            double deltaLat = Angle(keys, "delta lat", dms), deltaLon = Angle(keys, "delta lon", dms);
            int rows = Integer(keys, "nrows"), columns = Integer(keys, "ncols");
            double nodata = Number(keys, "nodata");
            if (!(latMin >= -90.0 && latMax <= 90.0 && latMin < latMax))
            {
                throw new FormatException($"Line {keys["lat max"].Line}: the latitudes {latMin.ToString(CultureInfo.InvariantCulture)} to {latMax.ToString(CultureInfo.InvariantCulture)} degrees are not an extent in [-90, 90].");
            }

            if (!(lonMin < lonMax && lonMax - lonMin <= 360.0 + 1e-9 && lonMin >= -360.0 && lonMax <= 360.0))
            {
                throw new FormatException($"Line {keys["lon max"].Line}: the longitudes {lonMin.ToString(CultureInfo.InvariantCulture)} to {lonMax.ToString(CultureInfo.InvariantCulture)} degrees are not an extent of at most 360 degrees.");
            }

            if (rows < 2 || columns < 2)
            {
                throw new FormatException($"Line {keys["nrows"].Line}: a grid of {rows} x {columns} nodes: 2 x 2 at least.");
            }

            // The extent of a grid of nodes spans nrows − 1 steps (the rule of the format); that of a grid of cells, as
            // Example 1 of the format writes it, nrows steps, its nodes the centres of the cells, half a step inside
            // (the step of the header decides, to its rounding: 1e-6 degree in deg (%11.6f), half a second in dms)
            double tolerance = dms ? 0.5 / 3600.0 : 1.0e-6;
            bool cells = IsCellExtent(latMax - latMin, rows, deltaLat, tolerance) && IsCellExtent(lonMax - lonMin, columns, deltaLon, tolerance);
            double stepLat = (latMax - latMin) / (cells ? rows : rows - 1), stepLon = (lonMax - lonMin) / (cells ? columns : columns - 1);
            CheckStep(keys, "delta lat", deltaLat, stepLat, tolerance, "nrows");
            CheckStep(keys, "delta lon", deltaLon, stepLon, tolerance, "ncols");
            if (cells)
            {
                latMax -= 0.5 * stepLat;
                lonMin += 0.5 * stepLon;
            }

            // A global grid: its columns span 360°, the column of the first longitude + 360° repeated or not
            int period = 0;
            int turns = (int)System.Math.Round(360.0 / stepLon);
            if (turns <= columns && System.Math.Abs(turns * stepLon - 360.0) <= tolerance)
            {
                period = turns;
            }

            long size = (long)rows * columns;
            if (size > Array.MaxLength)
            {
                throw new FormatException($"Line {keys["nrows"].Line}: a grid of {rows} x {columns} nodes, more than an array holds.");
            }

            // Each row allocated as it is read, so a header that announces more rows than the text holds costs nothing
            var values = new float[rows][];
            int row = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (row == rows)
                {
                    throw new FormatException($"Line {lineNumber}: a data line after the {rows} rows of nrows.");
                }

                var rowValues = new float[columns];
                values[row] = rowValues;
                int column = 0;
                int position = 0;
                while (true)
                {
                    while (position < line.Length && line[position] == ' ')
                    {
                        position++;
                    }

                    if (position == line.Length)
                    {
                        break;
                    }

                    int start = position;
                    while (position < line.Length && line[position] != ' ')
                    {
                        position++;
                    }

                    var field = line.AsSpan(start, position - start);
                    if (column == columns)
                    {
                        throw new FormatException($"Line {lineNumber}: more than the {columns} values of ncols.");
                    }

                    if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
                        !double.IsFinite(value))
                    {
                        throw new FormatException($"Line {lineNumber}: value {column + 1}, \"{field.ToString()}\", is not a number.");
                    }

                    rowValues[column] = value == nodata ? float.NaN : (float)value;
                    column++;
                }

                if (column != columns)
                {
                    throw new FormatException($"Line {lineNumber}: {column} values where ncols gives {columns}.");
                }

                row++;
            }

            if (row != rows)
            {
                throw new FormatException($"The text holds {row} data rows where nrows gives {rows}.");
            }

            string name = keys.TryGetValue("model name", out var modelName) && !IsNull(modelName.Value) ? modelName.Value : null;
            string frame = keys.TryGetValue("ref frame", out var refFrame) && !IsNull(refFrame.Value) ? refFrame.Value : null;
            string heightDatum = keys.TryGetValue("height datum", out var levelling) && !IsNull(levelling.Value) ? levelling.Value : null;
            return new GeoidModel(name, datum, tideSystem, isQuasiGeoid, frame, heightDatum, values, rows, columns,
                latMax, lonMin, stepLat, stepLon, period);
        }

        private static string NormalizeKey(string key) => string.Join(' ', key.Trim().ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

        // Lower case without blanks, hyphens, underscores and commas
        private static string Simplify(string value)
        {
            var chars = new List<char>(value.Length);
            foreach (char c in value.ToLowerInvariant())
            {
                if (c != ' ' && c != '-' && c != '_' && c != ',')
                {
                    chars.Add(c);
                }
            }

            return new string(chars.ToArray());
        }

        private static bool IsNull(string value) => value.Length == 0 || value.Trim('-').Length == 0;

        private static void Expect(Dictionary<string, (string Value, int Line)> keys, string key, string expected, string why)
        {
            var (value, line) = keys[key];
            if (Simplify(value) != Simplify(expected))
            {
                throw new FormatException($"Line {line}: {key} \"{value}\": {why}.");
            }
        }

        private static double Number(Dictionary<string, (string Value, int Line)> keys, string key)
        {
            var (value, line) = keys[key];
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) || !double.IsFinite(result))
            {
                throw new FormatException($"Line {line}: {key} \"{value}\" is not a number.");
            }

            return result;
        }

        private static int Integer(Dictionary<string, (string Value, int Line)> keys, string key)
        {
            var (value, line) = keys[key];
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
            {
                throw new FormatException($"Line {line}: {key} \"{value}\" is not an integer.");
            }

            return result;
        }

        // An angle in degrees, from deg (%11.6f) or dms (%4d°%02d'%02d", the seconds possibly with decimals)
        private static double Angle(Dictionary<string, (string Value, int Line)> keys, string key, bool dms)
        {
            if (!dms)
            {
                return Number(keys, key);
            }

            var (value, line) = keys[key];
            string text = value.Trim();
            bool negative = text.StartsWith('-');
            // The degrees, minutes and seconds, whatever separates them: ° ' " of the format, ’ ” of its text, ′ ″, or the
            // byte of a degree sign the reader decoded as U+FFFD (a Latin-1 file)
            var parts = new List<string>(3);
            var current = new System.Text.StringBuilder();
            foreach (char c in text.TrimStart('-', '+'))
            {
                if (char.IsAsciiDigit(c) || c == '.')
                {
                    current.Append(c);
                }
                else if (current.Length > 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
            }

            if (current.Length > 0)
            {
                parts.Add(current.ToString());
            }

            double result = 0.0;
            double scale = 1.0;
            if (parts.Count is < 1 or > 3)
            {
                throw new FormatException($"Line {line}: {key} \"{value}\" is not an angle in dms (d°mm'ss\").");
            }

            foreach (var part in parts)
            {
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                    !double.IsFinite(number) || (scale < 1.0 && number >= 60.0))
                {
                    throw new FormatException($"Line {line}: {key} \"{value}\" is not an angle in dms (d°mm'ss\").");
                }

                result += number * scale;
                scale /= 60.0;
            }

            return negative ? -result : result;
        }

        // Whether an extent spans n steps of the header (a grid of cells) rather than n − 1 (a grid of nodes)
        private static bool IsCellExtent(double extent, int count, double delta, double tolerance) =>
            count >= 1 && System.Math.Abs(extent / count - delta) <= tolerance &&
            (count < 2 || System.Math.Abs(extent / (count - 1) - delta) > tolerance);

        private static void CheckStep(Dictionary<string, (string Value, int Line)> keys, string key, double given, double extent,
            double tolerance, string count)
        {
            if (!(given > 0.0) || System.Math.Abs(given - extent) > tolerance)
            {
                throw new FormatException(
                    $"Line {keys[key].Line}: {key} {given.ToString(CultureInfo.InvariantCulture)} degrees does not match the extent and {count}, a step of {extent.ToString(CultureInfo.InvariantCulture)} degrees.");
            }
        }
    }
}
