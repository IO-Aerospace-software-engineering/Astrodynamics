using System.Globalization;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.CLI.Tests;

/// <summary>
/// The text the tool writes for its rows and records (#1039, decided by S. Guillet, 2026-12-20), written out here
/// independently of the tool: one <c>Label (unit) : value</c> per field, joined by two spaces, each real in its shortest
/// round-trip form in invariant culture, an epoch as its label; and the reader of such a line.
/// </summary>
internal static class CliText
{
    internal static string R(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A line of fields, each <c>title : value</c>, joined by two spaces, with its line break.</summary>
    internal static string Line(params (string Title, string Value)[] fields) =>
        string.Join("  ", fields.Select(x => $"{x.Title} : {x.Value}")) + Environment.NewLine;

    /// <summary>
    /// The name of the frame of an orbit (#1105): that of the frame, but the axes of the ICRF, named GCRF for positions from
    /// the centre of the Earth and ICRF for those from any other origin.
    /// </summary>
    private static string FrameOf(IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit) =>
        orbit.Frame.Name == "ICRF" && orbit.Observer.NaifId == 399 ? "GCRF" : orbit.Frame.Name;

    internal static string State(StateVector sv) => State(sv.Epoch.ToString(), FrameOf(sv), sv.Position.X, sv.Position.Y, sv.Position.Z,
        sv.Velocity.X, sv.Velocity.Y, sv.Velocity.Z);

    internal static string State(string epoch, string frame, double x, double y, double z, double vx, double vy, double vz) =>
        Line(("Epoch", epoch), ("Frame", frame), ("X (m)", R(x)), ("Y (m)", R(y)), ("Z (m)", R(z)), ("Vx (m/s)", R(vx)), ("Vy (m/s)", R(vy)),
            ("Vz (m/s)", R(vz)));

    internal static string Keplerian(KeplerianElements ke) => Keplerian(ke.Epoch.ToString(), FrameOf(ke), ke.SemiMajorAxis(), ke.Eccentricity(),
        ke.Inclination(), ke.AscendingNode(), ke.ArgumentOfPeriapsis(), ke.MeanAnomaly());

    internal static string Keplerian(string epoch, string frame, double a, double e, double i, double raan, double aop, double m) =>
        Line(("Epoch", epoch), ("Frame", frame), ("A (m)", R(a)), ("Ecc.", R(e)), ("Inc. (rad)", R(i)), ("AN (rad)", R(raan)), ("AOP (rad)", R(aop)),
            ("M (rad)", R(m)));

    internal static string Equinoctial(EquinoctialElements eq) => Equinoctial(eq.Epoch.ToString(), FrameOf(eq), eq.P, eq.F, eq.G, eq.H, eq.K, eq.L0);

    internal static string Equinoctial(string epoch, string frame, double p, double f, double g, double h, double k, double l0) =>
        Line(("Epoch", epoch), ("Frame", frame), ("P (m)", R(p)), ("F", R(f)), ("G", R(g)), ("H", R(h)), ("K", R(k)), ("L0 (rad)", R(l0)));

    internal static string Orientation(StateOrientation so) => Orientation(so, so.Epoch.ToString());

    /// <summary>The text of an orientation labelled with <paramref name="epoch"/>, its instant in another scale.</summary>
    internal static string Orientation(StateOrientation so, string epoch) =>
        Orientation(epoch, so.ReferenceFrame.Name, so.Rotation.W, so.Rotation.VectorPart.X, so.Rotation.VectorPart.Y, so.Rotation.VectorPart.Z,
            so.AngularVelocity.X, so.AngularVelocity.Y, so.AngularVelocity.Z);

    internal static string Orientation(string epoch, string frame, double qw, double qx, double qy, double qz, double wx, double wy, double wz) =>
        Line(("Epoch", epoch), ("Frame", frame), ("Qw", R(qw)), ("Qx", R(qx)), ("Qy", R(qy)), ("Qz", R(qz)), ("Wx (rad/s)", R(wx)), ("Wy (rad/s)", R(wy)),
            ("Wz (rad/s)", R(wz)));

    internal static string Planetocentric(Planetocentric p) =>
        Line(("Longitude (rad)", R(p.Longitude)), ("Latitude (rad)", R(p.Latitude)), ("Radius (m)", R(p.Radius)));

    internal static string Cartesian(Vector3 v) => Line(("X (m)", R(v.X)), ("Y (m)", R(v.Y)), ("Z (m)", R(v.Z)));

    /// <summary>The fields of a line of the text, by title, in order.</summary>
    internal static IReadOnlyList<(string Title, string Value)> Fields(string line) =>
        line.TrimEnd('\r', '\n').Split("  ").Select(x =>
        {
            var separator = x.IndexOf(" : ", StringComparison.Ordinal);
            Assert.True(separator > 0, $"'{x}' is no field of '{line}'");
            return (x[..separator], x[(separator + 3)..]);
        }).ToArray();

    /// <summary>The text of the field of <paramref name="title"/> in <paramref name="line"/>.</summary>
    internal static string Text(string line, string title) => Fields(line).Single(x => x.Title == title).Value;

    /// <summary>The real of the field of <paramref name="title"/> in <paramref name="line"/>.</summary>
    internal static double Value(string line, string title) => double.Parse(Text(line, title), CultureInfo.InvariantCulture);

    /// <summary>The position of a line of a state.</summary>
    internal static Vector3 Position(string line) => new(Value(line, "X (m)"), Value(line, "Y (m)"), Value(line, "Z (m)"));

    /// <summary>The lines of an output, without the empty last one.</summary>
    internal static string[] Lines(string output) => output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
