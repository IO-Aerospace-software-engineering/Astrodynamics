// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The system in which the motion about a body is described: its centre, its inertial axes, its time scale and its
/// gravitational parameter, which go together. Each <see cref="CelestialBody"/> has its own
/// (<see cref="CelestialBody.ReferenceSystem"/>); it is never built nor chosen by the caller, so that no orbit mixes the
/// scale of one system with the gravitational parameter of another.
/// </summary>
/// <remarks>
/// <para>
/// About the Earth, the geocentric system: the axes of the ICRF from the centre of the Earth, named <c>GCRF</c>, and TT.
/// About any other body, the system of the planetary ephemerides: the same axes, named <c>ICRF</c>, and TDB (IERS Conventions
/// (2010), IERS Technical Note 36, chapter 10).
/// </para>
/// <para>
/// The frame attached to the body, which turns with it, is another thing: <see cref="CelestialBody.Frame"/>.
/// </para>
/// </remarks>
public abstract class ReferenceSystem
{
    private protected ReferenceSystem(CelestialItem center)
    {
        Center = center;
    }

    /// <summary>The body at the origin.</summary>
    public CelestialItem Center { get; }

    /// <summary>
    /// The inertial axes: those of the ICRF, whatever the centre; <see cref="InertialFrameName"/> is their name about this one.
    /// </summary>
    public Frame InertialFrame => Frame.ICRF;

    /// <summary>The name of the inertial axes about this centre: <c>GCRF</c> about the Earth, <c>ICRF</c> about any other body.</summary>
    public abstract string InertialFrameName { get; }

    /// <summary>The scale of the seconds of the motion: TT about the Earth, TDB about any other body.</summary>
    public TimeScale TimeScale => TimeArgument.Scale;

    /// <summary>
    /// The gravitational parameter of <see cref="Center"/>, the value of <see cref="CelestialItem.GM"/> with the scale of its
    /// seconds.
    /// </summary>
    /// <exception cref="InvalidOperationException">The body has none finite and above 0: a body of the kernels without
    /// <c>BODYnnn_GM</c>.</exception>
    public GravitationalParameter GravitationalParameter => Center.GivenGravitationalParameter ??
        new GravitationalParameter(
            OrbitalParameters.OrbitalParameters.ObserverGravitationalParameter(Center, "the reference system", "its gravitational parameter"),
            TimeScale.TDB);

    /// <summary>The time argument of a propagation in this system.</summary>
    internal abstract PropagationTimeArgument TimeArgument { get; }

    /// <summary>The centre, the name of the axes, the time scale and the gravitational parameter, on one line.</summary>
    public override string ToString() => $"{Center.Name}, {InertialFrameName}, {TimeScale}, GM {GravitationalParameter}";

    /// <summary>The system of the motion about <paramref name="center"/>.</summary>
    internal static ReferenceSystem Of(CelestialItem center) =>
        IsGeocentric(center) ? new GeocentricSystem(center) : new EphemerisSystem(center);

    /// <summary>
    /// Whether the motion about <paramref name="center"/> is in the geocentric system: the one test of the library that
    /// chooses a time scale, a gravitational parameter or a name of axes by the centre.
    /// </summary>
    internal static bool IsGeocentric(ILocalizable center) => center is CelestialItem { NaifId: 399 };

    /// <summary>
    /// The time argument of the motion about <paramref name="center"/>, without building its system: TT about the Earth, TDB
    /// about anything else, a site or a barycentre included.
    /// </summary>
    internal static PropagationTimeArgument TimeArgumentOf(ILocalizable center) =>
        IsGeocentric(center) ? PropagationTimeArgument.Tt : PropagationTimeArgument.Tdb;

    // About the Earth: GCRF and TT
    private sealed class GeocentricSystem(CelestialItem center) : ReferenceSystem(center)
    {
        public override string InertialFrameName => "GCRF";

        internal override PropagationTimeArgument TimeArgument => PropagationTimeArgument.Tt;
    }

    // About any other body: ICRF and TDB, the system of the planetary ephemerides
    private sealed class EphemerisSystem(CelestialItem center) : ReferenceSystem(center)
    {
        public override string InertialFrameName => "ICRF";

        internal override PropagationTimeArgument TimeArgument => PropagationTimeArgument.Tdb;
    }
}
