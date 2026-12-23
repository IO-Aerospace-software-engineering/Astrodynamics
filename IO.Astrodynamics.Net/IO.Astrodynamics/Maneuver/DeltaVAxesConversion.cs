// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Maneuver;

/// <summary>
/// The one conversion of a delta-V given on <see cref="DeltaVAxes"/>, shared by <see cref="Ccsds.OpmManeuver.DeltaVIn"/>
/// and <see cref="DeltaVManeuver"/>.
/// </summary>
internal static class DeltaVAxesConversion
{
    /// <summary>
    /// A delta-V on the axes of the frame of <paramref name="state"/>, at its epoch.
    /// </summary>
    /// <param name="axes">The axes of <paramref name="deltaV"/>, other than <see cref="DeltaVAxes.Other"/>.</param>
    /// <param name="deltaV">The components on <paramref name="axes"/>.</param>
    /// <param name="state">The state at the burn, about the centre of its orbit: the local axes are those of its inertial
    /// position and velocity, whatever its frame.</param>
    /// <returns>The components on the axes of the frame of <paramref name="state"/>.</returns>
    /// <exception cref="InvalidOperationException">The axes are local and the state, rectilinear or not finite, defines
    /// none; or the data do not give the orientation of the frame of the state at its epoch.</exception>
    internal static Vector3 ToFrameOf(this DeltaVAxes axes, in Vector3 deltaV, StateVector state)
    {
        if (axes == DeltaVAxes.Icrf)
        {
            return Turn(deltaV, Frame.ICRF, state);
        }

        var inertial = state.OnInertialAxes();
        var rotation = axes switch
        {
            DeltaVAxes.Rtn => inertial.CreateRtnRotation(),
            DeltaVAxes.Tnw => inertial.CreateTnwRotation(),
            _ => throw new ArgumentOutOfRangeException(nameof(axes), axes, "The library does not turn these axes.")
        };
        return Turn(rotation.Transpose() * deltaV, inertial.Frame, state);
    }

    // A difference of velocities at one instant turns as a vector: the rotation alone, without the rate of the frame
    private static Vector3 Turn(in Vector3 vector, Frame from, StateVector state) =>
        from == state.Frame ? vector : vector.Rotate(from.ToFrame(state.Frame, state.Epoch).Rotation);
}
