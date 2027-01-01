// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Body;
using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The 2D probability of collision of two objects given by their states at the time of closest approach, the methods
/// of the conjunction analysis, one method per Pc method (R19 of #668, decided by S. Guillet, 2026-11-19).
/// </summary>
/// <remarks>
/// <para>
/// Each state carries the covariance of its object at TCA (6×6, in its frame). The two states are at one instant, in one
/// frame and about one observer; a pair in an inertial frame other than ICRF is converted to ICRF (<see cref="StateVector.ToFrame"/>,
/// which turns the covariance). The probability is the analysis's: the in-plane miss, the projection of the combined
/// position covariance on the encounter plane, its eigenvalues raised to CARA's clip (1e-4 R)², and the integral of the
/// Gaussian over the disc of the combined hard-body radius R (CARA's Pc2D, within 2.0e-14 of the exact Pc of
/// <c>tools/collision_probability</c>), so <see cref="Ccsds.Cdm.ToEncounter"/> of the same states gives the same Pc
/// bit for bit (decision 110 of #668, decided by S. Guillet, 2026-11-26). See the conjunction assessment reference,
/// "Practical Limits".
/// </para>
/// </remarks>
public static class CollisionProbability
{
    /// <summary>
    /// The probability of collision of Foster and Estes (1992) in CARA's Pc2D form, both covariances given.
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <returns>The probability; null when a state has no covariance, or when the projected covariance is not positive
    /// (<see cref="FrisbeeMax"/> for one covariance).</returns>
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

        return ConjunctionAssessment.CollisionRiskAt(object1, object2, combinedHardBodyRadiusMeters).ProbabilityOfCollision;
    }

    /// <summary>
    /// The maximum probability of collision of Frisbee when one object alone has a covariance: the probability of the
    /// covariance of the other object that maximizes it (the analysis's <see cref="EncounterQualityFlags.SingleCovarianceMaximumPcUsed"/>).
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with or without its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with or without its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <returns>The maximum probability; null when neither state has a covariance, or when the projected covariance is
    /// not positive.</returns>
    /// <exception cref="ArgumentNullException">A state is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not finite or not above 0.</exception>
    /// <exception cref="ArgumentException">Both states have a covariance (use <see cref="Foster2D"/>), or the states are
    /// at two instants, in two frames or about two observers (named <paramref name="object2"/>).</exception>
    public static double? FrisbeeMax(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        if (object1.Covariance is not null && object2.Covariance is not null)
        {
            throw new ArgumentException(
                "Both states have a covariance: the maximum probability applies when one covariance alone is known; use Foster2D.",
                nameof(object2));
        }

        if (object1.Covariance is null && object2.Covariance is null)
        {
            return null;
        }

        return ConjunctionAssessment.CollisionRiskAt(object1, object2, combinedHardBodyRadiusMeters).ProbabilityOfCollision;
    }

    /// <summary>
    /// The greatest probability of collision that a better knowledge of the objects could reach (#1094): the greatest
    /// <see cref="Foster2D"/> when the sigmas of each object are divided, by a factor of its own, by up to
    /// <paramref name="maximumReduction"/>.
    /// </summary>
    /// <param name="object1">The state of object 1 at TCA, with its covariance.</param>
    /// <param name="object2">The state of object 2 at TCA, with its covariance.</param>
    /// <param name="combinedHardBodyRadiusMeters">The radius of the sphere that bounds both objects, in m, finite and
    /// above 0.</param>
    /// <param name="maximumReduction">The greatest factor the sigmas of an object are divided by, from 1 to 1e6 (1000 by
    /// default).</param>
    /// <returns>The probability, never below <see cref="Foster2D"/>; null when it is null.</returns>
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
    public static double? ScaledMax(StateVector object1, StateVector object2, double combinedHardBodyRadiusMeters,
        double maximumReduction = 1000.0)
    {
        (object1, object2) = Checked(object1, object2, combinedHardBodyRadiusMeters);
        CheckReduction(maximumReduction);
        return object1.Covariance is { } covariance1 && object2.Covariance is { } covariance2
            ? ConjunctionAssessment.ScaledMaximum(ConjunctionAssessment.BuildRelativeState(object1, object2), covariance1,
                covariance2, combinedHardBodyRadiusMeters, maximumReduction)
            : null;
    }

    /// <summary>
    /// <see cref="ScaledMax(StateVector, StateVector, double, double)"/> of an encounter, with the covariances its analysis
    /// used (propagated to TCA, held in RTN or given there) and its combined hard-body radius (#1094).
    /// </summary>
    /// <param name="encounter">The encounter of an analysis, of an avoidance option or of a CDM.</param>
    /// <param name="maximumReduction">The greatest factor the sigmas of an object are divided by, from 1 to 1e6 (1000 by
    /// default).</param>
    /// <returns>The probability, never below that of the encounter; null when a participant has no covariance (the maximum
    /// probability of the encounter is then <see cref="FrisbeeMax"/>'s) or the encounter no probability.</returns>
    /// <exception cref="ArgumentNullException">The encounter is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The reduction is not between 1 and 1e6.</exception>
    public static double? ScaledMax(EncounterCase encounter, double maximumReduction = 1000.0)
    {
        ArgumentNullException.ThrowIfNull(encounter);
        CheckReduction(maximumReduction);
        return encounter.ProtectedCovariance?.CovarianceInertial is { } covariance1 &&
               encounter.SecondaryCovariance?.CovarianceInertial is { } covariance2 && encounter.CollisionRisk != null
            ? ConjunctionAssessment.ScaledMaximum(encounter.EncounterState.RelativeState, covariance1, covariance2,
                encounter.CollisionRisk.CombinedHardBodyRadiusMeters, maximumReduction)
            : null;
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
        if (!double.IsFinite(combinedHardBodyRadiusMeters) || combinedHardBodyRadiusMeters <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(combinedHardBodyRadiusMeters), combinedHardBodyRadiusMeters,
                "The combined hard-body radius must be finite and above 0.");
        }

        if (object1.Epoch != object2.Epoch || !object1.Frame.Equals(object2.Frame) || object1.Observer.NaifId != object2.Observer.NaifId)
        {
            throw new ArgumentException(
                $"The two states must be at one instant, in one frame and about one observer: {object1.Epoch}, {ReferenceSystem.FrameNameOf(object1.Observer, object1.Frame)}, " +
                $"{object1.Observer.Name} against {object2.Epoch}, {ReferenceSystem.FrameNameOf(object2.Observer, object2.Frame)}, {object2.Observer.Name}.", nameof(object2));
        }

        return object1.Frame.Equals(Frame.ICRF) ? (object1, object2) : (object1.ToFrame(Frame.ICRF), object2.ToFrame(Frame.ICRF));
    }
}
