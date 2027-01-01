using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The two-body trajectory of the <c>eclipse</c> (spec.md section 12.2), <c>ground_station</c> (14.1) and
/// <c>attitude</c> (14.3) categories: the Kepler motion of an initial state about a body with the case's GM
/// (<c>gm_km3_s2</c>), integrated by RK7(8) about the Earth over the TT seconds of the window (#501).
/// </summary>
internal static class TwoBodyTrajectory
{
    // m³ per km³
    private const double CubicMetresPerCubicKilometre = 1e9;

    /// <summary>
    /// The body about which the trajectory is integrated and its elements are taken: a point mass with the GM of the case,
    /// <paramref name="gmKm3S2"/>, or its kernel GM when the case gives none (<see cref="BodyResolver.KernelGm"/>).
    /// </summary>
    public static CelestialBody CentralBody(INaifObject body, double? gmKm3S2, Time epoch, Frame frame = null)
    {
        var gm = BodyResolver.KernelGm(body);
        return new CelestialBody(body.NaifId, frame ?? Frame.ICRF, epoch, gravitationalParameter: gmKm3S2.HasValue
            ? new GravitationalParameter(gmKm3S2.Value * CubicMetresPerCubicKilometre, gm.Scale)
            : gm);
    }

    /// <summary>
    /// The RK7(8) integrator of the trajectory: tolerances <paramref name="tolerance"/>, a first step of 60 s, steps from
    /// 1 ms to 300 s, the other settings those of <c>new RK78Integrator()</c>.
    /// </summary>
    public static RK78IntegratorOptions Integrator(double tolerance) => new()
    {
        AbsoluteTolerance = tolerance, RelativeTolerance = tolerance, InitialStep = TimeSpan.FromSeconds(60.0),
        MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
    };

    /// <summary>
    /// A spacecraft at <paramref name="initialState"/>, propagated over <paramref name="window"/> about the central
    /// body of the state alone, read from its solution (#955).
    /// </summary>
    /// <param name="spacecraft">The spacecraft, built at the initial state about the central body.</param>
    /// <param name="window">The window, from the epoch of the state.</param>
    /// <param name="tolerance">The tolerance of RK7(8).</param>
    public static void Propagate(Spacecraft spacecraft, Window window, double tolerance)
    {
        var central = (CelestialBody)spacecraft.InitialOrbitalParameters.Observer;
        spacecraft.Propagate(window, new PropagationOptions
        {
            Integrator = Integrator(tolerance), ThirdBodies = [central],
            CovariancePropagation = CovariancePropagationOptions.None
        });
    }

    /// <summary>The state of Keplerian elements about <paramref name="centralBody"/>, with its GM.</summary>
    public static StateVector KeplerianState(KeplerianOrbit kep, CelestialBody centralBody, Time epoch) =>
        new KeplerianElements(UnitConversion.KmToM(kep.AKm), kep.E, UnitConversion.DegToRad(kep.IDeg),
            UnitConversion.DegToRad(kep.RaanDeg), UnitConversion.DegToRad(kep.ArgpDeg), UnitConversion.DegToRad(kep.MaDeg),
            centralBody, epoch, Frame.ICRF).ToStateVector();
}
