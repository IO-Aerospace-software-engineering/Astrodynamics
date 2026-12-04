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
/// Polar motion, which leads to the ITRS, is not applied: only UT1 - UTC is taken from the Earth orientation parameters
/// (<see cref="IersEarthOrientationParameters"/> reads those of the IERS), up to 17 m on the ground from the ITRS
/// between 2000 and 2026; <see cref="ItrsFrame"/> adds the pole (#340).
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
    /// with the accuracy described on <see cref="TirsFrame()"/>.</param>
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
        var tdb = date.ConvertTo(TimeScale.TDB);
        double t = tdb.Centuries();

        // Build Q(t), the CIO-based precession-nutation matrix (ICRF -> CIRS).
        var (x, y) = Iau2006Model.CipXY(t);
        double s = Iau2006Model.CioLocator(t, x, y);
        var qt = Iau2006Model.PrecessionNutationMatrix(x, y, s);

        // Earth Rotation Angle
        // Two-part Julian date (J2000 + days elapsed), so that the ERA keeps the 0.1 µs resolution of the epoch; inside a
        // leap second UT1 follows iauUtcut1 (#830)
        double jdUt1High = TimeSystem.Time.JulianDateJ2000;
        double jdUt1Low = Ut1.DaysFromJ2000(date, _eop);
        double era = Iau2006Model.EarthRotationAngle(jdUt1High, jdUt1Low);

        // Compose the inverse of the standard ICRF -> TIRS chain to obtain TIRS -> ICRF.
        var eraMatrix = Matrix.CreateRotationMatrixZ(era);
        var tirs2icrf = qt.Transpose().Multiply(eraMatrix);
        var rotation = tirs2icrf.ToQuaternion();

        // Angular velocity of ICRF relative to TIRS, in TIRS axes: the convention of the SPICE frames, see
        // GetStateOrientationToIcrf. TIRS turns at the ERA rate about the CIP, its z-axis.
        var angularVelocity = new Vector3(0.0, 0.0, -EarthRotationRate);

        return new StateOrientation(rotation, angularVelocity, date, this);
    }
}
