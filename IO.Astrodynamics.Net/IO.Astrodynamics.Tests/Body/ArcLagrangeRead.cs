// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The read of the arcs the SPK of a spacecraft writes (<see cref="Spacecraft.PropagatedArcs"/>): the Lagrange interpolation
/// of the 8 states of the arc of an epoch nearest to it (the later arc at an impulse), the managed read of 11.x, which the
/// SPK interpolates with SPICE's windows. Since #955 the spacecraft reads its solution, exact; the tests that measure the
/// agreement of the SPK with an interpolation of its own nodes read them with this.
/// </summary>
internal static class ArcLagrangeRead
{
    /// <summary>The read at <paramref name="epoch"/> relative to <paramref name="center"/>, in ICRF.</summary>
    internal static StateVector At(IReadOnlyList<StateVector[]> arcs, in TimeSystem.Time epoch, CelestialItem center)
    {
        int k = 0;
        for (int j = 1; j < arcs.Count; j++)
        {
            if (arcs[j][0].Epoch <= epoch) k = j;
        }

        var state = Lagrange.InterpolateSorted(arcs[k], epoch, 8, PropagatedEphemeris.StencilSpacingFraction,
            PropagatedEphemeris.StencilLebesgueBound);
        var stored = (CelestialItem)arcs[0][0].Observer;
        if (stored.NaifId == center.NaifId) return state;
        var offset = stored.GetGeometricStateRelativeTo(epoch, center);
        return new StateVector(offset.Position + state.Position, offset.Velocity + state.Velocity, center, epoch,
            Frames.Frame.ICRF);
    }
}
