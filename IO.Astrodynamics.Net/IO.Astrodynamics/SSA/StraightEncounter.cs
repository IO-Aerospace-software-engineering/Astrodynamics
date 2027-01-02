// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
namespace IO.Astrodynamics.Ssa;

/// <summary>
/// An encounter seen from one date as a straight motion between two uncertainties that do not change: what the 2D
/// probability is computed from, but at the date and for the pair of orbits that the two would most probably meet at.
/// </summary>
/// <remarks>The searches of a maximum go about on it; the expected number of collisions alone gives the value.</remarks>
/// <param name="MissX">The miss across the relative velocity, along the first axis, in m.</param>
/// <param name="MissY">The miss along the second axis.</param>
/// <param name="Covariance">The covariance of the relative position across the velocity; null when it is not one.</param>
/// <param name="Slope">Half the change per second of the squared distance in sigmas: 0 where the two most probably meet.</param>
/// <param name="Stiffness">Half its second derivative for a straight motion, in 1/s².</param>
/// <param name="Share1">The part of object 1 in the covariance of the relative position, the trace of C⁻¹ C1.</param>
/// <param name="Share2">The part of object 2.</param>
internal readonly record struct StraightEncounter(
    double MissX,
    double MissY,
    EncounterPlaneGaussian? Covariance,
    double Slope,
    double Stiffness,
    double Share1,
    double Share2)
{
    /// <summary>The probability of a straight encounter, over the square of the area of the disc.</summary>
    internal double Probability(double radius)
    {
        if (Covariance is not { } covariance)
        {
            return 0.0;
        }

        var (x, y) = covariance.ToPrincipal(MissX, MissY);
        return EncounterPlaneProbability.OverEqualSquare(x, y, covariance.MajorVariance, covariance.MinorVariance, radius);
    }
}
