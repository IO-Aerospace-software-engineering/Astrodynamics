// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
namespace IO.Astrodynamics.Frames;

/// <summary>
/// Terrestrial Intermediate Reference System (TIRS).
/// Combines CIRS with Earth rotation angle (ERA).
/// The CIO-based model first forms <c>ICRF → TIRS</c>; this class returns the inverse,
/// <c>TIRS → ICRF</c>, from <see cref="GetStateOrientationToIcrf(Time)"/>.
/// </summary>
/// <remarks>
/// <para>
/// Polar motion, which leads to the ITRS, is not applied: only UT1 - UTC is taken from the Earth orientation parameters
/// (<see cref="IersEarthOrientationParameters"/> reads those of the IERS), up to 17 m on the ground from the ITRS
/// between 2000 and 2026; <see cref="ItrsFrame"/> adds the pole (#340).
/// </para>
/// <para>
/// The model follows the data (#993): without Earth orientation parameters (<see cref="TirsFrame()"/>, <see cref="NullEop"/>,
/// <see cref="Frame.TIRS"/>) the precession-nutation is IAU 2006/2000B, as before; with any other provider, the IERS
/// conventional IAU 2006/2000A with the provider's celestial pole offsets dX, dY (<see cref="CirsFrame"/>), up to 29.8 mm
/// of the model and the offsets apart. Two instances are equal by their name (#562), whatever their models.
/// </para>
/// </remarks>
public sealed class TirsFrame : Frame
{
    /// <summary>
    /// Earth rotation rate, the rate of the Earth rotation angle (rad/s): 2π × 1.00273781191135448 / 86400.
    /// </summary>
    /// <remarks>
    /// IAU SOFA, <c>iauPvtob</c> (release 2023-10-11), constant <c>OM</c>, which gives the velocity of an Earth-fixed
    /// point in the CIRS as Ω ẑ × r. As there, the rate is per UT1 second, and the angular velocity of the CIP
    /// itself (precession-nutation, a few 1e-12 rad/s) is not added.
    /// </remarks>
    internal const double EarthRotationRate = 2.0 * System.Math.PI * 1.00273781191135448 / 86400.0;

    private readonly IEarthOrientationParameters _eop;
    private readonly CipNodes _nodes = new();

    /// <summary>
    /// Builds a TIRS frame without Earth orientation parameters (<see cref="NullEop"/>, UT1 = UTC).
    /// The frame is then off by the actual UT1 - UTC, within 0.9 s: up to about 13.5 arcseconds of Earth
    /// rotation angle, about 420 m for a point fixed on the equator.
    /// </summary>
    public TirsFrame() : this(NullEop.Instance)
    {
    }

    /// <summary>
    /// Builds a TIRS frame that takes UT1 - UTC from the given provider.
    /// </summary>
    /// <param name="eop">Earth orientation parameters; <c>null</c> falls back to <see cref="NullEop"/>,
    /// with the accuracy described on <see cref="TirsFrame()"/>. A provider other than <see cref="NullEop"/> gives the
    /// IAU 2006/2000A precession-nutation with its celestial pole offsets (#993).</param>
    public TirsFrame(IEarthOrientationParameters eop) : base("TIRS")
    {
        _eop = eop ?? NullEop.Instance;
    }

    public override StateOrientation GetStateOrientationToIcrf(Time epoch)
    {
        if (OrientationCache != null)
            return OrientationCache.GetOrientation(epoch);

        return LastOrientation(epoch, ComputeOrientation);
    }

    private StateOrientation ComputeOrientation(Time date)
    {
        var rotation = IauChain.IsConventional(_eop)
            ? TirsToIcrf(date, EarthOrientationValues.Ut1AndOffsetsOf(_eop, date.ConvertTo(TimeScale.UTC)), _nodes)
            : TirsToIcrf(date, _eop);

        // Angular velocity of ICRF relative to TIRS, in TIRS axes: the convention of the SPICE frames, see
        // GetStateOrientationToIcrf. TIRS turns at the ERA rate about the CIP, its z-axis.
        var angularVelocity = new Vector3(0.0, 0.0, -EarthRotationRate);

        return new StateOrientation(rotation, angularVelocity, date, this);
    }

    /// <summary>
    /// TIRS → ICRF of IAU 2006/2000B with UT1 from the provider (<see cref="NullEop"/>: UT1 = UTC), the model of a frame
    /// without Earth orientation parameters, bit for bit as before #993.
    /// </summary>
    internal static Quaternion TirsToIcrf(Time date, IEarthOrientationParameters eop)
    {
        var tdb = date.ConvertTo(TimeScale.TDB);
        return TirsToIcrf(date, IauChain.Iau2000B(tdb.Centuries()), Ut1.DaysFromJ2000(date, eop));
    }

    /// <summary>
    /// TIRS → ICRF of the IERS conventional rotation (#993): IAU 2006/2000A with the celestial pole offsets of
    /// <paramref name="values"/>, UT1 from them, the CIP of the model interpolated from the nodes of the frame (#1018).
    /// </summary>
    internal static Quaternion TirsToIcrf(Time date, in EarthOrientationValues values, CipNodes nodes)
    {
        var tdb = date.ConvertTo(TimeScale.TDB);
        return TirsToIcrf(date, IauChain.Conventional(nodes, tdb.Centuries(), values.DX, values.DY), Ut1.DaysFromJ2000(date, values.DeltaUt1));
    }

    private static Quaternion TirsToIcrf(Time date, in Rotation3 qt, double ut1DaysFromJ2000)
    {
        // Earth Rotation Angle
        // Two-part Julian date (J2000 + days elapsed), so that the ERA keeps the 0.1 µs resolution of the epoch; inside a
        // leap second UT1 follows iauUtcut1 (#830)
        double era = Iau2006Model.EarthRotationAngle(TimeSystem.Time.JulianDateJ2000, ut1DaysFromJ2000);

        // Compose the inverse of the standard ICRF -> TIRS chain to obtain TIRS -> ICRF.
        var eraMatrix = Rotation3.Z(era);
        return qt.Transpose().Multiply(eraMatrix).ToQuaternion();
    }
}
