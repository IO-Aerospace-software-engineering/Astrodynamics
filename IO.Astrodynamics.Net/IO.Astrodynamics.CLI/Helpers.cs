using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands;
using IO.Astrodynamics.CLI.Commands.Parameters;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
namespace IO.Astrodynamics.CLI;

public class Helpers
{
    /// <summary>
    /// The degree of the embedded EGM2008 model of the Earth, <c>Data/EGM2008_to100_TideFree.txt</c>, whose last line holds
    /// n = m = 100, complete from degree 2: a degree above it is an argument error, checked by the command before anything
    /// is loaded (the field also rejects a degree above its file, #689).
    /// </summary>
    internal const ushort EarthGeopotentialMaximumDegree = 100;

    /// <summary>
    /// The degree of the Earth geopotential when <c>propagate -n</c> is not given, and of the conversions of
    /// <c>orbital-parameters-converter</c>, which read the GM only.
    /// </summary>
    internal const ushort EarthGeopotentialDefaultDegree = 10;

    /// <summary>
    /// The object of a NAIF identifier: a site by the library's rule (<see cref="SpiceApi.IsSiteOfNamedBody"/>, its body's
    /// identifier times 1000 plus its own, the body a planet or a moon without the Lagrange points that SPICE names), built
    /// from the kernels under its SPICE name as <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/>
    /// builds its observer; an object of the kernels read by its identifier for one of that form whose body SPICE does not
    /// name, NOTO (398989) and NEW NORCIA (398990) (#750: before, the site of a body 398, which threw); a celestial item; or
    /// a spacecraft (a negative identifier) read from its kernels (<see cref="CreateCelestialItem"/>).
    /// </summary>
    /// <param name="objectId">The NAIF identifier, read from <paramref name="text"/>.</param>
    /// <param name="text">The argument as given: an identifier or a name.</param>
    /// <param name="argument">The name of the argument, for the message.</param>
    /// <param name="epoch">An epoch the kernels of a spacecraft cover: the kernel-backed spacecraft reads its SPK there.</param>
    /// <exception cref="CliInputException">The identifier of a star (<see cref="RefuseStarIdentifier"/>).</exception>
    /// <remarks>
    /// Before 11.0.0 the CLI kept its own rule, 100001 to 999998, and built the site <c>site&lt;id&gt;</c> of any of them:
    /// an x000, a body of at most 100 or a Lagrange point failed with another error than the library's
    /// (<c>ArgumentOutOfRangeException</c> for 399000), and a site was not named as SPICE names it (DSS-13 for 399013).
    /// A site that no loaded kernel names now fails as the library fails (<see cref="ArgumentException"/>, "has no name in
    /// SPICE"), where it was read as <c>site&lt;id&gt;</c>: the SPK <c>Site.WriteEphemeris</c> writes names nothing, and the
    /// frame kernel of <c>Site.WriteFrame</c> names the site.
    /// </remarks>
    internal static ILocalizable CreateLocalizable(int objectId, string text, string argument, in Time epoch)
    {
        return SpiceApi.IsSiteOfNamedBody(objectId) ? SpiceApi.Instance.CreateKernelSite(objectId) : CreateCelestialItem(objectId, text, argument, epoch);
    }

    /// <summary>
    /// The celestial item of an identifier, as <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/> builds
    /// its observer: for an identifier of the form of a site (<see cref="SpiceApi.IsSiteId"/>) that reaches it, one whose
    /// body SPICE does not name (NOTO, NEW NORCIA), the object of the kernels read by its identifier (#750); for any other
    /// identifier of 0 or more, the item <see cref="CelestialItem.Create"/> builds, a barycentre (0 to 9), a Lagrange point
    /// (391 to 395) or a body (#842: before, <c>new CelestialBody</c>, which refuses a barycentre since #818 and does not
    /// build a Lagrange point SPICE does not name); for a negative identifier the kernel-backed spacecraft, which reads its
    /// SPK (#542: a managed spacecraft has no state, its ephemeris was a NullReferenceException); the identifier of a star,
    /// 1000000000 and above, an input error (<see cref="RefuseStarIdentifier"/>, #937).
    /// </summary>
    /// <param name="objectId">The NAIF identifier, read from <paramref name="text"/>.</param>
    /// <param name="text">The argument as given: an identifier or a name.</param>
    /// <param name="argument">The name of the argument, for the message.</param>
    /// <param name="epoch">An epoch the SPK of a spacecraft covers, which its constructor reads.</param>
    /// <param name="remedy">What the argument takes, for the message: by default an object of <c>ephemeris</c> and
    /// <c>angular-separation</c>, which may be a site; the object of <c>sub-point</c> takes none.</param>
    /// <exception cref="CliInputException">The identifier of a star.</exception>
    internal static CelestialItem CreateCelestialItem(int objectId, string text, string argument, in Time epoch, string remedy = ObjectRemedy)
    {
        RefuseStarIdentifier(objectId, text, argument, remedy);
        if (SpiceApi.IsSiteId(objectId))
        {
            return SpiceApi.CreateKernelObject(objectId);
        }

        if (int.IsPositive(objectId))
        {
            return CelestialItem.Create(objectId);
        }

        return new Spacecraft(objectId, $"spc{objectId}", epoch);
    }

    /// <summary>
    /// <paramref name="centre"/> when its GM is finite and above 0, which the conversions of orbital parameters and the
    /// two-body motion need (#863, decided by S. Guillet, 2026-12-05: the library refuses it with an
    /// <see cref="InvalidOperationException"/>, exit code 1, and converted before to an eccentricity of +Infinity or a
    /// velocity of zero), otherwise an input error under <paramref name="argument"/>, as #842 reports a centre that is not
    /// a celestial body.
    /// </summary>
    /// <param name="centre">The centre of motion of the orbit, or the observer of the states.</param>
    /// <param name="text">The argument that names it, as given.</param>
    /// <param name="argument">The argument the error is reported under.</param>
    /// <param name="need">What needs the GM, for the message.</param>
    /// <param name="remedy">What to give instead, for the message.</param>
    /// <exception cref="CliInputException">The GM of <paramref name="centre"/> is not finite and above 0.</exception>
    internal static T RequireGravitationalParameter<T>(T centre, string text, string need, string argument, string remedy) where T : ILocalizable
    {
        var gm = centre.GM;
        if (IO.Astrodynamics.OrbitalParameters.OrbitalParameters.IsGravitationalParameter(gm))
        {
            return centre;
        }

        var given = text.Trim();
        var id = centre.NaifId.ToString(CultureInfo.InvariantCulture);
        throw new CliInputException(
            $"{argument}: {need} needs the GM of {(given == id ? id : $"'{given}' ({id})")}, {centre.Name}, finite and above 0, and it has " +
            $"{gm.ToString(CultureInfo.InvariantCulture)} m^3/s^2: a Lagrange point or a site has none, and for a body read from the kernels " +
            $"the kernel pool holds no BODY{id}_GM. {remedy}");
    }

    /// <summary>
    /// The celestial body of an argument that needs one (the body of <c>celestial-body-info</c>, <c>orientation</c> and
    /// <c>sub-point</c>, <c>--body</c> and <c>--center</c>): <c>new CelestialBody(objectId)</c>, but for an identifier
    /// <see cref="CelestialItem.Create"/> builds as another item, a barycentre (0 to 9), a Lagrange point (391 to 395) or an
    /// object of the kernels (NOTO and NEW NORCIA without a frame, <see cref="SpiceApi.IsKernelObjectId"/>), an input error
    /// that names the argument and what was given (#842: the library's error named library calls, and a Lagrange point
    /// SPICE does not name was "no name in SPICE"); the commands that read such an item (<c>ephemeris</c>,
    /// <c>angular-separation</c>, the object of <c>sub-point</c>) build it with <see cref="CreateCelestialItem"/>. The
    /// identifier of a star, 1000000000 and above, is an input error too (<see cref="RefuseStarIdentifier"/>, #937).
    /// </summary>
    /// <param name="objectId">The NAIF identifier, read from <paramref name="text"/>.</param>
    /// <param name="text">The argument as given: an identifier or a name.</param>
    /// <param name="argument">The name of the argument, for the message.</param>
    /// <exception cref="CliInputException">A barycentre, a Lagrange point, an object of the kernels or a star.</exception>
    internal static CelestialBody CreateCelestialBody(int objectId, string text, string argument)
    {
        RefuseStarIdentifier(objectId, text, argument, BodyRemedy);
        string kind;
        switch (objectId)
        {
            case >= 0 and < 10:
                kind = "a barycentre";
                break;
            case >= 391 and <= 395:
                kind = "a Lagrange point";
                break;
            default:
                if (!SpiceApi.IsKernelObjectId(objectId))
                {
                    return new CelestialBody(objectId);
                }

                // NOTO and NEW NORCIA: a body when a loaded kernel gives them a frame (OBJECT_398989_FRAME), as for the
                // library; an identifier SPICE does not name throws the library's ArgumentException (naifId)
                if (CelestialItem.Create(objectId) is CelestialBody body)
                {
                    return body;
                }

                kind = "a station of the kernels without a frame";
                break;
        }

        throw new CliInputException(
            $"{argument}: {Given(objectId, text)} is {kind}, not a celestial body; {BodyRemedy} ephemeris, angular-separation and the object of sub-point read it from its SPK.");
    }

    // What an argument that needs a celestial body takes (#842)
    private const string BodyRemedy = "give a body with a frame (a planet, a moon, the Sun).";

    // What an object of ephemeris and angular-separation takes (CreateLocalizable, CreateCelestialItem)
    private const string ObjectRemedy = "give a body, a barycentre, a Lagrange point, a site or a spacecraft of the loaded kernels.";

    // What the object of sub-point takes: an object of ephemeris but a site, which has no sub-observer point (#681)
    internal const string ProjectedObjectRemedy = "give a body, a barycentre, a Lagrange point or a spacecraft of the loaded kernels.";

    /// <summary>
    /// Refuses the identifier of a star of the library, 1000000000 and above (1000000000 plus its catalog number, internal
    /// <see cref="CelestialItem.FirstStarNaifId"/>), with an input error that names the argument and what was given
    /// (#937): the library builds a star from its catalog, not from an identifier, and refuses such an identifier as a
    /// natural body or a celestial item (#931) with a message that names a library call (<c>new Star(...)</c>), which the
    /// tool printed.
    /// </summary>
    /// <param name="objectId">The NAIF identifier, read from <paramref name="text"/>.</param>
    /// <param name="text">The argument as given: an identifier or a name.</param>
    /// <param name="argument">The name of the argument, for the message.</param>
    /// <param name="remedy">What the argument takes, for the message.</param>
    /// <exception cref="CliInputException">The identifier of a star.</exception>
    private static void RefuseStarIdentifier(int objectId, string text, string argument, string remedy)
    {
        if (objectId >= CelestialItem.FirstStarNaifId)
        {
            throw new CliInputException(
                $"{argument}: {Given(objectId, text)} is the identifier of a star (1000000000 and above: 1000000000 plus its catalog number), which the command does not take; {remedy}");
        }
    }

    /// <summary>
    /// <paramref name="objectId"/> when it is a celestial body SPICE names with the data a CSPICE search reads of it by its
    /// identifier: its radii (<c>BODYnnn_RADII</c>), for the target of an illumination search and a front body or target
    /// of an occultation search modeled as an ellipsoid, and its GM (<c>BODYnnn_GM</c>) too for the target of the
    /// illumination search, which the native layer builds as a celestial body; otherwise an input error under
    /// <paramref name="argument"/>, naming what was given and why (#942: before, the library's
    /// <see cref="ArgumentException"/> naming <c>frontBodyId</c> or <c>targetId</c>, the native message "CelestialItem
    /// id&lt;id&gt; can't be read:", or SPICE's missing radii, exit code 1).
    /// </summary>
    /// <param name="objectId">The NAIF identifier, read from <paramref name="text"/>.</param>
    /// <param name="text">The argument as given: an identifier or a name.</param>
    /// <param name="argument">The name of the argument, for the message.</param>
    /// <param name="role">What the search reads of it, for the message.</param>
    /// <param name="requireGravitationalParameter">Whether the search reads its GM too.</param>
    /// <exception cref="CliInputException">Not a celestial body (a spacecraft, an instrument, a star of the library), one
    /// SPICE does not name, or one without the radii, or the GM, the search reads.</exception>
    internal static int RequireNamedCelestialBody(int objectId, string text, string argument, string role,
        bool requireGravitationalParameter = false)
    {
        RefuseStarIdentifier(objectId, text, argument, NamedBodyRemedy);
        if (!SpiceApi.IsCelestialBodyId(objectId))
        {
            throw new CliInputException(
                $"{argument}: {Given(objectId, text)} is not a celestial body (a spacecraft or an instrument), whose {role} the search reads; {NamedBodyRemedy}");
        }

        DataProvider.CelestialBodyInfo info;
        try
        {
            info = SpiceApi.Instance.GetCelestialBodyInfo(objectId);
        }
        catch (ArgumentException e)
        {
            throw new CliInputException($"{argument}: {Given(objectId, text)}, whose {role} the search reads: {CliContext.OneLine(e.Message)}", e);
        }

        var id = objectId.ToString(CultureInfo.InvariantCulture);
        if (!IsPositive(info.Radii.X) || !IsPositive(info.Radii.Y) || !IsPositive(info.Radii.Z))
        {
            throw new CliInputException(
                $"{argument}: {Given(objectId, text)} has no radii in the loaded kernels (BODY{id}_RADII), whose {role} the search reads; {NamedBodyRemedy}");
        }

        if (requireGravitationalParameter && !IsPositive(info.GM))
        {
            throw new CliInputException(
                $"{argument}: {Given(objectId, text)} has no GM in the loaded kernels (BODY{id}_GM), which the search reads; {NamedBodyRemedy}");
        }

        return objectId;
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0.0;

    // What an argument whose ellipsoid a CSPICE search reads takes (#942)
    private const string NamedBodyRemedy = "give a body the loaded kernels name, with its radii and its GM (a planet, a moon, the Sun).";

    // What was given: the identifier, or the name and its identifier (#842)
    private static string Given(int objectId, string text)
    {
        var given = text.Trim();
        var id = objectId.ToString(CultureInfo.InvariantCulture);
        return given == id ? id : $"'{given}' ({id})";
    }

    /// <summary>
    /// The reader of the orientation of an object relative to <paramref name="referenceFrame"/>, at an epoch: that of a
    /// celestial body (<see cref="CreateCelestialBody"/>, <paramref name="text"/> the argument as given), or, for a negative
    /// identifier, the CK of the spacecraft (#542).
    /// </summary>
    /// <remarks>
    /// A spacecraft is read by its NAIF identifier alone, as the CLI names it: the CK of its structure (the identifier
    /// times 1000) through its clock kernel, with no tolerance (<see cref="SpiceApi.ReadOrientation"/>: the CK segment of
    /// highest priority, <c>ckgp_c</c>'s, with <c>ckgpav_c</c>'s rate when it holds one, #724),
    /// the C-matrix from <paramref name="referenceFrame"/> to the spacecraft with the angular velocity of the spacecraft
    /// relative to <paramref name="referenceFrame"/>, in it: the orientation <see cref="Spacecraft.GetOrientation"/>
    /// gives. A kernel-backed spacecraft would need the name its frame kernel gives it, which the identifier does not
    /// tell, and an SPK; the managed spacecraft built before had an empty attitude record, the identity, whatever its CK.
    /// An epoch the CK does not cover throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    internal static Func<Time, StateOrientation> CreateOrientationReader(int objectId, string text, Frame referenceFrame)
    {
        if (int.IsPositive(objectId))
        {
            var celestialBody = CreateCelestialBody(objectId, text, "object");
            return epoch => celestialBody.GetOrientation(referenceFrame, epoch);
        }

        return epoch =>
        {
            // The window of the one epoch: one record, read in a buffer of one (#563); the step is that of an empty grid
            var read = SpiceApi.Instance.ReadOrientation(new Window(epoch, epoch), objectId, TimeSpan.Zero, referenceFrame, TimeSpan.FromSeconds(1.0)).Single();
            return new StateOrientation(read.Rotation, read.AngularVelocity, epoch, referenceFrame);
        };
    }

    /// <summary>
    /// The epoch of a command argument (D3 of #668, decided by S. Guillet, 2026-11-19): seconds from J2000 followed by an
    /// optional scale tag (<c>631152000.0</c>, <c>631152000.0 UTC</c>, <c>757339200 TT</c>; TDB without a tag, SPICE's
    /// ephemeris time), the CLI's own form, or any string of the grammar of <see cref="Time.Parse(string)"/> (an ISO 8601
    /// date or a CCSDS day of year with an optional time, then <c>Z</c>, an offset or a tag; a Julian date
    /// <c>2458850.0 JD UTC</c> or <c>JD 2458850.0 TDB</c>), read by <see cref="Time.TryParse(string, out Time)"/>.
    /// </summary>
    /// <remarks>
    /// Before 11.0.0 the tag of seconds was UTC or TDB only (<c>757339200 TT</c> threw), a string held UTC when it held a
    /// Z or the letters UTC anywhere, an offset was the machine's local time, and a Julian date went through a double (now
    /// its digits to the nearest tick, at most one tick away).
    /// </remarks>
    /// <remarks>
    /// A calendar, a day of year or a Julian date that names no scale (no <c>Z</c>, offset or tag) is refused, its message
    /// giving the epoch with <c>Z</c> and with a TDB tag (#1040, decided by S. Guillet, 2026-12-20): it was read as TDB
    /// before, 69.18 s from the UTC instant a caller who writes a calendar date usually means, with no notice.
    /// </remarks>
    /// <exception cref="ArgumentException">The epoch is null or empty.</exception>
    /// <exception cref="FormatException">The epoch is of neither form, the message listing the forms, or a calendar, day of
    /// year or Julian date without a scale, the message giving its tagged forms.</exception>
    internal static Time ConvertDateTimeInput(string epoch)
    {
        if (string.IsNullOrWhiteSpace(epoch)) throw new ArgumentException("Value cannot be null or empty.", nameof(epoch));

        var seconds = SecondsFromJ2000.Match(epoch);
        if (seconds.Success &&
            double.TryParse(seconds.Groups["seconds"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            var tag = seconds.Groups["tag"];
            return Time.Create(value, tag.Success ? ScaleOfTag(tag.Value) : TimeScale.TDB);
        }

        if (Time.TryParse(epoch, out var time))
        {
            return time;
        }

        // A string Parse(s) refuses and Parse(s, scale) reads names no scale (#1040): a UTC reading of it exists when it
        // holds a leap second, a TDB reading otherwise
        bool asUtc = Time.TryParse(epoch, TimeScale.UTC, out var utc);
        bool asTdb = Time.TryParse(epoch, TimeScale.TDB, out var tdb);
        if (asUtc || asTdb)
        {
            throw new FormatException(UntaggedEpochMessage(epoch, asUtc ? utc : null, asTdb ? tdb : null));
        }

        throw new FormatException(
            $"'{epoch}' is not an epoch: seconds from J2000 with an optional scale tag, TDB without one (631152000.0 UTC), an ISO 8601 date or a day of year with an optional time then Z, an offset or a scale tag (2024-01-01T21:00:00Z, 2024-172T12:00:00 TT), or a Julian date then a scale tag (2458850.0 JD UTC); the scale tags are UTC, TT, TDT, TDB, TAI and GPS.");
    }

    /// <summary>
    /// The message of an epoch that names no scale (#1040), with the two readings it may have meant: a Julian date followed
    /// by UTC or TDB, a calendar or day of year written as its calendar with <c>Z</c> or with a TDB tag. A UTC reading inside
    /// a leap second is written with its second 60, beside the TDB reading when there is one (a fraction that rounds up
    /// into the leap second), alone otherwise (a second 60, which only UTC holds).
    /// </summary>
    /// <param name="epoch">The text given.</param>
    /// <param name="utc">Its UTC reading, null when there is none.</param>
    /// <param name="tdb">Its TDB reading, null when there is none.</param>
    private static string UntaggedEpochMessage(string epoch, Time? utc, Time? tdb)
    {
        string text = epoch.Trim();
        if (JulianDateMark.IsMatch(text))
        {
            return $"'{epoch}' names no time scale: add a tag, UTC ({text} UTC) or TDB ({text} TDB).";
        }

        // A UTC reading inside a leap second is a TAI time, whose UTC label is 23:59:60 (LS1 of #616)
        if (utc is { Scale: TimeScale.TAI } inLeapSecond)
        {
            string leapSecond = TimeScaleConversions.LeapSecondText(inLeapSecond, ".FFFFFFF") + "Z";
            return tdb is { } tdbReading
                ? $"'{epoch}' names no time scale: add Z for UTC ({leapSecond}) or a tag ({Calendar(tdbReading)} TDB)."
                : $"'{epoch}' names no time scale: add Z for UTC ({leapSecond}), the one scale whose second 60 is a leap second.";
        }

        string calendar = Calendar((utc ?? tdb)!.Value);
        return $"'{epoch}' names no time scale: add Z for UTC ({calendar}Z) or a tag ({calendar} TDB).";

        static string Calendar(Time time) => time.DateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
    }

    /// <summary>The mark of a Julian date, JD, in any case.</summary>
    private static readonly Regex JulianDateMark = new(@"JD", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The scale a tag names, in any case; TT and TDT are TT.
    /// </summary>
    internal static TimeScale ScaleOfTag(string tag) => tag.ToUpperInvariant() switch
    {
        "UTC" => TimeScale.UTC,
        "TT" or "TDT" => TimeScale.TT,
        "TAI" => TimeScale.TAI,
        "GPS" => TimeScale.GPS,
        "TDB" => TimeScale.TDB,
        _ => throw new ArgumentException($"Unknown time scale '{tag}': UTC, TT, TDT, TDB, TAI or GPS.", nameof(tag))
    };

    /// <summary>
    /// Seconds from J2000, then an optional scale tag, in any case.
    /// </summary>
    private static readonly Regex SecondsFromJ2000 = new(
        @"^\s*(?<seconds>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)\s*(?<tag>UTC|TT|TDT|TDB|TAI|GPS)?\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The member of <typeparamref name="T"/> a command argument names, by its description (the value its help lists, e.g.
    /// <c>RA/DEC</c>, <c>RIGHT ASCENSION</c>) or by its member name (<c>RaDec</c>, <c>RightAscension</c>), in any case (#652:
    /// the coordinate system and the coordinate were read by member name only, so the values the help showed were rejected).
    /// </summary>
    /// <exception cref="ArgumentException">The value names no member: the message lists the values the command reads, and
    /// <see cref="ArgumentException.ParamName"/> is <paramref name="parameterName"/>.</exception>
    internal static T ParseEnumeration<T>(string value, string parameterName) where T : struct, Enum
    {
        foreach (var member in Enum.GetValues<T>())
        {
            if (member.GetDescription().Equals(value, StringComparison.InvariantCultureIgnoreCase) ||
                member.ToString().Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                return member;
            }
        }

        throw new ArgumentException(
            $"Unknown {parameterName} '{value}': the command reads {string.Join(", ", Enum.GetValues<T>().Select(x => x.GetDescription()))}, in any case, or the member names {string.Join(", ", Enum.GetValues<T>())}.",
            parameterName);
    }

    /// <summary>
    /// The frame a command argument names, the one rule of every command (#657): ICRF or J2000, in any case, is
    /// <see cref="Frame.ICRF"/>, whose name is J2000, so that every path labels it J2000; any other name is
    /// <c>new Frame(name)</c>, which the library routes by its name (TEME, GCRF, CIRS, TIRS: the managed frames, #656).
    /// Before 11.0.0 <c>ephemeris</c>, <c>orientation</c> and <c>geometry-finder</c> rewrote ICRF as <c>j2000</c>, which
    /// the SPICE path printed as given and a site observer as J2000.
    /// </summary>
    /// <exception cref="ArgumentException">The name is null, empty or blank.</exception>
    internal static Frame ResolveFrame(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A frame name is required.", nameof(name));
        }

        return name.Equals("ICRF", StringComparison.OrdinalIgnoreCase) || name.Equals(Frame.ICRF.Name, StringComparison.OrdinalIgnoreCase)
            ? Frame.ICRF
            : new Frame(name);
    }

    /// <summary>The embedded EGM2008 model of the Earth to <paramref name="degree"/>, read from a fresh stream: its own constants, in the
    /// body-fixed frame of the Earth of the command (the ITRS with <c>--eop</c>).</summary>
    internal static GeopotentialModelParameters EarthGeopotential(ushort degree) =>
        new(typeof(PropagateCommand).Assembly.GetManifestResourceStream("IO.Astrodynamics.CLI.Data.EGM2008_to100_TideFree.txt"), degree,
            PlanetsAndMoons.Earth, PlanetsAndMoons.EarthBody.Frame, GeopotentialModelParameters.Egm2008(0).GravitationalParameter,
            GeopotentialModelParameters.Egm2008(0).ReferenceRadius);
}
