// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
namespace IO.Astrodynamics.Frames;

/// <summary>
/// Celestial Intermediate Reference System (CIRS).
/// Uses IAU 2006 precession with IAU 2000B nutation, or, built with Earth orientation parameters, the IERS conventional
/// IAU 2006/2000A with their celestial pole offsets (#993).
/// The CIO-based Q(t) matrix produced by the model is <c>ICRF → CIRS</c>, so
/// <see cref="GetStateOrientationToIcrf(Time)"/> returns its transpose, <c>CIRS → ICRF</c>.
/// </summary>
/// <remarks>
/// <para>
/// CIRS depends on precession-nutation only: UT1-UTC enters at <see cref="TirsFrame"/>, polar motion at
/// <see cref="ItrsFrame"/> (#340). Of the Earth orientation parameters it reads the celestial pole offsets dX, dY alone,
/// which <see cref="CirsFrame(IEarthOrientationParameters)"/> adds to the CIP of IAU 2006/2000A, so that CIRS, TIRS and the
/// ITRS of one provider form one chain (#993).
/// </para>
/// <para>
/// Two instances are equal by their name (#562), whatever their models: <see cref="Frame.CIRS"/> (IAU 2006/2000B) and a
/// frame built with Earth orientation parameters (IAU 2006/2000A and the offsets), up to 3 to 4 cm apart on the ground,
/// are equal, and <see cref="Frame.ToFrame(Frame, Time)"/> between them is the identity; a frame named CIRS is routed to
/// <see cref="Frame.CIRS"/>. Keep one instance per provider.
/// </para>
/// </remarks>
public sealed class CirsFrame : Frame
{
    private readonly IEarthOrientationParameters _eop;
    private readonly CipNodes _nodes = new();

    /// <summary>
    /// Builds the CIRS of IAU 2006/2000B, without Earth orientation parameters, as <see cref="Frame.CIRS"/>.
    /// </summary>
    public CirsFrame() : this(NullEop.Instance)
    {
    }

    /// <summary>
    /// Builds the CIRS of the given Earth orientation parameters (#993): the IERS conventional IAU 2006/2000A
    /// precession-nutation with the celestial pole offsets dX, dY of the provider, read at the UTC of each epoch.
    /// </summary>
    /// <remarks>
    /// An epoch outside the parameters throws, as the provider does (<see cref="InvalidOperationException"/> for
    /// <see cref="IersEarthOrientationParameters"/>). The angular velocity is that of the model, the offsets, which move at
    /// about 1e-14 rad/s, left out. Three IAU 2006/2000A evaluations an epoch (the rotation, which gives the model at the
    /// epoch too, and the two ends of the central difference of the rate), about three times the cost of an IAU 2006/2000B
    /// one each.
    /// </remarks>
    /// <param name="eop">The Earth orientation parameters; <c>null</c> or <see cref="NullEop"/> gives IAU 2006/2000B, as
    /// <see cref="CirsFrame()"/>.</param>
    public CirsFrame(IEarthOrientationParameters eop) : base("CIRS")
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
        // Compute the standard CIO-based matrix Q(t), which maps ICRF -> CIRS.
        var tdb = date.ConvertTo(TimeScale.TDB);
        double t = tdb.Centuries();
        bool conventional = IauChain.IsConventional(_eop);
        Rotation3 qt, model;
        if (conventional)
        {
            var (dx, dy) = EarthOrientationValues.OffsetsOf(_eop, date.ConvertTo(TimeScale.UTC));
            qt = IauChain.Conventional(_nodes, t, dx, dy, out model);
        }
        else
        {
            qt = IauChain.Iau2000B(t);
            model = qt;
        }

        // This API returns source -> ICRF, so transpose Q(t) to obtain CIRS -> ICRF.
        var rotation = qt.Transpose().ToQuaternion();

        // Angular velocity of ICRF relative to CIRS, in CIRS axes (convention of the SPICE frames, see
        // GetStateOrientationToIcrf), derived numerically from the CIRS -> ICRF rotation of the model, the offsets left out.
        var angularVelocity = ComputeAngularVelocity(t, conventional ? _nodes : null, model.Transpose().ToQuaternion().NormalizeOrZero());

        return new StateOrientation(rotation, angularVelocity, date, this);
    }

    // nodes: the CIP nodes of a conventional frame, null for IAU 2006/2000B
    private static Quaternion ComputeOrientationQuaternion(double t, CipNodes nodes)
    {
        var qt = nodes != null ? IauChain.Model(nodes, t) : IauChain.Iau2000B(t);
        return qt.Transpose().ToQuaternion().NormalizeOrZero();
    }

    // qCenter: the quaternion of the model at t, which the rotation's evaluation gives
    private static Vector3 ComputeAngularVelocity(double t, CipNodes nodes, Quaternion qCenter)
    {
        // Central difference over +/- 100 s. The rate is only 2e-12 to 8e-12 rad/s, so the step is set by the rounding
        // of the quaternion components (about 1e-16 / 2 dt, near 1e-7 of the rate here, 1e-3 over +/- 0.01 s), while
        // the truncation error, driven by nutation periods of days, stays below 1e-7.
        double dt = 100.0; // seconds
        double dtCenturies = dt / (36525.0 * 86400.0);

        double tMinus = t - dtCenturies;
        double tPlus = t + dtCenturies;

        var qm = ComputeOrientationQuaternion(tMinus, nodes);
        var qp = ComputeOrientationQuaternion(tPlus, nodes);

        // Central difference on the returned orientation quaternion q(t), where q maps CIRS -> ICRF.
        var dq = new Quaternion(
            (qp.W - qm.W) / (2.0 * dt),
            new Vector3(
                (qp.VectorPart.X - qm.VectorPart.X) / (2.0 * dt),
                (qp.VectorPart.Y - qm.VectorPart.Y) / (2.0 * dt),
                (qp.VectorPart.Z - qm.VectorPart.Z) / (2.0 * dt)));

        // q maps CIRS to ICRF, so 2 q^-1 dq/dt is the angular velocity of CIRS relative to ICRF, in CIRS axes.
        // The frames return the opposite, the angular velocity of ICRF relative to CIRS.
        var qInverse = qCenter.Conjugate() / (qCenter.Magnitude() * qCenter.Magnitude());
        var omegaQ = qInverse * dq;
        return new Vector3(-2.0 * omegaQ.VectorPart.X, -2.0 * omegaQ.VectorPart.Y, -2.0 * omegaQ.VectorPart.Z);
    }
}
