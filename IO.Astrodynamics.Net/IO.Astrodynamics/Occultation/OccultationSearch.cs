// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Occultation;

/// <summary>
/// The two paths of an occultation search behind <see cref="Body.WindowSearches.FindOccultationWindows"/>: the managed search of the
/// library, and CSPICE's <c>gfoclt</c> when every participant is in the kernels and the frame of every ellipsoid is one SPICE
/// reads (<see cref="SpiceOrNull"/>). Both apply the same rules to the
/// shapes and to <see cref="OccultationType.None"/>.
/// </summary>
internal static class OccultationSearch
{
    /// <summary>
    /// The managed search: the windows, in TDB, where <paramref name="frontBody"/> occults <paramref name="target"/> as
    /// <paramref name="observer"/> sees them.
    /// </summary>
    /// <exception cref="ArgumentException">Both bodies are points, a body modeled as an ellipsoid has no radii, or two
    /// participants are the same.</exception>
    internal static IReadOnlyList<Window> Managed(in Window searchWindow, ILocalizable observer, ILocalizable target,
        ShapeType targetShape, INaifObject frontBody, ShapeType frontShape, OccultationType occultationType,
        Aberration aberration, in TimeSpan stepSize, OccultationSearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(frontBody);
        options ??= OccultationSearchOptions.Default;
        if (occultationType == OccultationType.None)
        {
            return Complement(Managed(searchWindow, observer, target, targetShape, frontBody, frontShape, OccultationType.Any, aberration, stepSize, options),
                searchWindow);
        }

        var front = frontBody as ILocalizable ?? CelestialItem.Create(frontBody.NaifId);
        var evaluator = new OccultationEvaluator(observer, target, targetShape, options.TargetFrame, front, frontShape, options.FrontFrame, aberration,
            searchWindow.StartDate.ToTdb());
        return OccultationFinder.FindWindows(evaluator, searchWindow, occultationType, stepSize,
            options.ConvergenceTolerance ?? OccultationSearchOptions.DefaultConvergenceTolerance);
    }

    /// <summary>
    /// <see cref="Spice"/>, or null where the frame of a body modeled as an ellipsoid is one whose reads are the library's
    /// (<see cref="SpiceApi.ManagedReadFrame"/>: the ITRS of the Earth orientation parameters, TEME, CIRS, TIRS, the frame of a
    /// site or a spacecraft of the library), which the library's search reads (#994, choice C, decided by S. Guillet,
    /// 2026-12-17). The decision, <paramref name="onCspice"/> and the search take one lock, the lock of the SPICE calls, so that
    /// they see the same kernel pool (#983's rule).
    /// </summary>
    /// <param name="searchWindow">The search window.</param>
    /// <param name="observerId">The NAIF id of the observer.</param>
    /// <param name="targetId">The NAIF id of the target.</param>
    /// <param name="targetShape">The shape of the target.</param>
    /// <param name="frontBodyId">The NAIF id of the front body.</param>
    /// <param name="frontShape">The shape of the front body.</param>
    /// <param name="occultationType">The type of occultation.</param>
    /// <param name="aberration">The aberration correction.</param>
    /// <param name="options">The options, whose frames CSPICE is handed as before (null for the frames the kernels associate
    /// with the bodies).</param>
    /// <param name="targetEllipsoidFrame">The frame of the target's ellipsoid the decision reads (the options' or the
    /// body's), null for a point or a body without a frame of the library's types.</param>
    /// <param name="frontEllipsoidFrame">The frame of the front body's ellipsoid the decision reads, likewise.</param>
    /// <param name="onCspice">The checks of the CSPICE path, run where the search is CSPICE's, before it, under the lock; it
    /// returns the step of the search and calls no SPICE and takes no other lock.</param>
    /// <returns>The windows, in TDB, or null where the library's search runs.</returns>
    internal static IReadOnlyList<Window> SpiceOrNull(in Window searchWindow, int observerId, int targetId, ShapeType targetShape,
        int frontBodyId, ShapeType frontShape, OccultationType occultationType, Aberration aberration, OccultationSearchOptions options,
        Frame targetEllipsoidFrame, Frame frontEllipsoidFrame, Func<TimeSpan> onCspice)
    {
        lock (SpiceApi.SyncRoot)
        {
            if (targetEllipsoidFrame != null && SpiceApi.ManagedReadFrame(targetEllipsoidFrame) != null ||
                frontEllipsoidFrame != null && SpiceApi.ManagedReadFrame(frontEllipsoidFrame) != null)
            {
                return null;
            }

            var stepSize = onCspice();
            return Spice(searchWindow, observerId, targetId, targetShape, frontBodyId, frontShape, occultationType, aberration, stepSize, options);
        }
    }

    /// <summary>
    /// The search by CSPICE's <c>gfoclt</c>, for participants that are all in the kernels: the windows, in TDB.
    /// </summary>
    /// <remarks>
    /// <c>gfoclt</c> accepts only <c>ANY</c> with a point: the full occultation of a point back body and the annular
    /// one of a point front body, which are that condition, are searched as <c>ANY</c>, and the types that cannot happen
    /// with a point give no window, as in the managed search (<see cref="OccultationFinder.MarginsOf"/>).
    /// </remarks>
    /// <exception cref="ArgumentException">Both bodies are points.</exception>
    internal static IReadOnlyList<Window> Spice(in Window searchWindow, int observerId, int targetId, ShapeType targetShape,
        int frontBodyId, ShapeType frontShape, OccultationType occultationType, Aberration aberration, in TimeSpan stepSize,
        OccultationSearchOptions options)
    {
        if (targetShape == ShapeType.Point && frontShape == ShapeType.Point)
        {
            throw new ArgumentException("The front and back bodies cannot both be points.");
        }

        options ??= OccultationSearchOptions.Default;
        if (occultationType == OccultationType.None)
        {
            return Complement(Spice(searchWindow, observerId, targetId, targetShape, frontBodyId, frontShape, OccultationType.Any, aberration, stepSize, options),
                searchWindow);
        }

        bool hasPoint = targetShape == ShapeType.Point || frontShape == ShapeType.Point;
        if (OccultationFinder.MarginsOf(occultationType, frontShape == ShapeType.Point, targetShape == ShapeType.Point) == OccultationMargin.None)
        {
            return Array.Empty<Window>();
        }

        return SpiceApi.Instance.FindWindowsOnOccultationConstraint(searchWindow, observerId, targetId, targetShape, frontBodyId, frontShape,
            hasPoint ? OccultationType.Any : occultationType, aberration, stepSize, options.FrontFrame, options.TargetFrame).ToArray();
    }

    /// <summary>The parts of the search window, in TDB, outside the given windows, which are sorted and disjoint.</summary>
    internal static IReadOnlyList<Window> Complement(IReadOnlyList<Window> windows, in Window searchWindow)
    {
        var result = new List<Window>();
        var cursor = searchWindow.StartDate.ToTdb();
        var end = searchWindow.EndDate.ToTdb();
        foreach (var window in windows.OrderBy(w => w.StartDate))
        {
            var start = window.StartDate.ToTdb();
            if (start > cursor)
            {
                result.Add(new Window(cursor, start));
            }

            var windowEnd = window.EndDate.ToTdb();
            if (windowEnd > cursor)
            {
                cursor = windowEnd;
            }
        }

        if (end > cursor)
        {
            result.Add(new Window(cursor, end));
        }

        return result;
    }
}
