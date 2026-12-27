// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.ComponentModel;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// CCSDS reference frames supported by the IO.Astrodynamics framework.
/// </summary>
/// <remarks>
/// The CCSDS OMM schema allows any string for REF_FRAME, but this enum
/// is restricted to frames that can be processed by the framework.
/// Maps to IO.Astrodynamics.Frames.Frame instances. The ITRF names (<see cref="ITRF93"/> and the values after
/// <see cref="FK4"/>, added by #994 at the end so that the earlier values keep their numbers) give the Earth's body-fixed
/// frame of the process.
/// </remarks>
public enum CcsdsReferenceFrame
{
    /// <summary>
    /// International Celestial Reference Frame (IERS standard).
    /// Maps to Frame.ICRF (SPICE J2000, treated as ICRF-aligned): exact.
    /// </summary>
    [Description("ICRF")]
    ICRF,

    /// <summary>
    /// Earth Mean Equator and Equinox of J2000.
    /// Read in Frame.ICRF, the values of the message turned by the 23.147 mas of the IAU 2006 frame bias
    /// (0.76 m on a LEO position, 4.73 m on a GEO position; ignored before 13.4.0).
    /// A message that names its frame <c>J2000</c>, the same for CCSDS (502.0-B-3, annex D), is read as this value too (as the
    /// ICRF before 13.5.0): for SPICE that name is <see cref="Frames.Frame.ICRF"/>.
    /// </summary>
    [Description("EME2000")]
    EME2000,

    /// <summary>
    /// Geocentric Celestial Reference Frame (IAU standard).
    /// Shares the ICRF axes. Maps to Frame.ICRF: exact.
    /// </summary>
    [Description("GCRF")]
    GCRF,

    /// <summary>
    /// True Equator Mean Equinox frame (used by SGP4/SDP4).
    /// Maps to Frame.TEME.
    /// </summary>
    [Description("TEME")]
    TEME,

    /// <summary>
    /// International Terrestrial Reference Frame 1993 (Earth body-fixed), SPICE's spelling.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise
    /// (an explicit <c>ITRF93</c> then reinterpreted as the ITRS, by up to 27 cm).
    /// </summary>
    [Description("ITRF93")]
    ITRF93,

    /// <summary>
    /// Ecliptic coordinate system at epoch J2000.
    /// Maps to Frame.ECLIPJ2000.
    /// </summary>
    [Description("ECLIPJ2000")]
    ECLIPJ2000,

    /// <summary>
    /// Ecliptic coordinate system at epoch B1950.
    /// Maps to Frame.ECLIPB1950.
    /// </summary>
    [Description("ECLIPB1950")]
    ECLIPB1950,

    /// <summary>
    /// Equatorial coordinate system at epoch B1950.
    /// Maps to Frame.B1950.
    /// </summary>
    [Description("B1950")]
    B1950,

    /// <summary>
    /// Fourth Fundamental Catalog (FK4) coordinate system.
    /// Maps to Frame.FK4.
    /// </summary>
    [Description("FK4")]
    FK4,

    /// <summary>
    /// The International Terrestrial Reference Frame, no realization named (the CDM's only terrestrial value).
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF")]
    ITRF,

    /// <summary>
    /// The International Terrestrial Reference Frame 1993, CCSDS's spelling <c>ITRF-93</c> (a name the standard does not
    /// write as a C# identifier, so in Pascal case, as <see cref="Aberration.LtS"/>).
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF-93")]
    Itrf1993,

    /// <summary>
    /// The International Terrestrial Reference Frame 1997, CCSDS's spelling <c>ITRF-97</c> (in Pascal case, as
    /// <see cref="Itrf1993"/>).
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF-97")]
    Itrf1997,

    /// <summary>
    /// The International Terrestrial Reference Frame 2000. The name written for a state in the ITRS (an <see cref="Frames.ItrsFrame"/>) in an OPM or OMM.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF2000")]
    ITRF2000,

    /// <summary>
    /// The International Terrestrial Reference Frame 2005.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF2005")]
    ITRF2005,

    /// <summary>
    /// The International Terrestrial Reference Frame 2008.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF2008")]
    ITRF2008,

    /// <summary>
    /// The International Terrestrial Reference Frame 2014.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF2014")]
    ITRF2014,

    /// <summary>
    /// The International Terrestrial Reference Frame 2020.
    /// Read as the Earth's body-fixed frame of the process, as every ITRF name (#994): the ITRS of
    /// <see cref="Configuration.EarthOrientationParameters"/> when they are set, SPICE's <c>ITRF93</c> otherwise.
    /// The SANA spelling of this name is confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    [Description("ITRF2020")]
    ITRF2020
}
