// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Maneuver;

/// <summary>
/// An attitude target that computes direction from the spacecraft's orbital state.
/// </summary>
public sealed class OrbitalDirectionTarget : IAttitudeTarget
{
    public static readonly OrbitalDirectionTarget Prograde = new(OrbitalDirection.Prograde);
    public static readonly OrbitalDirectionTarget Retrograde = new(OrbitalDirection.Retrograde);
    public static readonly OrbitalDirectionTarget Nadir = new(OrbitalDirection.Nadir);
    public static readonly OrbitalDirectionTarget Zenith = new(OrbitalDirection.Zenith);
    public static readonly OrbitalDirectionTarget Normal = new(OrbitalDirection.Normal);
    public static readonly OrbitalDirectionTarget AntiNormal = new(OrbitalDirection.AntiNormal);

    public OrbitalDirection OrbitalDirection { get; }

    public string Name => OrbitalDirection.ToString();

    /// <summary>
    /// The target of an orbital direction of the spacecraft's state.
    /// </summary>
    /// <param name="direction">The direction, a member of <see cref="IO.Astrodynamics.Maneuver.OrbitalDirection"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="direction"/> is not a member of
    /// <see cref="IO.Astrodynamics.Maneuver.OrbitalDirection"/> (#811, step 10 of #850; before, the target was built and threw at its
    /// first <see cref="GetDirection"/>, inside the propagation of its attitude).</exception>
    public OrbitalDirectionTarget(OrbitalDirection direction)
    {
        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown orbital direction.");
        }

        OrbitalDirection = direction;
    }

    public Vector3 GetDirection(StateVector observerState)
    {
        if (observerState == null) throw new ArgumentNullException(nameof(observerState));

        return OrbitalDirection switch
        {
            OrbitalDirection.Prograde => observerState.Velocity.NormalizeOrZero(),
            OrbitalDirection.Retrograde => observerState.Velocity.Inverse().NormalizeOrZero(),
            OrbitalDirection.Nadir => observerState.Position.Inverse().NormalizeOrZero(),
            OrbitalDirection.Zenith => observerState.Position.NormalizeOrZero(),
            OrbitalDirection.Normal => NormalDirection(observerState),
            OrbitalDirection.AntiNormal => NormalDirection(observerState).Inverse(),
            _ => throw new ArgumentOutOfRangeException(nameof(OrbitalDirection), OrbitalDirection, "Unknown orbital direction.")
        };
    }

    private static Vector3 NormalDirection(StateVector observerState)
    {
        var normal = observerState.Position.Cross(observerState.Velocity);
        if (normal.MagnitudeSquared() < double.Epsilon)
        {
            throw new InvalidOperationException(
                "Cannot compute orbital normal: position and velocity are collinear. " +
                "The orbit is degenerate (rectilinear trajectory).");
        }

        return normal.NormalizeOrZero();
    }
}
