using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// An integrator implemented outside the library (an <see cref="IIntegrator"/>, not an <see cref="Integrator"/>), over one of
/// the library: the contracts the propagation keeps for it, its cubic Hermite reads, no dynamics, no variational equations.
/// </summary>
internal sealed class OutsideIntegrator(IIntegrator inner) : IIntegrator
{
    /// <summary>Over a fixed-step RK7(8) of the central gravity of <paramref name="body"/>.</summary>
    public static OutsideIntegrator PointMass(CelestialBody body, double stepSeconds)
    {
        var integrator = new RK78Integrator(stepSeconds);
        integrator.AddForce(new GravitationalAcceleration(body));
        return new OutsideIntegrator(integrator);
    }

    public void Initialize(StateVector initialState) => inner.Initialize(initialState);

    public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch, double durationSeconds,
        IReadOnlyList<IEventDetector> eventDetectors = null) =>
        inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds, eventDetectors);
}
