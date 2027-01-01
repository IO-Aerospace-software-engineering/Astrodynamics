using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>The output format of a command (R29 of #668, choice 4; every command since #1036).</summary>
internal enum OutputFormat
{
    /// <summary>One line <c>Label (unit) : value</c> per row or record, from the columns of csv and json (#1039).</summary>
    Text,

    /// <summary>One header line of field names, then one line per row, one for a record.</summary>
    Csv,

    /// <summary>One object of named fields for a record, one array of objects for rows.</summary>
    Json
}

/// <summary>
/// A field of a kind of row or record (#1039): its name in csv and json, which carries its SI unit (<c>x_m</c>,
/// <c>vx_m_s</c>), and its label and unit in the text, <c>X (m)</c>.
/// </summary>
/// <param name="Name">The name of the field in csv and json.</param>
/// <param name="Label">The label of the field in the text, the word of the library's <c>ToString</c>.</param>
/// <param name="Unit">The unit of the field in the text, null for a value without one.</param>
internal sealed record Column(string Name, string Label, string Unit = null)
{
    /// <summary>The title of the field in the text: its label, then its unit in parentheses.</summary>
    internal string Title => Unit == null ? Label : $"{Label} ({Unit})";
}

/// <summary>
/// The columns of a kind of row or record and the values of one of them, in the order of the columns: the one list the
/// text, the csv and the json of the kind are written from (#1039, decided by S. Guillet, 2026-12-20), so that the three
/// cannot drift. A value is a <see cref="double"/>, an <see cref="int"/>, a <see cref="string"/> or null.
/// </summary>
internal sealed class Layout<T>
{
    private readonly Func<T, object[]> _values;

    internal Layout(Column[] columns, Func<T, object[]> values)
    {
        Columns = columns;
        _values = values;
    }

    /// <summary>The columns, in order.</summary>
    internal IReadOnlyList<Column> Columns { get; }

    /// <summary>The values of <paramref name="item"/>, one per column.</summary>
    internal object[] Values(T item)
    {
        var values = _values(item);
        if (values.Length != Columns.Count)
        {
            throw new InvalidOperationException($"{values.Length} values for the {Columns.Count} columns {string.Join(",", Columns.Select(x => x.Name))}.");
        }

        return values;
    }
}

/// <summary>
/// The one writer of each output format (R29 of #668, choice 4; #1036, #1039): the field names carry their SI unit
/// (<c>x_m</c>, <c>vx_m_s</c>, <c>i_rad</c>), the text its label and unit (<c>X (m)</c>), the reals are written in their
/// shortest round-trip form in invariant culture, read back bit for bit in the three formats, and an epoch as its label
/// with its scale (<see cref="Time.ToString()"/>). A value the object does not have (NaN, the J2 to J4 of a body without
/// them) or ±Infinity is <c>null</c> in json and an empty field in csv.
/// </summary>
internal static class CliOutput
{
    /// <summary>The values of <c>--format</c>.</summary>
    internal const string FormatValues = "text|csv|json";

    /// <summary>
    /// The format of a <c>--format</c>: text by default, csv or json (every command, #1036). A value
    /// <paramref name="hint"/> explains (a value the option took before, <c>time-converter --format jd</c>, #1041) is an
    /// input error with that explanation, otherwise with the values of the option.
    /// </summary>
    internal static OutputFormat Format(string text, Func<string, string> hint = null)
    {
        if (text != null && hint?.Invoke(text.Trim().ToLowerInvariant()) is { } explanation)
        {
            throw new CliInputException($"--format: {explanation}");
        }

        return CliValues.Choice(text, "--format", "text", "csv", "json") switch
        {
            "csv" => OutputFormat.Csv,
            "json" => OutputFormat.Json,
            _ => OutputFormat.Text
        };
    }

    /// <summary>A real in its shortest round-trip form, in invariant culture.</summary>
    internal static string Real(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes a record (#1036): in text the line of its columns, or <paramref name="text"/> when given (the library's
    /// <c>ToString</c> of <c>celestial-body-info</c>); in csv the header and one line; in json one indented object, the
    /// record of 11.0.0 bit for bit but the <c>type</c> that <c>celestial-body-info</c> adds (#1038).
    /// </summary>
    internal static void WriteRecord<T>(TextWriter writer, OutputFormat format, Layout<T> layout, T record, string text = null)
    {
        var values = layout.Values(record);
        switch (format)
        {
            case OutputFormat.Csv:
                writer.WriteLine(CsvHeader(layout));
                writer.WriteLine(CsvLine(values));
                break;
            case OutputFormat.Json:
                writer.WriteLine(JsonObject(layout, values, indented: true));
                break;
            default:
                writer.WriteLine(text ?? TextLine(layout, values));
                break;
        }
    }

    /// <summary>
    /// Writes rows as they are read (#1043): in text one line per row, that of its columns or of <paramref name="text"/>
    /// when given (<see cref="TimeSystem.Window.ToString"/> of the searches), and <paramref name="empty"/> when there is none; in csv
    /// the header, then one line per row; in json one array, <c>[</c>, then one compact object per line, then <c>]</c>, and
    /// <c>[]</c> when there is none (#1035). The first row is read before anything is written, so that rows whose first
    /// read fails write nothing; a read that fails later leaves the rows written before it, and in json the array
    /// unterminated, so that a json reader fails rather than taking a part for the whole, its last row ended by a line break.
    /// </summary>
    internal static void WriteRows<T>(TextWriter writer, OutputFormat format, Layout<T> layout, IEnumerable<T> rows,
        Func<T, string> text = null, string empty = null)
    {
        using var enumerator = rows.GetEnumerator();
        var any = enumerator.MoveNext();
        switch (format)
        {
            case OutputFormat.Csv:
                writer.WriteLine(CsvHeader(layout));
                while (any)
                {
                    writer.WriteLine(CsvLine(layout.Values(enumerator.Current)));
                    any = enumerator.MoveNext();
                }

                break;
            case OutputFormat.Json:
                if (!any)
                {
                    writer.WriteLine("[]");
                    break;
                }

                writer.WriteLine("[");
                var row = new JsonRowWriter<T>(layout);
                writer.Write(row.Write(enumerator.Current));
                while (NextJsonRow(writer, enumerator))
                {
                    // The separator of a row once the next one is read: a read that fails leaves the last row without it
                    writer.WriteLine(",");
                    writer.Write(row.Write(enumerator.Current));
                }

                writer.WriteLine();
                writer.WriteLine("]");
                break;
            default:
                if (!any)
                {
                    if (empty != null) writer.WriteLine(empty);
                    break;
                }

                while (any)
                {
                    writer.WriteLine(text != null ? text(enumerator.Current) : TextLine(layout, layout.Values(enumerator.Current)));
                    any = enumerator.MoveNext();
                }

                break;
        }
    }

    /// <summary>
    /// Reads the next json row; a read that fails ends the last row written with a line break before its exception, so that
    /// the array stays unterminated and the error, on the standard error, starts its own line where the two streams are
    /// shown together (a terminal, the shell tool of an agent).
    /// </summary>
    private static bool NextJsonRow<T>(TextWriter writer, IEnumerator<T> enumerator)
    {
        try
        {
            return enumerator.MoveNext();
        }
        catch
        {
            writer.WriteLine();
            throw;
        }
    }

    /// <summary>The text of a value: a real in its round-trip form (NaN and ±Infinity as named), an epoch as its label.</summary>
    internal static string Text(object value) => value switch
    {
        double d => Real(d),
        int i => i.ToString(CultureInfo.InvariantCulture),
        null => string.Empty,
        _ => value.ToString()
    };

    /// <summary>The csv field of a value: its text, empty for a real that is not finite, quoted when it holds a comma, a quote or a line break.</summary>
    internal static string CsvField(object value) => value is double d && !double.IsFinite(d) ? string.Empty : Quote(Text(value));

    /// <summary>The line of the text of a row or a record: <c>Label (unit) : value</c> per column, joined by two spaces (#1039).</summary>
    internal static string TextLine<T>(Layout<T> layout, object[] values) =>
        string.Join("  ", layout.Columns.Select((column, i) => $"{column.Title} : {Text(values[i])}"));

    private static string CsvHeader<T>(Layout<T> layout) => string.Join(",", layout.Columns.Select(x => Quote(x.Name)));

    private static string CsvLine(object[] values) => string.Join(",", values.Select(CsvField));

    private static string Quote(string text) =>
        text.IndexOfAny([',', '"', '\n', '\r']) < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";

    private static string JsonObject<T>(Layout<T> layout, object[] values, bool indented)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            WriteJsonObject(json, layout, values);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteJsonObject<T>(Utf8JsonWriter json, Layout<T> layout, object[] values)
    {
        json.WriteStartObject();
        for (int i = 0; i < values.Length; i++)
        {
            var name = layout.Columns[i].Name;
            switch (values[i])
            {
                case double d when !double.IsFinite(d):
                    // json has no NaN nor infinity: a value the object does not have (J2 to J4 of a body without them) is null
                    json.WriteNull(name);
                    break;
                case double d:
                    // The text of the round-trip form, a valid json number for a finite value
                    json.WritePropertyName(name);
                    json.WriteRawValue(Real(d));
                    break;
                case int n:
                    json.WriteNumber(name, n);
                    break;
                case null:
                    json.WriteNull(name);
                    break;
                default:
                    json.WriteString(name, Text(values[i]));
                    break;
            }
        }

        json.WriteEndObject();
    }

    /// <summary>The compact json object of a row, its buffer and writer reused from one row to the next.</summary>
    private sealed class JsonRowWriter<T>
    {
        private readonly Layout<T> _layout;
        private readonly ArrayBufferWriter<byte> _buffer = new();
        private readonly Utf8JsonWriter _json;

        internal JsonRowWriter(Layout<T> layout)
        {
            _layout = layout;
            _json = new Utf8JsonWriter(_buffer);
        }

        internal string Write(T row)
        {
            _buffer.ResetWrittenCount();
            _json.Reset(_buffer);
            WriteJsonObject(_json, _layout, _layout.Values(row));
            _json.Flush();
            return Encoding.UTF8.GetString(_buffer.WrittenSpan);
        }
    }

    // The kinds of row and record: the one column list of each (#1039)

    private static readonly Column Epoch = new("epoch", "Epoch");
    private static readonly Column Frame = new("frame", "Frame");

    // The name of the frame of an orbit, by its centre for the axes of the ICRF: GCRF about the Earth, ICRF about any other body
    private static string FrameOf(OrbitalParameters.OrbitalParameters orbit) => ReferenceSystem.FrameNameOf(orbit.Observer, orbit.Frame);

    /// <summary>A state vector: epoch, frame, position (m), velocity (m/s).</summary>
    internal static readonly Layout<StateVector> State = new(
        [Epoch, Frame, new("x_m", "X", "m"), new("y_m", "Y", "m"), new("z_m", "Z", "m"), new("vx_m_s", "Vx", "m/s"), new("vy_m_s", "Vy", "m/s"), new("vz_m_s", "Vz", "m/s")],
        sv => [sv.Epoch.ToString(), FrameOf(sv), sv.Position.X, sv.Position.Y, sv.Position.Z, sv.Velocity.X, sv.Velocity.Y, sv.Velocity.Z]);

    /// <summary>Keplerian elements: the labels of <see cref="KeplerianElements.ToString"/>.</summary>
    internal static readonly Layout<KeplerianElements> Keplerian = new(
        [Epoch, Frame, new("a_m", "A", "m"), new("e", "Ecc."), new("i_rad", "Inc.", "rad"), new("raan_rad", "AN", "rad"), new("aop_rad", "AOP", "rad"), new("m_rad", "M", "rad")],
        ke => [ke.Epoch.ToString(), FrameOf(ke), ke.SemiMajorAxis(), ke.Eccentricity(), ke.Inclination(), ke.AscendingNode(), ke.ArgumentOfPeriapsis(), ke.MeanAnomaly()]);

    /// <summary>Equinoctial elements: the labels of <see cref="EquinoctialElements.ToString"/>.</summary>
    internal static readonly Layout<EquinoctialElements> Equinoctial = new(
        [Epoch, Frame, new("p_m", "P", "m"), new("f", "F"), new("g", "G"), new("h", "H"), new("k", "K"), new("l0_rad", "L0", "rad")],
        eq => [eq.Epoch.ToString(), FrameOf(eq), eq.P, eq.F, eq.G, eq.H, eq.K, eq.L0]);

    /// <summary>
    /// Orbital parameters of one of the three kinds the commands write, <c>--as state|keplerian|equinoctial</c>: the
    /// columns of that kind, every value of the kind.
    /// </summary>
    internal static Layout<OrbitalParameters.OrbitalParameters> Orbit(string kind) => kind switch
    {
        "keplerian" => new Layout<OrbitalParameters.OrbitalParameters>([.. Keplerian.Columns], x => Keplerian.Values((KeplerianElements)x)),
        "equinoctial" => new Layout<OrbitalParameters.OrbitalParameters>([.. Equinoctial.Columns], x => Equinoctial.Values((EquinoctialElements)x)),
        _ => new Layout<OrbitalParameters.OrbitalParameters>([.. State.Columns], x => State.Values((StateVector)x))
    };

    /// <summary>An orientation: epoch, reference frame, the quaternion from it, the angular velocity (rad/s).</summary>
    internal static readonly Layout<StateOrientation> Orientation = new(
        [Epoch, Frame, new("qw", "Qw"), new("qx", "Qx"), new("qy", "Qy"), new("qz", "Qz"), new("wx_rad_s", "Wx", "rad/s"), new("wy_rad_s", "Wy", "rad/s"), new("wz_rad_s", "Wz", "rad/s")],
        so => [so.Epoch.ToString(), so.ReferenceFrame.Name, so.Rotation.W, so.Rotation.VectorPart.X, so.Rotation.VectorPart.Y, so.Rotation.VectorPart.Z,
            so.AngularVelocity.X, so.AngularVelocity.Y, so.AngularVelocity.Z]);

    /// <summary>A window of a search: its ends and its length (s); its text is <see cref="TimeSystem.Window.ToString"/>.</summary>
    internal static readonly Layout<Window> Window = new(
        [new("start", "Start"), new("end", "End"), new("length_s", "Length", "s")],
        w => [w.StartDate.ToString(), w.EndDate.ToString(), w.Length.TotalSeconds]);

    /// <summary>
    /// The text of a search that finds no window (#1035): the bounds of the search window, in the scale of the output.
    /// </summary>
    internal static string NoWindow(in Window searchWindow) => $"No window found from {searchWindow.StartDate} to {searchWindow.EndDate}.";

    /// <summary>
    /// The information of a celestial body, its type after its name (#1038); its text is <see cref="CelestialBody.ToString"/>,
    /// whose titles carry the units.
    /// </summary>
    internal static readonly Layout<CelestialBody> Body = new(
        [
            new("naif_id", "Identifier"), new("name", "Name"), new("type", "Type"), new("mass_kg", "Mass", "kg"), new("gm_m3_s2", "GM", "m3/s2"),
            new("fixed_frame", "Fixed frame"), new("equatorial_radius_m", "Equatorial radius", "m"), new("polar_radius_m", "Polar radius", "m"),
            new("flattening", "Flattening"), new("j2", "J2"), new("j3", "J3"), new("j4", "J4")
        ],
        b => [b.NaifId, b.Name, BodyType(b.BodyType), b.Mass, b.GM, b.Frame?.Name, b.EquatorialRadius, b.PolarRadius, b.Flattening, b.J2, b.J3, b.J4]);

    /// <summary>
    /// The json and csv value of the type of a celestial body (#1038, decided by S. Guillet, 2026-12-20): the classification
    /// of <see cref="CelestialBody.ToString"/>, in lower snake case.
    /// </summary>
    internal static string BodyType(CelestialBodyType type) => type switch
    {
        CelestialBodyType.Planet => "planet",
        CelestialBodyType.Moon => "moon",
        CelestialBodyType.Asteroid => "asteroid",
        CelestialBodyType.Barycenter => "barycenter",
        CelestialBodyType.Star => "star",
        CelestialBodyType.LagrangePoint => "lagrange_point",
        CelestialBodyType.Site => "site",
        _ => "unknown"
    };

    /// <summary>Planetocentric coordinates: longitude and latitude (rad), radius (m).</summary>
    internal static readonly Layout<Planetocentric> Planetocentric = new(
        [new("longitude_rad", "Longitude", "rad"), new("latitude_rad", "Latitude", "rad"), new("radius_m", "Radius", "m")],
        p => [p.Longitude, p.Latitude, p.Radius]);

    /// <summary>Planetodetic coordinates: longitude and latitude (rad), altitude (m), and the datum they were computed on (#995).</summary>
    internal static readonly Layout<Planetodetic> Planetodetic = new(
        [new("longitude_rad", "Longitude", "rad"), new("latitude_rad", "Latitude", "rad"), new("altitude_m", "Altitude", "m"), new("datum", "Datum")],
        p => [p.Longitude, p.Latitude, p.Altitude, p.Datum?.Name ?? "body"]);

    /// <summary>A cartesian position (m).</summary>
    internal static readonly Layout<Vector3> Cartesian = new(
        [new("x_m", "X", "m"), new("y_m", "Y", "m"), new("z_m", "Z", "m")],
        v => [v.X, v.Y, v.Z]);

    /// <summary>An angle (rad), the angular separation.</summary>
    internal static readonly Layout<double> Angle = new([new("angle_rad", "Angle", "rad")], a => [a]);

    /// <summary>
    /// What <c>propagate</c> wrote (#1037, choice C6 of the design of the machine output, decided by S. Guillet,
    /// 2026-12-20): the spacecraft, the window its SPK and CK cover in the scale of <c>--begin</c>, their step, and the
    /// absolute paths of the output, of the export directory to load and of each file.
    /// </summary>
    internal static readonly Layout<PropagationRecord> Propagation = new(
        [
            new("naif_id", "NAIF id"), new("name", "Name"), new("frame", "Frame"), new("begin", "Begin"), new("end", "End"), new("step_s", "Step", "s"),
            new("output", "Output"), new("export_directory", "Export directory"), new("spk", "SPK"), new("ck", "CK"), new("frame_kernel", "Frame kernel"),
            new("clock_kernel", "Clock kernel"), new("cosmographia_catalog", "Cosmographia catalog")
        ],
        p => [p.NaifId, p.Name, p.Frame, p.Window.StartDate.ToString(), p.Window.EndDate.ToString(), p.Step.TotalSeconds, p.Output, p.ExportDirectory,
            p.Spk, p.Ck, p.FrameKernel, p.ClockKernel, p.CosmographiaCatalog]);

    /// <summary>
    /// The text of <c>propagate</c>: its two lines of 13.0.0 first, the identifier and the output, then one line per field,
    /// and the option that loads the export (#1037, C6), its path quoted where a shell would split it.
    /// </summary>
    internal static string PropagationText(PropagationRecord p)
    {
        var nl = Environment.NewLine;
        return $"NAIF id : {p.NaifId.ToString(CultureInfo.InvariantCulture)}{nl}" +
               $"Output : {p.Output}{nl}" +
               $"Name : {p.Name}{nl}" +
               $"Frame : {p.Frame}{nl}" +
               $"Window : {p.Window.StartDate} to {p.Window.EndDate}{nl}" +
               $"Step (s) : {Real(p.Step.TotalSeconds)}{nl}" +
               $"SPK : {p.Spk}{nl}" +
               $"CK : {p.Ck}{nl}" +
               $"Frame kernel : {p.FrameKernel}{nl}" +
               $"Clock kernel : {p.ClockKernel}{nl}" +
               $"Cosmographia catalog : {p.CosmographiaCatalog}{nl}" +
               $"Load with : -K {ShellArgument(p.ExportDirectory)}";
    }

    /// <summary>
    /// A path as one argument of a shell, to be pasted as it is: the path itself when it holds no whitespace nor a character
    /// a shell reads, otherwise quoted, in single quotes on Linux and macOS (a single quote it holds written <c>'\''</c>) and
    /// in double quotes on Windows, whose paths hold no double quote, for cmd and PowerShell.
    /// </summary>
    internal static string ShellArgument(string path, bool windows)
    {
        var special = windows ? "\"'&|<>()^%!;,`$" : "\"'&|<>()*?[]{}!#~;,`$\\";
        if (path.Length > 0 && !path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || special.Contains(c)))
        {
            return path;
        }

        return windows ? $"\"{path}\"" : $"'{path.Replace("'", "'\\''")}'";
    }

    private static string ShellArgument(string path) => ShellArgument(path, OperatingSystem.IsWindows());

    /// <summary>
    /// An epoch converted by <c>time-converter</c> (#1041, C8): its scale, then its forms in that scale, a form that cannot
    /// state the instant null (a Julian date and seconds of a local time or of an instant inside a UTC leap second, and the
    /// ISO label of a local time inside a UTC leap second, which the calendar of a zone cannot state).
    /// </summary>
    internal static readonly Layout<EpochForms> Conversion = new(
        [new("scale", "Scale"), new("iso", "ISO"), new("jd", "Julian date", "d"), new("seconds_from_j2000", "Seconds from J2000", "s")],
        e => [e.Scale, e.Iso, e.JulianDate, e.SecondsFromJ2000]);
}

/// <summary>What <c>propagate</c> wrote (#1037): the record of <see cref="CliOutput.Propagation"/>, its paths absolute.</summary>
internal sealed record PropagationRecord(
    int NaifId,
    string Name,
    string Frame,
    Window Window,
    TimeSpan Step,
    string Output,
    string ExportDirectory,
    string Spk,
    string Ck,
    string FrameKernel,
    string ClockKernel,
    string CosmographiaCatalog);

/// <summary>
/// The forms of an epoch in a scale (#1041): the scale (<c>TDB</c>, <c>TT</c>, <c>TAI</c>, <c>UTC</c>, <c>GPS</c>, or
/// <c>local</c>), its ISO label, its Julian date and its seconds from J2000, each null where it cannot state the instant.
/// </summary>
internal sealed record EpochForms(string Scale, string Iso, double? JulianDate, double? SecondsFromJ2000);
