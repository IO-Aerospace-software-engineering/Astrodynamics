// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// An impulse of a propagation: its epoch, the state of the integrator at the event before the maneuver executes and the
/// state the maneuver gives, relative to the central body, in the frame of the propagation (#540), without a covariance
/// (read from the solution, #955). The SPK of the spacecraft is split into arcs at each impulse
/// (<c>Body.Spacecraft.SpkArcs</c>), so that no segment interpolates across the jump of the velocity. An impulse at
/// the end of the propagation is carried by the last segment of the solution, of zero length, which holds the state after
/// it (#575). <see cref="After"/> is null only when no segment of the solution carries the impulse: the arcs then end with
/// the state before it, as the solution does.
/// </summary>
internal readonly record struct ImpulseBoundary(Time Epoch, StateVector Before, StateVector After);
