// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Forces;

/// <summary>
/// The relativistic correction to the acceleration of a spacecraft by its central body: the Schwarzschild term of the
/// post-Newtonian equations of motion (IERS Conventions 2010, IERS Technical Note 36, equation 10.12 with β = γ = 1; to be
/// verified by S. Guillet).
/// </summary>
/// <remarks>
/// <para>
/// a = GM / (c² r³) · { [4 GM/r − v²] r + 4 (r · v) v }, r and v the position and the velocity of the spacecraft from the
/// central body, in the inertial frame of the propagation. About the Earth it moves a spacecraft along its orbit by 2 to 3 m
/// after a day and 15 to 18 m after seven in low orbit, 1.2 m after seven days on a geostationary one. The terms of the rotation
/// of the central body (Lense-Thirring) and of its motion around the Sun (de Sitter) are not computed: 0.3 m at most after seven
/// days on the same orbits.
/// </para>
/// <para>
/// Asked with <see cref="PropagationOptions.RelativisticCorrection"/>. The force reads no datum but the gravitational parameter of
/// its body.
/// </para>
/// </remarks>
public class RelativisticCorrection : ForceBase
{
    /// <summary>Gets the central body.</summary>
    public CelestialItem CentralBody { get; }

    private const double InverseSpeedOfLightSquared = 1.0 / (Constants.SpeedOfLight * Constants.SpeedOfLight);

    // The points of the body in the ephemeris cache, resolved once per cache
    private PropagationEphemerisCache.BodyPoints _bodyPoints;

    /// <summary>
    /// Builds the correction of a central body.
    /// </summary>
    /// <param name="centralBody">The central body.</param>
    /// <exception cref="ArgumentNullException"><paramref name="centralBody"/> is null.</exception>
    public RelativisticCorrection(CelestialItem centralBody)
    {
        CentralBody = centralBody ?? throw new ArgumentNullException(nameof(centralBody));
    }

    /// <summary>
    /// The relativistic acceleration of a state.
    /// </summary>
    /// <param name="stateVector">The state, in an inertial frame.</param>
    /// <returns>The acceleration, in m/s², in the frame of the state.</returns>
    public override Vector3 Apply(StateVector stateVector)
    {
        var (r, v) = RelativeToBody(stateVector);
        double distance = r.Magnitude();
        double gm = CentralBody.GM;
        double scale = gm * InverseSpeedOfLightSquared / (distance * distance * distance);
        return (r * (4.0 * gm / distance - v.Dot(v)) + v * (4.0 * r.Dot(v))) * scale;
    }

    private protected override void AccumulateStatePartialsCore(StateVector stateVector, in ForceEvaluationContext context,
        Span<double> dadr, Span<double> dadv)
    {
        var (position, velocity) = RelativeToBody(stateVector);
        double distance = position.Magnitude();
        double gm = CentralBody.GM;
        double inverse2 = 1.0 / (distance * distance);
        double scale = gm * InverseSpeedOfLightSquared * inverse2 / distance;
        double radial = 4.0 * gm / distance - velocity.Dot(velocity);
        double along = 4.0 * position.Dot(velocity);
        var bracket = position * radial + velocity * along;

        Span<double> r = [position.X, position.Y, position.Z];
        Span<double> v = [velocity.X, velocity.Y, velocity.Z];
        Span<double> b = [bracket.X, bracket.Y, bracket.Z];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                dadr[3 * i + j] += scale * (-4.0 * gm * inverse2 / distance * r[i] * r[j] + 4.0 * v[i] * v[j] - 3.0 * inverse2 * b[i] * r[j]);
                dadv[3 * i + j] += scale * (4.0 * v[i] * r[j] - 2.0 * r[i] * v[j]);
            }

            dadr[4 * i] += scale * radial;
            dadv[4 * i] += scale * along;
        }
    }

    // The position and the velocity from the body, where the propagation is about another origin (the Sun, for an orbit
    // about the barycentre of the solar system)
    private (Vector3 Position, Vector3 Velocity) RelativeToBody(StateVector stateVector)
    {
        if (stateVector.Observer as CelestialItem == CentralBody)
        {
            return (stateVector.Position, stateVector.Velocity);
        }

        if (CachedPoints(CentralBody, ref _bodyPoints) is { } cached)
        {
            var (position, velocity) = cached.GetState(stateVector.Epoch);
            return (stateVector.Position - position, stateVector.Velocity - velocity);
        }

        var state = stateVector.RelativeTo(CentralBody, Aberration.None).ToStateVector();
        return (state.Position, state.Velocity);
    }
}
