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
/// The IERS conventional rotation of the IERS Conventions (2010), chapter 5, for a provider other than <see cref="NullEop"/>
/// (#993): the precession-nutation of IAU 2006/2000A with the provider's celestial pole offsets dX, dY, the route of SOFA's
/// <c>iauC2t06a</c>, and, with <see cref="IersEarthOrientationParameters"/>, the pole and UT1 carrying the sub-daily ocean
/// tide and libration terms. Measured on the ground (the equatorial radius): within 8.4e-12 rad (0.05 mm) of SOFA's
/// conventional rotation given the same parameters; with those of <see cref="IersEarthOrientationParameters"/>
/// (finals2000A, Bulletin A) within 7.2 cm (RMS 1.16 cm) of it with the parameters of IERS 20 C04 from 2010 to 2026,
/// Bulletin A's own UT1 the most of it, and within 9.1 mas (28 cm) of SPICE's ITRF93 of <c>earth_latest_high_prec.bpc</c>
/// (IAU 1976/1980 theory) from 2016-12 to 2026-02 (<c>tools/eop_reference</c>, <c>tools/sofa_reference/itrs_ref.c</c>,
/// <c>ItrsFrameTests</c>; before #993, the IAU 2006/2000B model without dX/dY was 3.6 cm from the conventional rotation).
/// With <see cref="NullEop"/> the frame is the IAU 2006/2000B TIRS turned by s' alone. Without polar motion, TIRS with UT1
/// is up to 17 m from the ITRS; <see cref="Frame.TIRS"/> (UT1 = UTC) up to 314 m, from 2000 to 2026.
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
    private readonly CipNodes _nodes = new();

    /// <summary>
    /// Builds the ITRS of the given Earth orientation parameters.
    /// </summary>
    /// <remarks>
    /// The frame is named ITRS whatever its parameters, and a frame is its name (#562): two instances built from different
    /// parameters (two files, or a file and <see cref="NullEop"/>) are equal, and <see cref="Frame.ToFrame(Frame, Time)"/> between them,
    /// or to <c>new Frame("ITRS")</c>, is the identity. Keep one instance per set of parameters.
    /// </remarks>
    /// <param name="eop">The Earth orientation parameters: UT1 − UTC and the polar motion, read at the UTC of each epoch,
    /// such as <see cref="IersEarthOrientationParameters.Load"/> reads. <see cref="NullEop.Instance"/>, given explicitly, makes
    /// the frame TIRS turned by s' alone, up to 314 m from the ITRS (see <see cref="NullEop"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="eop"/> is null: unlike <see cref="TirsFrame"/>, which falls
    /// back to <see cref="NullEop"/>, the ITRS has no meaning without polar motion.</exception>
    public ItrsFrame(IEarthOrientationParameters eop) : base("ITRS")
    {
        ArgumentNullException.ThrowIfNull(eop);
        _eop = eop;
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

    /// <summary>The Earth orientation parameters of the frame, which give the pole; null for <see cref="NullEop"/>, which has none.</summary>
    internal IEarthOrientationParameters MeasuredParameters => IauChain.IsConventional(_eop) ? _eop : null;

    private StateOrientation ComputeOrientation(Time date)
    {
        // The parameters of the epoch, read once (#993); TIRS -> ICRF, UT1 from them, the IERS conventional rotation
        // (IAU 2006/2000A and dX, dY) for a provider other than NullEop, IAU 2006/2000B with UT1 = UTC and no pole for it
        var utc = date.ConvertTo(TimeScale.UTC);
        double xp, yp;
        Quaternion tirs;
        if (IauChain.IsConventional(_eop))
        {
            var values = EarthOrientationValues.Of(_eop, utc);
            tirs = TirsFrame.TirsToIcrf(date, values, _nodes);
            (xp, yp) = (values.Xp, values.Yp);
        }
        else
        {
            tirs = TirsFrame.TirsToIcrf(date, _eop);
            (xp, yp) = (_eop.GetXp(utc), _eop.GetYp(utc));
        }

        var tirsToIcrf = Matrix.FromQuaternion(tirs);

        // rpom, TIRS -> ITRS, at the TIO locator s' of TT centuries (from TDB, as the chain: 1e-12 rad of precession)
        double sp = Iau2006Model.TioLocator(date.ConvertTo(TimeScale.TDB).Centuries());
        var rpom = Iau2006Model.PolarMotionMatrix(xp, yp, sp);

        // ITRS -> ICRF = (TIRS -> ICRF) · rpomᵀ
        var rotation = tirsToIcrf.Multiply(rpom.Transpose()).ToQuaternion();

        // The angular velocity of ICRF relative to TIRS, (0, 0, -Ω) in TIRS axes, in ITRS axes
        var angularVelocity = rpom * new Vector3(0.0, 0.0, -TirsFrame.EarthRotationRate);

        return new StateOrientation(rotation, angularVelocity, date, this);
    }
}
