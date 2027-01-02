// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Ssa;
using Matrix = IO.Astrodynamics.Math.Matrix;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The 2D probability of an encounter, which its analysis gave until 13.10.0 (#1137): the Gaussian of its encounter plane integrated over the disc
/// of the two radii, or the greatest one with the covariance of one object. A closed computation, which resolves the differences that the tests of
/// the trajectories measure below the 1e-5 of the integral over time.
/// </summary>
internal static class TwoDimensionalProbability
{
    internal static double Of(EncounterCase encounter)
    {
        var (first, second, risk) = (encounter.ProtectedState, encounter.SecondaryState, encounter.CollisionRisk);
        var (miss, _) = ConjunctionAssessment.ProjectOntoEncounterPlane(second.Position - first.Position, second.Velocity - first.Velocity, Matrix.Identity(3));
        bool single = encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.SingleCovarianceMaximumPcUsed);
        return (single
            ? ConjunctionAssessment.ComputeSingleCovarianceMaximumCollisionProbability(miss, risk.ProjectedCovariance, risk.CombinedHardBodyRadiusMeters)
            : ConjunctionAssessment.ComputeFosterCollisionProbability(miss, risk.ProjectedCovariance, risk.CombinedHardBodyRadiusMeters))!.Value;
    }
}
