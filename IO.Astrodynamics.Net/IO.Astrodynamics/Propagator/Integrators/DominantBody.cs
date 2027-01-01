// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Integrators;

/// <summary>
/// The body whose point-mass attraction dominates a state of a propagation, for the error norm of the state in RK7(8)
/// (#904): the central body, or the third body whose GM/ρ² exceeds the central body's GM/r² and every other third
/// body's, read from the ephemeris cache the propagator gives the third-body forces.
/// </summary>
/// <remarks>
/// <para>
/// Where a third body dominates (SSB mode about a planet, a lunar orbit propagated about the Earth), the coordinates of
/// the state are far from that body, so their rounding (an ulp of 3.05e-5 m at 1 AU) reaches the error estimate of a
/// component through the body's gravity gradient. A component that sits near zero, measured against the absolute
/// tolerance alone by the per-component norm, then holds the step at a floor whatever its size. The integrator measures
/// the error of such a state by the magnitudes of its position and velocity relative to the dominant body instead.
/// Where the central body dominates, the state is its own and the per-component norm stays, bit for bit.
/// </para>
/// <para>
/// Built from the forces of a propagation: the <see cref="ThirdBodyPerturbation"/> forces whose ephemeris cache holds
/// their body. A force list without one (no third body, or an integrator the caller filled, whose forces have no cache)
/// has no dominant body to find, and the per-component norm stays. Not thread-safe, as the integrator.
/// </para>
/// </remarks>
internal sealed class DominantBody
{
    private readonly ThirdBodyPerturbation[] _bodies;
    private readonly double _centralGm;

    private DominantBody(ThirdBodyPerturbation[] bodies, double centralGm)
    {
        _bodies = bodies;
        _centralGm = centralGm;
    }

    /// <summary>
    /// The dominant body of <paramref name="forces"/>: null when none of them is a third-body force whose ephemeris cache
    /// holds its body.
    /// </summary>
    internal static DominantBody FromForces(IReadOnlyList<ForceBase> forces)
    {
        List<ThirdBodyPerturbation> bodies = null;
        double centralGm = 0.0;
        for (int i = 0; i < forces.Count; i++)
        {
            if (forces[i] is ThirdBodyPerturbation { EphemerisCache: { } cache } third &&
                cache.Contains(third.PerturbingBody.NaifId, Aberration.None))
            {
                bodies ??= new List<ThirdBodyPerturbation>();
                bodies.Add(third);
                centralGm = third.CentralBody.GM;
            }
        }

        return bodies == null ? null : new DominantBody(bodies.ToArray(), centralGm);
    }

    /// <summary>
    /// The index of the third body that dominates <paramref name="position"/> (relative to the central body) at
    /// <paramref name="epoch"/>, the largest point-mass acceleration GM/ρ² above the central body's GM/r²; -1 when the
    /// central body dominates.
    /// </summary>
    internal int Find(in Vector3 position, in Time epoch)
    {
        double best = _centralGm / position.Dot(position);
        int index = -1;
        for (int j = 0; j < _bodies.Length; j++)
        {
            var third = _bodies[j];
            var rho = position - third.EphemerisCache.GetPosition(third.PerturbingBody.NaifId, Aberration.None, epoch);
            double acceleration = third.PerturbingBody.EphemerisGM / rho.Dot(rho);
            if (acceleration > best)
            {
                best = acceleration;
                index = j;
            }
        }

        return index;
    }

    /// <summary>The position and velocity of the third body <paramref name="index"/> relative to the central body, in
    /// the frame of the propagation, at <paramref name="epoch"/>.</summary>
    internal (Vector3 Position, Vector3 Velocity) StateOf(int index, in Time epoch)
    {
        var third = _bodies[index];
        return third.EphemerisCache.GetState(third.PerturbingBody.NaifId, Aberration.None, epoch);
    }
}
