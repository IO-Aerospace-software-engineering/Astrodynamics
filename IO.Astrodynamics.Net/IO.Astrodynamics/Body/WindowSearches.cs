// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The window searches of an observer: the windows where a target, seen from the observer, satisfies a constraint of
/// distance, of coordinate or of occultation (R15 of #668, lot L6, choice 1, decided by S. Guillet, 2026-11-19). The
/// receiver is the observer; the settings are one options record per kind.
/// </summary>
/// <remarks>
/// <para>
/// <b>Paths.</b> CSPICE searches (<c>gfdist_c</c>, <c>gfposc_c</c>, <c>gfoclt_c</c>) when the observer and the target are
/// from the kernels and one of them is a spacecraft (a <see cref="CelestialItem"/> target), or when the observer is a
/// spacecraft from the kernels and the target a site from the kernels; a coordinate search in a frame only the library
/// holds (TEME, CIRS, TIRS, a site or spacecraft frame the kernels do not define) and an occultation of a front body
/// not from the kernels are the library's. Every other search is the library's (<see cref="GeometryFinder"/>, the
/// managed occultation search): a site observer, a propagated spacecraft, two natural bodies, any other
/// <see cref="ILocalizable"/>. A search equals the former search of the target with the observer as argument (removed in
/// 11.0.0, §7 of the re-baseline), bit for bit, but for the occultation of a site observer, which CSPICE ran and the
/// library runs (choice 4).
/// </para>
/// <para>
/// <b>Settings.</b> The step is required (<see cref="ArgumentException"/> naming it), but for an occultation where the
/// search infers it; a null aberration is <see cref="Aberration.None"/>; a convergence tolerance applies to the library's
/// search and throws on CSPICE's, whose tolerance is 1 µs; an <see cref="WindowSearchOptions.AdjustValue"/> applies to an
/// absolute extreme and throws with another relation and on <c>gfdist_c</c>, which takes none.
/// </para>
/// <para>
/// <b>Labels.</b> The windows are labelled in the scale of the search window's start: an end at a bound of the search
/// window is that bound, every other end the same instant in that scale (the former CSPICE and occultation searches
/// labelled TDB), but an end inside a UTC leap second, which no UTC label holds, keeps its TDB label. On a UTC or TT
/// window, <see cref="Window.Length"/> then counts TT seconds (#508).
/// </para>
/// </remarks>
public static class WindowSearches
{
    /// <summary>
    /// The windows where the distance of <paramref name="target"/> from the observer satisfies the relation.
    /// </summary>
    /// <param name="observer">The observer.</param>
    /// <param name="window">The search window.</param>
    /// <param name="target">The target.</param>
    /// <param name="relationalOperator">The relation.</param>
    /// <param name="value">The distance, m; ignored by the extremes.</param>
    /// <param name="options">The step (required), the aberration, the convergence tolerance and the adjustment value.</param>
    /// <returns>The windows, in time order, labelled in the scale of the search window's start.</returns>
    /// <exception cref="ArgumentNullException">The observer or the target is null.</exception>
    /// <exception cref="ArgumentException">The step is not given, an adjustment value is given with a relation other than an
    /// absolute extreme or on CSPICE's <c>gfdist_c</c>, or a convergence tolerance on CSPICE's search (<c>options</c>).</exception>
    /// <exception cref="InvalidOperationException">On the path of CSPICE, SPICE cannot run the search, with its message; on
    /// the library's, a state cannot be read.</exception>
    public static IReadOnlyList<Window> FindDistanceWindows(this ILocalizable observer, in Window window, ILocalizable target,
        RelationalOperator relationalOperator, double value, WindowSearchOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(target);
        options ??= WindowSearchOptions.Default;
        WindowSearchSettings.RejectDatum(options, "the distance search");
        WindowSearchSettings.CheckAdjustValue(options, relationalOperator);
        var step = WindowSearchSettings.RequireStep(options.Step, nameof(WindowSearchOptions));
        var aberration = options.Aberration ?? Aberration.None;
        if (SearchesOnSpice(observer, target))
        {
            WindowSearchSettings.RejectToleranceOnCspice(options.ConvergenceTolerance, nameof(WindowSearchOptions), "gfdist_c");
            if (options.AdjustValue.HasValue)
            {
                throw new ArgumentException(
                    "WindowSearchOptions.AdjustValue cannot apply: CSPICE's gfdist_c runs this search, and the library gives it no adjustment value. Leave it null.",
                    nameof(options));
            }

            // SpiceApi takes metres: the native layer converts them to km for gfdist_c (#466)
            return WindowSearchSettings.InScaleOf(
                SpiceApi.Instance.FindWindowsOnDistanceConstraint(window, observer.NaifId, target.NaifId, relationalOperator, value, aberration, step), window);
        }

        return GeometryFinder.Find(window, date => target.GetEphemeris(date, observer, Frame.ICRF, aberration).Position.Magnitude(), relationalOperator,
            value, options.AdjustValue ?? 0.0, step, GeometryFinder.ToleranceOf(options.ConvergenceTolerance));
    }

    /// <summary>
    /// The windows where a coordinate of <paramref name="target"/> seen from the observer in <paramref name="frame"/>
    /// satisfies the relation (the rules of <see cref="GeometryFinder"/> on the library's path, <c>gfposc_c</c>'s on
    /// CSPICE's).
    /// </summary>
    /// <param name="observer">The observer.</param>
    /// <param name="window">The search window.</param>
    /// <param name="target">The target.</param>
    /// <param name="frame">The frame of the coordinates.</param>
    /// <param name="coordinateSystem">The coordinate system.</param>
    /// <param name="coordinate">The coordinate.</param>
    /// <param name="relationalOperator">The relation.</param>
    /// <param name="value">The value, m or rad; ignored by the extremes.</param>
    /// <param name="options">The step (required), the aberration, the convergence tolerance and the adjustment value.</param>
    /// <returns>The windows, in time order, labelled in the scale of the search window's start.</returns>
    /// <exception cref="ArgumentNullException">The observer or the target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">With a comparison operator, <paramref name="value"/> is an angle outside
    /// its range, or NaN (R11 of #668): a right ascension or a planetographic longitude outside [0, 2π], a geodetic
    /// longitude outside [−π, π], a declination or a latitude outside [−π/2, π/2], in radians.</exception>
    /// <exception cref="ArgumentException">The step is not given, an adjustment value is given with a relation other than an
    /// absolute extreme, or a convergence tolerance on CSPICE's search (<c>options</c>); SPICE does not know the frame
    /// (<c>frame</c>).</exception>
    /// <exception cref="InvalidOperationException">On the path of CSPICE, SPICE cannot run the search, with its message; on
    /// the library's, a state cannot be read.</exception>
    public static IReadOnlyList<Window> FindCoordinateWindows(this ILocalizable observer, in Window window, ILocalizable target, Frame frame,
        CoordinateSystem coordinateSystem, Coordinate coordinate, RelationalOperator relationalOperator, double value, WindowSearchOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(target);
        GeometryFinder.CheckCoordinateThreshold(coordinateSystem, coordinate, relationalOperator, value);
        options ??= WindowSearchOptions.Default;
        if (coordinateSystem != CoordinateSystem.Geodetic)
        {
            WindowSearchSettings.RejectDatum(options, $"the {coordinateSystem} coordinates");
        }

        WindowSearchSettings.CheckAdjustValue(options, relationalOperator);
        var step = WindowSearchSettings.RequireStep(options.Step, nameof(WindowSearchOptions));
        var aberration = options.Aberration ?? Aberration.None;
        double adjust = options.AdjustValue ?? 0.0;
        // A datum not given is the observer body's geodetic datum where it is not the body's shape (the Earth's WGS84, #995,
        // decided by S. Guillet, 2026-12-17), which gfposc_c, on the radii of the kernels, cannot take; otherwise the search
        // of before, bit for bit
        var datum = options.Datum ?? DefaultDatumOtherThanShape(observer);
        // CSPICE searches only in a frame SPICE reads as the library does (third review of #690), decided under the lock of the
        // search itself, so that the decision and the search see the same kernel pool (#983: decided under a lock of its own
        // before, a frame kernel unloaded between them made the CSPICE path refuse a frame the library searches in)
        if (SearchesOnSpice(observer, target) && CspiceTakesDatum(observer, frame, datum))
        {
            // SPICE uses km for the distance coordinates, the library m; angles are radians in both
            bool isDistance = coordinate is Coordinate.X or Coordinate.Y or Coordinate.Z or Coordinate.Range or Coordinate.Radius or Coordinate.Altitude;
            double scale = isDistance ? 1000.0 : 1.0;
            var windows = SpiceApi.Instance.FindWindowsOnCoordinateConstraintOrNull(window, observer.NaifId, target.NaifId, frame,
                coordinateSystem, coordinate, relationalOperator, value / scale, adjust / scale, aberration, step,
                () => WindowSearchSettings.RejectToleranceOnCspice(options.ConvergenceTolerance, nameof(WindowSearchOptions), "gfposc_c"));
            if (windows != null)
            {
                return WindowSearchSettings.InScaleOf(windows, window);
            }
        }

        return GeometryFinder.Find(window, CelestialItem.CoordinateQuantity(target, observer, frame, coordinateSystem, coordinate, aberration, window.StartDate, datum),
            relationalOperator, value, adjust, step, GeometryFinder.ToleranceOf(options.ConvergenceTolerance));
    }

    /// <summary>
    /// The windows where the magnitude of the Earth's magnetic field at the observer, from a <see cref="GeomagneticModel"/>,
    /// satisfies the relation (#1001): the South Atlantic Anomaly as the windows <see cref="RelationalOperator.LessThan"/> a
    /// threshold. The library's search, <see cref="GeometryFinder.FindWindows(Window, Func{Time, double}, RelationalOperator, double, WindowSearchOptions)"/>
    /// of <see cref="MagneticField.Magnitude"/> at the observer's geometric position (<see cref="MagneticFields.GetMagneticField(ILocalizable, in Time, GeomagneticModel, ReferenceEllipsoid)"/>).
    /// </summary>
    /// <remarks>
    /// The step must be at most half the time between two extremes of the magnitude: along an orbit of 420 km and 51.6°,
    /// 139 s at the shortest over a day, so 60 s for a low Earth orbit.
    /// </remarks>
    /// <param name="observer">The observer.</param>
    /// <param name="window">The search window.</param>
    /// <param name="relationalOperator">The relation.</param>
    /// <param name="value">The magnitude, T; ignored by the extremes.</param>
    /// <param name="model">The model, the release the user loaded (<see cref="GeomagneticModel.Load"/>).</param>
    /// <param name="options">The step (required), the convergence tolerance and the adjustment value; the aberration and the
    /// datum unset.</param>
    /// <returns>The windows, in time order, labelled in the scale of the search window's start.</returns>
    /// <exception cref="ArgumentNullException">The observer or the model is null.</exception>
    /// <exception cref="ArgumentException">The step is not given, an aberration or a datum is set, or an adjustment value
    /// with a relation other than an absolute extreme (<c>options</c>).</exception>
    /// <exception cref="InvalidOperationException">An epoch is outside the model's coverage, the observer is below
    /// 3485 km from the centre of the Earth, or its state cannot be read.</exception>
    public static IReadOnlyList<Window> FindMagneticFieldWindows(this ILocalizable observer, in Window window,
        RelationalOperator relationalOperator, double value, GeomagneticModel model, WindowSearchOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(model);
        return GeometryFinder.FindWindows(window, epoch => MagneticFields.FieldAt(observer, epoch, model, null).Magnitude,
            relationalOperator, value, options);
    }

    /// <summary>
    /// The windows when <paramref name="front"/> occults <paramref name="target"/> (the back body) as the observer sees
    /// them, with the types, shapes and frames of CSPICE's <c>gfoclt</c> (see the reference page on occultations).
    /// </summary>
    /// <remarks>
    /// CSPICE's <c>gfoclt</c> runs when the target is an item of the kernels searched on SPICE from the observer and the front
    /// body is of the kernels, unless the frame of a body modeled as an ellipsoid (the frame of the options, or else the body's
    /// own) is one the library computes (the ITRS of the Earth orientation parameters, the Earth's frame once
    /// <see cref="Configuration.SetEarthOrientationParameters"/> set them, TEME, CIRS, TIRS, the frame of a site or a spacecraft
    /// of the library), decided under the lock of the search (#994, choice C, decided by S. Guillet, 2026-12-17; before, CSPICE
    /// ran and threw <see cref="ArgumentException"/> for such a frame given in the options); the library's search otherwise.
    /// </remarks>
    /// <param name="observer">The observer.</param>
    /// <param name="window">The search window.</param>
    /// <param name="target">The occulted body.</param>
    /// <param name="front">The occulting body.</param>
    /// <param name="options">The step, the aberration, the shapes and frames of the bodies, the type of occultation and the
    /// convergence tolerance.</param>
    /// <returns>The windows, in time order, labelled in the scale of the search window's start.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The step is not given where the search does not infer it, a convergence tolerance
    /// is given on CSPICE's search, SPICE does not know a frame of the options on CSPICE's search (<c>options</c>, SPICE's error as inner
    /// exception); both bodies are points, a body modeled as an ellipsoid has no radii, or two participants are the
    /// same.</exception>
    /// <exception cref="InvalidOperationException">On the path of CSPICE, SPICE cannot run the search, with its message; on
    /// the library's, a state cannot be read.</exception>
    public static IReadOnlyList<Window> FindOccultationWindows(this ILocalizable observer, in Window window, ILocalizable target, INaifObject front,
        OccultationSearchOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(front);
        options ??= OccultationSearchOptions.Default;
        var aberration = options.Aberration ?? Aberration.None;
        var targetShape = options.TargetShape ?? OccultationBodyModel.DefaultShape(target);
        var frontShape = options.FrontShape ?? OccultationBodyModel.DefaultShape(front as ILocalizable ?? CelestialItem.Create(front.NaifId));
        try
        {
            if (target is CelestialItem item && item.SearchesOnSpice(observer) && front is ILocalizable frontItem && frontItem.IsSpiceBacked)
            {
                // CSPICE searches only where the frame of every ellipsoid is one SPICE reads as the library does: the frame of the
                // options, or else the body's own (the ITRS of the Earth orientation parameters for the Earth), decided under the
                // lock of the search (#994, choice C; #983's rule); a frame of the library takes the library's search
                var windows = OccultationSearch.SpiceOrNull(window, observer.NaifId, target.NaifId, targetShape, front.NaifId, frontShape,
                    options.OccultationType, aberration, options,
                    targetShape == ShapeType.Ellipsoid ? options.TargetFrame ?? (target as CelestialBody)?.Frame : null,
                    frontShape == ShapeType.Ellipsoid ? options.FrontFrame ?? (front as CelestialBody)?.Frame : null,
                    () =>
                    {
                        WindowSearchSettings.RejectToleranceOnCspice(options.ConvergenceTolerance, nameof(OccultationSearchOptions), "gfoclt_c");
                        return WindowSearchSettings.RequireStep(options.Step, nameof(OccultationSearchOptions));
                    });
                if (windows != null)
                {
                    return WindowSearchSettings.InScaleOf(windows, window);
                }
            }

            return WindowSearchSettings.InScaleOf(OccultationSearch.Managed(window, observer, target, targetShape, front, frontShape, options.OccultationType,
                aberration, OccultationStep(window, observer, target, front, options.Step), options), window);
        }
        catch (ArgumentException e) when (e.ParamName is "frontFrame" or "targetFrame")
        {
            throw FrameError(e, nameof(OccultationSearchOptions), e.ParamName == "frontFrame" ? "FrontFrame" : "TargetFrame");
        }
    }

    /// <summary>
    /// The step of the library's occultation search (decision 106 of #668, decided by S. Guillet, 2026-11-25): for a
    /// propagated or TLE spacecraft observer or target whose centre of propagation is the front body, inferred when not
    /// given, the smallest period about it over the window over 16, capped at half the window (one tick at least), and a
    /// step given above half that period refused; required otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">The step is not given and no spacecraft infers it (<c>options</c>).</exception>
    /// <exception cref="ArgumentOutOfRangeException">The step given exceeds half the period (<c>options</c>).</exception>
    private static TimeSpan OccultationStep(in Window window, ILocalizable observer, ILocalizable target, INaifObject front, TimeSpan? step)
    {
        TimeSpan? period = null;
        foreach (var participant in new[] { observer, target }.OfType<Spacecraft.Spacecraft>())
        {
            var p = participant.SmallestPeriodAbout(front, window);
            if (p.HasValue && (period is null || p < period)) period = p;
        }

        if (period is null)
        {
            return step ?? throw new ArgumentException(
                "OccultationSearchOptions.Step is required: give the step of the samples, shorter than the shortest window or gap to find. The search " +
                "infers it only for a propagated or TLE spacecraft whose centre of propagation is the front body, on the library's search.", "options");
        }

        if (step is { } given)
        {
            if (given > period.Value / 2)
            {
                throw new ArgumentOutOfRangeException("options", given,
                    $"OccultationSearchOptions.Step {given} exceeds half the period of the orbit about {front.Name}, {period.Value}: a step of at most half the period finds every eclipse.");
            }

            return given;
        }

        var halfWindow = (window.EndDate.ToTdb() - window.StartDate.ToTdb()) / 2;
        var cap = halfWindow > TimeSpan.Zero ? halfWindow : TimeSpan.FromTicks(1);
        var inferred = period.Value / 16;
        return inferred < cap ? inferred : cap;
    }

    /// <summary>
    /// A frame of the options SPICE does not know: the error of the search, its parameter the options (IC-14 of lot L6 of
    /// #668), SPICE's error kept as inner exception.
    /// </summary>
    internal static ArgumentException FrameError(ArgumentException error, string record, string property) =>
        new($"{record}.{property} names a frame SPICE does not know.", "options", error.InnerException ?? error);

    // Whether CSPICE's gfposc_c converts geodetic coordinates on the datum asked (#995): no datum, the routing of before, or the
    // shape of the observer body when the search frame is that body's own, the frame whose centre gives gfposc_c its radii;
    // any other datum the library's search, in the search frame as gfposc_c (CelestialItem.CoordinateQuantity)
    private static bool CspiceTakesDatum(ILocalizable observer, Frame frame, ReferenceEllipsoid datum) =>
        datum is null || observer is CelestialBody body && frame is not null &&
        string.Equals(frame.Name, body.Frame?.Name, StringComparison.OrdinalIgnoreCase) &&
        datum.EquatorialRadius.Equals(body.EquatorialRadius) && datum.Flattening.Equals(body.Flattening);

    // The geodetic datum of the observer's body (a site's body for a site) when it is not the shape of the body, else null
    private static ReferenceEllipsoid DefaultDatumOtherThanShape(ILocalizable observer)
    {
        var body = observer switch
        {
            CelestialBody celestialBody => celestialBody,
            Site site => site.CelestialBody,
            _ => null
        };
        if (body is null || !(body.EquatorialRadius > 0.0))
        {
            return null;
        }

        var datum = body.GeodeticDatum;
        return datum.EquatorialRadius.Equals(body.EquatorialRadius) && datum.Flattening.Equals(body.Flattening) ? null : datum;
    }

    // Whether CSPICE runs a distance or coordinate search of the target seen from the observer
    private static bool SearchesOnSpice(ILocalizable observer, ILocalizable target) => target switch
    {
        CelestialItem item => item.SearchesOnSpice(observer),
        Site site => site.SearchesOnSpice(observer),
        _ => false
    };
}
