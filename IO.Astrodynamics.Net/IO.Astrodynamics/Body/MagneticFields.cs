// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The Earth's magnetic field at a spacecraft, a site or any <see cref="ILocalizable"/> (#1001): the field of a
/// <see cref="GeomagneticModel"/> at its geometric position relative to the Earth, in the Earth's body-fixed frame.
/// </summary>
/// <remarks>
/// Every member reads the Earth's field at the object's position relative to the Earth, whatever body the object belongs
/// to or orbits (a site of the Moon, a spacecraft propagated about the Sun): the IGRF represents the field of the Earth's
/// core only, so far from the Earth the external fields dominate the real field (<see cref="GeomagneticModel"/>).
/// </remarks>
public static class MagneticFields
{
    /// <summary>The field at the position of an object at an epoch.</summary>
    /// <param name="localizable">The object.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="model">The model, the release the user loaded (<see cref="GeomagneticModel.Load"/>).</param>
    /// <param name="datum">The datum of the north, east and down components; null: the model's
    /// <see cref="GeomagneticModel.Datum"/>, WGS84.</param>
    /// <returns>The field.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="localizable"/> or <paramref name="model"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The epoch is outside the model's coverage, the object is below
    /// <see cref="GeomagneticModel.MinimumRadius"/> from the centre of the Earth, or its state cannot be read at the epoch.</exception>
    public static MagneticField GetMagneticField(this ILocalizable localizable, in Time epoch, GeomagneticModel model,
        ReferenceEllipsoid datum = null)
    {
        ArgumentNullException.ThrowIfNull(localizable);
        ArgumentNullException.ThrowIfNull(model);
        return FieldAt(localizable, epoch, model, datum);
    }

    /// <summary>The field at the position of an object at <c>window.Sample(step, includeEnd: true)</c>, in the scale of the
    /// window's start.</summary>
    /// <param name="localizable">The object.</param>
    /// <param name="window">The window.</param>
    /// <param name="step">The step, above zero.</param>
    /// <param name="model">The model, the release the user loaded.</param>
    /// <param name="datum">The datum of the north, east and down components; null: the model's
    /// <see cref="GeomagneticModel.Datum"/>, WGS84.</param>
    /// <returns>The fields, in time order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="localizable"/> or <paramref name="model"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or less.</exception>
    /// <exception cref="InvalidOperationException">An epoch is outside the model's coverage, the object is below
    /// <see cref="GeomagneticModel.MinimumRadius"/> from the centre of the Earth, or its state cannot be read.</exception>
    public static IReadOnlyList<MagneticField> GetMagneticField(this ILocalizable localizable, in Window window, TimeSpan step,
        GeomagneticModel model, ReferenceEllipsoid datum = null)
    {
        ArgumentNullException.ThrowIfNull(localizable);
        ArgumentNullException.ThrowIfNull(model);
        var epochs = window.Sample(step, includeEnd: true);
        return epochs.Select(epoch => FieldAt(localizable, epoch, model, datum)).ToArray();
    }

    // The field at the geometric position of the object relative to the Earth, in the Earth's body-fixed frame
    internal static MagneticField FieldAt(ILocalizable localizable, Time epoch, GeomagneticModel model, ReferenceEllipsoid datum)
    {
        model.CheckCoverage(epoch);
        var earth = PlanetsAndMoons.EarthBody;
        var position = localizable.GetEphemeris(epoch, earth, earth.Frame, Aberration.None).Position;
        double radius = position.Magnitude();
        if (radius < GeomagneticModel.MinimumRadius)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"{localizable.Name} is {radius:R} m from the centre of the Earth at {epoch}, below the radius of its core, {GeomagneticModel.MinimumRadius} m, where {model.Name} does not represent the field."));
        }

        return model.GetField(position, epoch, datum);
    }
}
