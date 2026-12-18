// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Surface;

/// <summary>
/// The footprint of an instrument on a body at an epoch (<see cref="Instrument.GetFootprint"/>, #999): the intercept of
/// its boresight and the intercepts of directions on the boundary of its field of view, each as
/// <see cref="CelestialBody.Intercept"/> gives it.
/// </summary>
/// <remarks>
/// The boundary is sampled: the field of a circle or an ellipse at equal steps of the parameter of its cone, from the end
/// of its reference semi-axis; a rectangle at its four corners and at equal steps of each side. Between two samples the
/// polygon lies inside the field by 1 − cos(π/N) of its half-width for N samples of a circle (0.48 % at N = 32). The
/// directions that miss the body (the limb in the field) are left out of <see cref="Boundary"/>, and
/// <see cref="IsComplete"/> is false; the limb points are not computed. A result of the library, built by it only.
/// </remarks>
public sealed record Footprint
{
    internal Footprint(Instrument instrument, CelestialBody body, in Time epoch, SurfacePoint boresight, IReadOnlyList<SurfacePoint> boundary,
        bool isComplete)
    {
        Instrument = instrument ?? throw new ArgumentNullException(nameof(instrument));
        Body = body ?? throw new ArgumentNullException(nameof(body));
        Epoch = epoch;
        Boresight = boresight;
        Boundary = boundary ?? throw new ArgumentNullException(nameof(boundary));
        IsComplete = isComplete;
    }

    /// <summary>The instrument.</summary>
    public Instrument Instrument { get; }

    /// <summary>The body.</summary>
    public CelestialBody Body { get; }

    /// <summary>The epoch of the instrument.</summary>
    public Time Epoch { get; }

    /// <summary>The intercept of the boresight, or null when it misses the body.</summary>
    public SurfacePoint Boresight { get; }

    /// <summary>The intercepts of the boundary directions that meet the body, in their order around the field.</summary>
    public IReadOnlyList<SurfacePoint> Boundary { get; }

    /// <summary>Whether every boundary direction meets the body.</summary>
    public bool IsComplete { get; }
}
