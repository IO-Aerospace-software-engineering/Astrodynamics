// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.DataProvider;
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
    public string InertialFrameName => InertialFrameNameOf(Center);

    /// <summary>The scale of the seconds of the motion: TT about the Earth, TDB about any other body.</summary>
    public TimeScale TimeScale => TimeArgument.Scale;

    /// <summary>
    /// The gravitational parameter of <see cref="Center"/>, the value of <see cref="CelestialItem.GM"/> with the scale of its
    /// seconds.
    /// </summary>
    /// <exception cref="InvalidOperationException">The body has none finite and above 0: a body of the kernels without
    /// <c>BODYnnn_GM</c>.</exception>
    public GravitationalParameter GravitationalParameter => new(
        OrbitalParameters.OrbitalParameters.ObserverGravitationalParameter(Center, "the reference system", "its gravitational parameter"),
        TimeScale);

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
    /// The name of <paramref name="frame"/> for positions from <paramref name="center"/>: GCRF about the Earth and ICRF about
    /// anything else for the axes of the ICRF, the frame's own name otherwise.
    /// </summary>
    internal static string FrameNameOf(ILocalizable center, Frame frame) =>
        frame == Frame.ICRF ? InertialFrameNameOf(center) : frame.Name;

    // The one place that chooses the name of the axes by the centre
    private static string InertialFrameNameOf(ILocalizable center) => IsGeocentric(center) ? "GCRF" : "ICRF";

    /// <summary>
    /// The time argument of the motion about <paramref name="center"/>, without building its system: TT about the Earth, TDB
    /// about anything else, a site or a barycentre included.
    /// </summary>
    internal static PropagationTimeArgument TimeArgumentOf(ILocalizable center) =>
        IsGeocentric(center) ? PropagationTimeArgument.Tt : PropagationTimeArgument.Tdb;

    /// <summary>
    /// The GM of a body from the record of its data provider: where the body is the centre, in the scale of its system, and
    /// where it is not, in TDB, the scale of the planetary ephemerides.
    /// </summary>
    /// <remarks>
    /// The kernels hold the GM of the ephemerides, in TDB. About the Earth, whose system counts TT seconds, the centre takes the
    /// conventional value of that system instead (<see cref="GeocentricSystem.ConventionalGravitationalParameter"/>), and the
    /// Earth as a third body keeps that of the kernels. A GM the record was given (a <see cref="DataProvider.MemoryDataProvider"/>, a custom
    /// provider) is kept, in the scale of the system of the body.
    /// </remarks>
    internal static (double GM, double EphemerisGM) ResolveGravitationalParameter(CelestialItem item, CelestialBodyInfo information) =>
        IsGeocentric(item) && information.HasKernelGM
            ? (GeocentricSystem.ConventionalGravitationalParameter, information.GM)
            : (information.GM, ToEphemeris(item, information.GM));

    /// <summary>The GM given to a body, in the scale of its system and in TDB.</summary>
    internal static (double GM, double EphemerisGM) ResolveGravitationalParameter(CelestialItem item, GravitationalParameter given) =>
        (given.In(TimeArgumentOf(item).Scale).Value, given.In(TimeScale.TDB).Value);

    /// <summary>
    /// <paramref name="gm"/>, in the scale of the system of a body, in TDB: itself but for the Earth, and for a number that is
    /// no gravitational parameter (0 for a body without one), which the users of a GM refuse.
    /// </summary>
    internal static double ToEphemeris(CelestialItem item, double gm) =>
        IsGeocentric(item) && OrbitalParameters.OrbitalParameters.IsGravitationalParameter(gm)
            ? new GravitationalParameter(gm, TimeScale.TT).In(TimeScale.TDB).Value
            : gm;

    // About the Earth: GCRF and TT
    private sealed class GeocentricSystem(CelestialItem center) : ReferenceSystem(center)
    {
        /// <summary>
        /// The gravitational parameter of the Earth, its atmosphere included, in TT: 3.986004415e14 m³/s², the TT-compatible value
        /// of the IERS Conventions (2010), IERS Technical Note 36, table 1.1 and its notes (3.986004418e14 in TCG), that of EGM2008 and the
        /// one GMAT gives an orbit about the Earth.
        /// </summary>
        internal const double ConventionalGravitationalParameter = GeopotentialModelParameters.Egm2008GravitationalParameter;

        internal override PropagationTimeArgument TimeArgument => PropagationTimeArgument.Tt;
    }

    // About any other body: ICRF and TDB, the system of the planetary ephemerides
    private sealed class EphemerisSystem(CelestialItem center) : ReferenceSystem(center)
    {
        internal override PropagationTimeArgument TimeArgument => PropagationTimeArgument.Tdb;
    }
}
