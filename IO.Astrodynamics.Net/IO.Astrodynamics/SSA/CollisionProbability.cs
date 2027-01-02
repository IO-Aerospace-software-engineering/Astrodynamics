// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Body;
using System;
using System.Threading;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The probability of collision of two objects given by their states at the time of closest approach: the methods of the
/// conjunction analysis, and the 2D one (R19 of #668, decided by S. Guillet, 2026-11-19).
/// </summary>
/// <remarks>
/// <para>
/// Each state carries the covariance of its object at TCA (6×6, in its frame). The two states are at one instant, in one
/// frame and about one observer; a pair in an inertial frame other than ICRF is converted to ICRF (<see cref="StateVector.ToFrame"/>,
/// which turns the covariance). <see cref="Of"/> is the probability to use, of any encounter and about any body: that of an
/// <see cref="EncounterCase"/> and of <see cref="Ccsds.Cdm.ToEncounter"/> of the same states, bit for bit. See the conjunction
/// assessment reference, "The probability of collision".
/// </para>
/// </remarks>
public static class CollisionProbability
{
    /// <summary>
    /// The probability of collision of two objects whose covariances are known: the expected number of collisions over their
    /// approach (D. T. Hall, 2021), on their real motion (#1137, decided by S. Guillet, 2027-01-01).
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <param name="cancellationToken">Stops the computation.</param>
    /// <returns>The probability; null when a state has no covariance (<see cref="FrisbeeMax"/> for one covariance), when a
    /// covariance is not one beyond the rounding of its terms, or when the integral does not settle: nothing says then that
    /// the encounter is safe.</returns>
    /// <remarks>
    /// <para>
    /// The uncertainty of each object is Gaussian in its orbital elements, so that it bends with the orbit; the rate at which
    /// the two run into the sphere of their radii is integrated over time, from the farthest point before the closest
    /// approach to the farthest after it, half an orbit at most on each side, each object on its two-body orbit about the
    /// observer of its state. Nothing is assumed of the speed, of the duration or of the size of the uncertainty. On a fast
    /// and straight encounter it is <see cref="Foster2D"/>.
    /// </para>
    /// <para>It counts two collisions for two objects that meet, part and meet again in one approach, so it is an upper bound
    /// then. An object about a point without gravity of its own, a Lagrange point, goes straight on.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">A state is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0.</exception>
    /// <exception cref="ArgumentException">The states are at two instants, in two frames or about two observers (named
    /// <paramref name="object2"/>).</exception>
    /// <exception cref="OperationCanceledException">The computation was stopped.</exception>
    public static double? Of(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters,
        CancellationToken cancellationToken = default)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        return object1.Covariance is null || object2.Covariance is null
            ? null
            : Encounter(object1, object2, combinedHardBodyRadiusMeters).Compute(cancellation: cancellationToken).Probability;
    }

    /// <summary>
    /// The 2D probability of collision of Foster and Estes (1992) in CARA's Pc2D form, both covariances given: a straight
    /// relative motion and a covariance that does not change. <see cref="Of"/> is the probability to use.
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <returns>The probability; null when a state has no covariance, or when the projected covariance is not positive
    /// (<see cref="FrisbeeMax"/> for one covariance).</returns>
    /// <remarks>
    /// The in-plane miss, the projection of the combined position covariance on the encounter plane, its eigenvalues raised
    /// to CARA's clip (1e-4 R)², and the integral of the Gaussian over the disc of the combined hard-body radius R (within
    /// 2.0e-14 of the exact integral of <c>tools/collision_probability</c>). It is kept to compare with the services that
    /// give it: no analysis, ranking, avoidance option or document of the library uses it since 14.0.0. It can be far too
    /// low, without a sign of it, when the objects come slowly together or when an uncertainty of kilometres bends with the
    /// orbit: 4.5e-23 for 1.5e-4 on one of the 53 encounters that NASA publishes (#1137).
    /// </remarks>
    /// <exception cref="ArgumentNullException">A state is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0.</exception>
    /// <exception cref="ArgumentException">The states are at two instants, in two frames or about two observers (named
    /// <paramref name="object2"/>).</exception>
    public static double? Foster2D(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        if (object1.Covariance is null || object2.Covariance is null)
        {
            return null;
        }

        return ConjunctionAssessment.Foster2DAt(new PairUncertainty(object1, object2), combinedHardBodyRadiusMeters);
    }

    /// <summary>
    /// The maximum probability of collision when one object alone has a covariance, Frisbee's (2015) on the real motion: the
    /// greatest expected number of collisions when the other object may be anywhere along one line of orbits (the analysis's
    /// <see cref="EncounterQualityFlags.SingleCovarianceMaximumPcUsed"/>).
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with or without its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with or without its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <param name="cancellationToken">Stops the computation.</param>
    /// <returns>The maximum probability; null when neither state has a covariance, or when the expected number of collisions
    /// of the other object known exactly cannot be computed.</returns>
    /// <remarks>
    /// The line goes from where the other object is to where the known one is, at each date of the approach, its velocity
    /// turned with its position; its length and its date are those that give the most. On a fast and straight encounter it is
    /// Frisbee's maximum. It is not a bound of every uncertainty that can be imagined: another one, of the velocity too, can give
    /// more in a slow encounter. It was above the probability of the 53 encounters that NASA publishes, whichever of the two
    /// covariances is hidden (#1137; the 2D maximum was up to 9 times under it).
    /// </remarks>
    /// <exception cref="ArgumentNullException">A state is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0.</exception>
    /// <exception cref="ArgumentException">Both states have a covariance (use <see cref="Of"/>), or the states are
    /// at two instants, in two frames or about two observers (named <paramref name="object2"/>).</exception>
    /// <exception cref="OperationCanceledException">The computation was stopped.</exception>
    public static double? FrisbeeMax(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters,
        CancellationToken cancellationToken = default)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        if (object1.Covariance is not null && object2.Covariance is not null)
        {
            throw new ArgumentException(
                "Both states have a covariance: the maximum probability applies when one covariance alone is known; use Of.",
                nameof(object2));
        }

        if (object1.Covariance is null && object2.Covariance is null)
        {
            return null;
        }

        return Encounter(object1, object2, combinedHardBodyRadiusMeters).Compute(cancellation: cancellationToken).Probability;
    }

    /// <summary>
    /// The greatest probability of collision that a better knowledge of the objects could reach (#1094): the greatest
    /// <see cref="Of"/> when the sigmas of each object are divided, by a factor of its own, by up to
    /// <paramref name="maximumReduction"/>.
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <param name="maximumReduction">The greatest factor the sigmas of an object are divided by, from 1 to 1e6 (1000 by
    /// default).</param>
    /// <param name="cancellationToken">Stops the computation.</param>
    /// <returns>The probability, never below <see cref="Of"/>; null when it is null, or when a value that the search compares
    /// could not be computed.</returns>
    /// <remarks>
    /// A low probability with large covariances says that the positions are badly known, not that the objects are far from
    /// each other (the dilution region): it grows as the orbits are determined better. This value close to the probability
    /// says that the probability is not low for that reason; far above it, that it may grow with the next orbit determination.
    /// </remarks>
    /// <exception cref="ArgumentNullException">A state is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0; the reduction is not between
    /// 1 and 1e6.</exception>
    /// <exception cref="ArgumentException">The states are at two instants, in two frames or about two observers (named
    /// <paramref name="object2"/>).</exception>
    /// <exception cref="OperationCanceledException">The computation was stopped.</exception>
    public static double? ScaledMax(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters,
        double maximumReduction = 1000.0, CancellationToken cancellationToken = default)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        CheckReduction(maximumReduction);
        return Encounter(object1, object2, combinedHardBodyRadiusMeters).ScaledMaximum(maximumReduction, cancellationToken);
    }

    /// <summary>
    /// <see cref="ScaledMax(StateVector, StateVector, double, double, CancellationToken)"/> of an encounter, with the covariances its analysis
    /// used (propagated to TCA, held in RTN or given there) and its combined hard-body radius (#1094).
    /// </summary>
    /// <param name="encounter">The encounter of an analysis, of an avoidance option or of a CDM.</param>
    /// <param name="maximumReduction">The greatest factor the sigmas of an object are divided by, from 1 to 1e6 (1000 by
    /// default).</param>
    /// <param name="cancellationToken">Stops the computation.</param>
    /// <returns>The probability, never below that of the encounter; null when a participant has no covariance (the maximum
    /// probability of the encounter is then <see cref="FrisbeeMax"/>'s) or the encounter no probability.</returns>
    /// <exception cref="ArgumentNullException">The encounter is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The reduction is not between 1 and 1e6.</exception>
    /// <exception cref="OperationCanceledException">The computation was stopped.</exception>
    public static double? ScaledMax(EncounterCase encounter, double maximumReduction = 1000.0,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        CheckReduction(maximumReduction);
        return encounter.Probability?.ScaledMaximum(maximumReduction, cancellationToken);
    }

    /// <summary>
    /// The probability of an encounter if the two objects had another size: the probability that its analysis would give with this
    /// combined hard-body radius, everything else the same.
    /// </summary>
    /// <param name="encounter">The encounter of an analysis, of an avoidance option or of a CDM.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <param name="cancellationToken">Stops the computation.</param>
    /// <returns>The probability, that of the encounter bit for bit with its own radius; null where the analysis gives none.</returns>
    /// <remarks>
    /// The covariances are those the analysis used, propagated to TCA, held in RTN or given there, and a burn of either object
    /// still ends the approach that is read: <see cref="Of"/> of the two states of the encounter knows neither. It is for a size that is
    /// assumed, or for that of one part of an object.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The encounter is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0.</exception>
    /// <exception cref="OperationCanceledException">The computation was stopped.</exception>
    public static double? WithRadius(EncounterCase encounter, double combinedHardBodyRadiusMeters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        CheckRadius(combinedHardBodyRadiusMeters);
        return encounter.Probability?.WithRadius(combinedHardBodyRadiusMeters).Compute(cancellation: cancellationToken).Probability;
    }

    private static EncounterProbability Encounter(StateVector object1, StateVector object2, double radius) =>
        new(new PairUncertainty(object1, object2), radius);

    private static void CheckRadius(double combinedHardBodyRadiusMeters)
    {
        if (!double.IsFinite(combinedHardBodyRadiusMeters) || combinedHardBodyRadiusMeters <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(combinedHardBodyRadiusMeters), combinedHardBodyRadiusMeters,
                "The combined hard-body radius must be finite and above 0.");
        }
    }

    private static void CheckReduction(double maximumReduction)
    {
        if (!(maximumReduction >= 1.0 && maximumReduction <= 1.0e6))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumReduction), maximumReduction,
                "The greatest reduction of the sigmas must be between 1 and 1e6.");
        }
    }

    // The rules of the arguments, the pair in ICRF
    private static (StateVector, StateVector) Checked(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters)
    {
        ArgumentNullException.ThrowIfNull(object1);
        ArgumentNullException.ThrowIfNull(object2);
        CheckRadius(combinedHardBodyRadiusMeters);

        if (object1.Epoch != object2.Epoch || !object1.Frame.Equals(object2.Frame) || object1.Observer.NaifId != object2.Observer.NaifId)
        {
            throw new ArgumentException(
                $"The two states must be at one instant, in one frame and about one observer: {object1.Epoch}, {ReferenceSystem.FrameNameOf(object1.Observer, object1.Frame)}, " +
                $"{object1.Observer.Name} against {object2.Epoch}, {ReferenceSystem.FrameNameOf(object2.Observer, object2.Frame)}, {object2.Observer.Name}.", nameof(object2));
        }

        return object1.Frame.Equals(Frame.ICRF) ? (object1, object2) : (object1.ToFrame(Frame.ICRF), object2.ToFrame(Frame.ICRF));
    }
}
