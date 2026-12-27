// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.ComponentModel;
using System.Reflection;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The CCSDS name of a frame of the library, the <c>REF_FRAME</c> and <c>MAN_REF_FRAME</c> the OPM and OEM writers emit
/// (#339, decided by S. Guillet, 2026-11-18).
/// </summary>
/// <remarks>
/// <see cref="Frame.ICRF"/> (the SPICE frame <c>J2000</c>) and <see cref="Frame.GCRF"/> have the same axes: whichever of the
/// two a state carries, the name follows its centre, <c>GCRF</c> about the Earth and <c>ICRF</c> about any other centre
/// (<see cref="IcrfAxes"/>). An <see cref="ItrsFrame"/> is written <c>ITRF2000</c> (#994). Every other frame keeps its name, which is the CCSDS one for
/// <see cref="Frame.TEME"/> (<c>TEME</c>, which the OPM writers never reach: <see cref="ToOpmFrame"/>), <c>ITRF93</c>, <c>ECLIPJ2000</c>, <c>B1950</c> and <c>FK4</c>, the values of
/// <see cref="CcsdsReferenceFrame"/>. Before 11.0.0 the writers wrote <c>J2000</c>, the SPICE name, which a
/// message reads as another frame. The reader maps <c>ICRF</c> and <c>GCRF</c> back onto <see cref="Frame.ICRF"/>.
/// <para>
/// <c>J2000</c> has two meanings. For SPICE, and so for the frames of the library, it is the ICRF, the <see cref="Frame.Name"/> of
/// <see cref="Frame.ICRF"/>. In a message it is <c>EME2000</c>, 23 mas from it: CCSDS 502.0-B-3 gives both the meaning "Earth Mean
/// Equator and Equinox of J2000" (annex D and 3.2.3.3; #1104, decided by S. Guillet, 2026-12-27; before 13.5.0 it was read as the
/// ICRF). So the name of a frame of the library never goes to <see cref="Parse"/> nor <see cref="ToFrame(string)"/>:
/// <see cref="ToCcsdsName"/> gives its CCSDS name.
/// </para>
/// </remarks>
internal static class CcsdsFrameNames
{
    /// <summary>
    /// The name written for a state in the ITRS (an <see cref="ItrsFrame"/>, #994): <c>ITRF2000</c>, the realization the
    /// design of #994 chose (its SANA spellings, and the realization of IERS Bulletin A, confirmed by S. Guillet,
    /// 2026-12-18). Every ITRF name is read back as the Earth's body-fixed frame of the process.
    /// </summary>
    internal const string Itrs = "ITRF2000";

    /// <summary>
    /// The warning of the validators on a <c>REF_FRAME</c> of <c>J2000</c> (<see cref="IsJ2000"/>), which is read: the OPMs this
    /// library wrote before 11.0.0 have this name on values in the ICRF, in their <c>MAN_REF_FRAME</c> too, which gets no warning of its own (#339, #1104).
    /// </summary>
    internal const string J2000Warning =
        "Reference frame 'J2000' is read as EME2000, 23 mas from the ICRF. A message whose values are on the axes of the ICRF " +
        "must name GCRF or ICRF: an OPM written by this library before 11.0.0, in REF_FRAME and in each MAN_REF_FRAME.";

    // SPICE's name of the ICRF, and another name of EME2000 in a message
    private const string J2000 = "J2000";

    /// <summary>
    /// The name of the axes of the ICRF in a message, by the centre of its positions (decided by S. Guillet, 2026-12-27):
    /// <c>GCRF</c> from the centre of the Earth (NAIF 399 only), <c>ICRF</c> from any other centre. The axes, and so the
    /// values, are the same.
    /// </summary>
    /// <param name="center">The centre of the positions.</param>
    /// <returns>The frame to name.</returns>
    internal static CcsdsReferenceFrame IcrfAxes(ILocalizable center) =>
        center.NaifId == PlanetsAndMoons.Earth.NaifId ? CcsdsReferenceFrame.GCRF : CcsdsReferenceFrame.ICRF;

    /// <summary>
    /// Whether a frame has the axes of the ICRF: <see cref="Frame.ICRF"/>, <see cref="Frame.GCRF"/>, or a frame built by the SPICE
    /// name <c>J2000</c> with blanks around it, which SPICE reads as the same and a message would read as EME2000.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True for one of the two.</returns>
    internal static bool HasIcrfAxes(Frame frame) => PropagatorBase.SameAxes(frame, Frame.ICRF) || IsJ2000(frame.Name);

    /// <summary>Refuses a frame centred on the Earth, <c>GCRF</c> or an ITRF, for an orbit about another body.</summary>
    /// <param name="frame">The frame asked.</param>
    /// <param name="center">The centre of the orbit.</param>
    /// <param name="objectName">The name of the object, for the message.</param>
    /// <exception cref="ArgumentException">The frame is centred on the Earth and the orbit is not (<c>options</c>).</exception>
    internal static void CheckCenter(CcsdsReferenceFrame frame, ILocalizable center, string objectName)
    {
        if ((frame == CcsdsReferenceFrame.GCRF || IsItrf(frame)) && center.NaifId != PlanetsAndMoons.Earth.NaifId)
        {
            throw new ArgumentException(
                $"The orbit of {objectName} is about {center.Name}: the {(IsItrf(frame) ? "ITRF is the frame of" : "GCRF is centred on")} the Earth. Take ICRF.",
                "options");
        }
    }

    /// <summary>
    /// The CCSDS name of a frame: <paramref name="icrfAxes"/> for <see cref="Frame.ICRF"/> and <see cref="Frame.GCRF"/>,
    /// <see cref="Itrs"/> (<c>ITRF2000</c>) for an <see cref="ItrsFrame"/> (#994), the frame's own name otherwise.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="icrfAxes">The name the message gives to the axes of the ICRF: that of its centre (<see cref="IcrfAxes"/>)
    /// or the one its caller asks for, one name for the whole message.</param>
    /// <returns>The name to write under <c>REF_FRAME</c> or <c>MAN_REF_FRAME</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="frame"/> is null.</exception>
    internal static string ToCcsdsName(Frame frame, CcsdsReferenceFrame icrfAxes)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame is ItrsFrame)
        {
            return Itrs;
        }

        return HasIcrfAxes(frame) ? NameOf(icrfAxes) : frame.Name;
    }

    /// <summary>
    /// The state an OPM writes: a state in TEME turned into <see cref="Frame.ICRF"/> at its epoch, its covariance with it,
    /// since CCSDS 502.0-B-3 keeps TEME for the OMM (3.2.3.3 and 4.2.4.9, verified on the text; #1057, decided by
    /// S. Guillet, 2026-12-23), and so a state in another frame when the caller asks for these axes; any other state itself.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="icrfAxesAsked">Whether the message must be on the axes of the ICRF.</param>
    /// <returns>The state to write, whose frame names <c>REF_FRAME</c>.</returns>
    internal static StateVector ToOpmFrame(StateVector state, bool icrfAxesAsked = false) =>
        SpiceApi.IsTeme(state.Frame) || (icrfAxesAsked && !HasIcrfAxes(state.Frame)) ? state.ToFrame(Frame.ICRF) : state;

    /// <summary>
    /// The frame of <see cref="CcsdsReferenceFrame"/> a frame keyword names, trimmed and in any letter case (#749), null when
    /// it is none of them. <c>J2000</c> is <see cref="CcsdsReferenceFrame.EME2000"/> (#1104).
    /// </summary>
    /// <param name="name">The value of the keyword as the message gives it.</param>
    /// <returns>The parsed frame, or null.</returns>
    internal static CcsdsReferenceFrame? Parse(string name)
    {
        foreach (var frame in Enum.GetValues<CcsdsReferenceFrame>())
        {
            if (NameOf(frame).Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return frame;
            }
        }

        return IsJ2000(name) ? CcsdsReferenceFrame.EME2000 : null;
    }

    /// <summary>Whether a frame keyword is <c>J2000</c>, trimmed and in any letter case: another name of EME2000 (#1104).</summary>
    /// <param name="name">The value of the keyword.</param>
    /// <returns>True for this name.</returns>
    internal static bool IsJ2000(string name) => Is(name, J2000);

    /// <summary>
    /// Whether two frame keywords name one frame: the same text, trimmed and in any letter case (#749), or two names of one
    /// value of <see cref="CcsdsReferenceFrame"/>, <c>EME2000</c> and <c>J2000</c> (#1104).
    /// </summary>
    /// <param name="name">The value of a keyword.</param>
    /// <param name="other">The value of the other.</param>
    /// <returns>True for one frame. <c>ICRF</c> and <c>GCRF</c>, two values, are not.</returns>
    internal static bool AreSame(string name, string other) => Is(name, other.Trim()) || (Parse(name) is { } frame && frame == Parse(other));

    /// <summary>The name of a frame of <see cref="CcsdsReferenceFrame"/> in a message.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The value of the keyword.</returns>
    internal static string NameOf(CcsdsReferenceFrame frame)
    {
        var symbol = frame.ToString();
        return typeof(CcsdsReferenceFrame).GetField(symbol)?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? symbol;
    }

    /// <summary>
    /// Whether a frame keyword names the radial, transverse and normal axes of the orbit: <c>RTN</c> or <c>RSW</c>, two names
    /// of the same axes, or one of the two versions of the SANA registry, <c>RSW_INERTIAL</c> and <c>RSW_ROTATING</c>
    /// (<see cref="IsRotating"/>), trimmed and in any letter case. The registry lists no <c>RTN_INERTIAL</c> nor
    /// <c>RTN_ROTATING</c>.
    /// </summary>
    /// <param name="name">The value of the keyword.</param>
    /// <returns>True for one of these names.</returns>
    internal static bool IsRtn(string name) => Is(name, "RTN") || Is(name, "RSW") || Is(name, "RSW_INERTIAL") || Is(name, RswRotating);

    /// <summary>
    /// Whether a frame keyword names the axes along the velocity: <c>TNW</c>, or one of the two versions of the SANA registry,
    /// <c>TNW_INERTIAL</c> and <c>TNW_ROTATING</c> (<see cref="IsRotating"/>), trimmed and in any letter case.
    /// </summary>
    /// <param name="name">The value of the keyword.</param>
    /// <returns>True for one of these names.</returns>
    internal static bool IsTnw(string name) => Is(name, "TNW") || Is(name, "TNW_INERTIAL") || Is(name, TnwRotating);

    /// <summary>
    /// Whether a frame keyword names local axes in their rotating version, <c>RSW_ROTATING</c> or <c>TNW_ROTATING</c>: the
    /// velocities are those relative to the rotating axes. A bare <c>RTN</c>, <c>RSW</c> or <c>TNW</c> is the inertial version
    /// (decided by S. Guillet, 2026-12-23).
    /// </summary>
    /// <param name="name">The value of the keyword.</param>
    /// <returns>True for one of the two names.</returns>
    internal static bool IsRotating(string name) => Is(name, RswRotating) || Is(name, TnwRotating);

    private const string RswRotating = "RSW_ROTATING";
    private const string TnwRotating = "TNW_ROTATING";

    private static bool Is(string name, string symbol) => name.Trim().Equals(symbol, StringComparison.OrdinalIgnoreCase);

    /// <summary>The frame of a <c>REF_FRAME</c> as the message gives it (<see cref="Parse"/>, then the frame it names).</summary>
    /// <param name="name">The value of the keyword.</param>
    /// <returns>The frame of the message.</returns>
    internal static Frame ToFrame(string name) => ToFrame(Parse(name), name);

    /// <summary>
    /// The frame of a <c>REF_FRAME</c>: CCSDS <c>ICRF</c> and <c>GCRF</c> onto <see cref="Frame.ICRF"/>, <c>EME2000</c> (or
    /// <c>J2000</c>) onto the internal <see cref="Eme2000Frame"/>, 23 mas from it, which the conversions turn to the ICRF (before 13.4.0
    /// <see cref="Frame.ICRF"/>, the bias ignored), <c>TEME</c> onto <see cref="Frame.TEME"/>, every ITRF name
    /// (<see cref="IsItrf"/>) onto the Earth's body-fixed frame of the process (<see cref="EarthFixedFrame"/>, #994), any
    /// other value the frame of its name, trimmed (#749).
    /// </summary>
    /// <param name="frame">The parsed frame, null when the value is none of <see cref="CcsdsReferenceFrame"/>.</param>
    /// <param name="name">The value of <c>REF_FRAME</c> as the message gives it.</param>
    /// <returns>The frame of the message.</returns>
    internal static Frame ToFrame(CcsdsReferenceFrame? frame, string name) => frame switch
    {
        CcsdsReferenceFrame.ICRF => Frame.ICRF,
        CcsdsReferenceFrame.EME2000 => Eme2000Frame.Instance,
        CcsdsReferenceFrame.GCRF => Frame.ICRF,
        CcsdsReferenceFrame.TEME => Frame.TEME,
        { } itrf when IsItrf(itrf) => EarthFixedFrame(),
        _ => new Frame(name.Trim())
    };

    /// <summary>
    /// Whether a <c>REF_FRAME</c> names the ITRF: <c>ITRF93</c> (SPICE's spelling), <c>ITRF</c>, <c>ITRF-93</c>,
    /// <c>ITRF-97</c>, <c>ITRF2000</c>, <c>ITRF2005</c>, <c>ITRF2008</c>, <c>ITRF2014</c> and <c>ITRF2020</c> (#994).
    /// </summary>
    /// <param name="frame">The parsed frame.</param>
    /// <returns>True for an ITRF name.</returns>
    internal static bool IsItrf(CcsdsReferenceFrame frame) => frame is CcsdsReferenceFrame.ITRF93 or CcsdsReferenceFrame.ITRF
        or CcsdsReferenceFrame.Itrf1993 or CcsdsReferenceFrame.Itrf1997 or CcsdsReferenceFrame.ITRF2000
        or CcsdsReferenceFrame.ITRF2005 or CcsdsReferenceFrame.ITRF2008 or CcsdsReferenceFrame.ITRF2014
        or CcsdsReferenceFrame.ITRF2020;

    /// <summary>
    /// The Earth's body-fixed frame of the process, the frame every ITRF name of a message is read in (#994, choice E):
    /// the ITRS of <see cref="Configuration.EarthOrientationParameters"/> when they are set (an explicit <c>ITRF93</c>
    /// then reinterpreted by up to 27 cm, on purpose), otherwise SPICE's <c>ITRF93</c>, the frame <c>ITRF93</c> gave
    /// before, bit for bit.
    /// </summary>
    /// <returns>The frame.</returns>
    internal static Frame EarthFixedFrame() => (Frame)Configuration.Instance.EarthFixedFrame ?? new Frame("ITRF93");
}
