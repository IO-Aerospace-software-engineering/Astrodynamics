// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// International Terrestrial Reference System (ITRS), the end of the IAU CIO-based chain
/// <c>GCRF → CIRS → TIRS → ITRS</c>: <see cref="TirsFrame"/> turned by the polar motion of the given Earth orientation
/// parameters (#340). <see cref="GetStateOrientationToIcrf(Time)"/> returns ITRS → ICRF.
/// </summary>
/// <remarks>
/// <para>
/// SOFA's <c>iauC2tcio</c>: <c>[ITRS] = rpom · R3(ERA) · Q · [GCRS]</c>, with <c>rpom</c> =
/// <see cref="Iau2006Model.PolarMotionMatrix"/>(x_p, y_p, s'), which maps TIRS to ITRS, s' =
/// <see cref="Iau2006Model.TioLocator"/>, and UT1, x_p and y_p from the provider at the UTC of the epoch. Its angular
/// velocity, of ICRF relative to ITRS in ITRS axes (the convention of the SPICE frames), is <c>rpom · (0, 0, −Ω)</c>, the
/// rate of TIRS turned into ITRS axes; the rate of the pole itself (about 1e-13 rad/s) is left out, as the rate of the CIP
/// is for TIRS.
/// </para>
/// <para>
/// With <see cref="IersEarthOrientationParameters"/>, measured from 2000 to 2026 on the ground (the equatorial radius):
/// within 1.2 mas (3.6 cm) of SOFA's IERS conventional rotation (IAU 2006/2000A with dX/dY), most of it the nutation
/// offsets dX/dY the frame leaves out, and within 8.7 mas (27 cm) of SPICE's ITRF93 of <c>earth_latest_high_prec.bpc</c>
/// (IAU 1976/1980 theory). Without polar motion, TIRS with UT1 is up to 17 m from the ITRS; <see cref="Frame.TIRS"/>
/// (UT1 = UTC) up to 314 m.
/// </para>
/// <para>
/// The frame is routed by its type, as <see cref="TirsFrame"/>, by both data providers, the ephemeris reads and
/// <c>SpiceApi.TransformFrame</c>; a frame built by the name <c>ITRS</c> is not, since a name carries no Earth orientation
/// parameters: SPICE does not know it and the call throws <see cref="ArgumentException"/>. Two instances are equal by
/// their name (#562), whatever their parameters. An epoch outside the parameters throws, as the provider does
/// (<see cref="InvalidOperationException"/> for <see cref="IersEarthOrientationParameters"/>).
/// </para>
/// </remarks>
public sealed class ItrsFrame : Frame
{
    private readonly IEarthOrientationParameters _eop;
    private readonly TirsFrame _tirs;

    /// <summary>
    /// Builds the ITRS of the given Earth orientation parameters.
    /// </summary>
    /// <param name="eop">The Earth orientation parameters: UT1 − UTC and the polar motion, read at the UTC of each epoch,
    /// such as <see cref="IersEarthOrientationParameters.Load"/> reads. <see cref="NullEop.Instance"/>, given explicitly, makes
    /// the frame TIRS turned by s' alone, up to 314 m from the ITRS (see <see cref="NullEop"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="eop"/> is null: unlike <see cref="TirsFrame"/>, which falls
    /// back to <see cref="NullEop"/>, the ITRS has no meaning without polar motion.</exception>
    public ItrsFrame(IEarthOrientationParameters eop) : base("ITRS")
    {
        ArgumentNullException.ThrowIfNull(eop);
        _eop = eop;
        _tirs = new TirsFrame(eop);
    }

    /// <remarks>
    /// Computed at each epoch, the orientation of the last epoch kept (#541); read from the orientation cache of a
    /// propagation where one is active on the thread for this frame (<see cref="Frame.UseOrientationCache"/>).
    /// </remarks>
    public override StateOrientation GetStateOrientationToIcrf(Time epoch)
    {
        if (OrientationCache != null)
            return OrientationCache.GetOrientation(epoch);

        return LastOrientation(epoch, ComputeOrientation);
    }

    private StateOrientation ComputeOrientation(Time date)
    {
        // TIRS -> ICRF, UT1 from the provider
        var tirsToIcrf = Matrix.FromQuaternion(_tirs.GetStateOrientationToIcrf(date).Rotation);

        // rpom, TIRS -> ITRS, at the TIO locator s' of TT centuries (from TDB, as the chain: 1e-12 rad of precession)
        var utc = date.ConvertTo(TimeScale.UTC);
        double sp = Iau2006Model.TioLocator(date.ConvertTo(TimeScale.TDB).Centuries());
        var rpom = Iau2006Model.PolarMotionMatrix(_eop.GetXp(utc), _eop.GetYp(utc), sp);

        // ITRS -> ICRF = (TIRS -> ICRF) · rpomᵀ
        var rotation = tirsToIcrf.Multiply(rpom.Transpose()).ToQuaternion();

        // The angular velocity of ICRF relative to TIRS, (0, 0, -Ω) in TIRS axes, in ITRS axes
        var angularVelocity = rpom * new Vector3(0.0, 0.0, -TirsFrame.EarthRotationRate);

        return new StateOrientation(rotation, angularVelocity, date, this);
    }
}
