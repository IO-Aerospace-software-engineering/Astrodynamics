using System;
using System.Collections.Generic;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Ssa;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The <c>collision_probability</c> category (spec.md section 16.2): the 2D Pc of an encounter given at TCA, or
/// Frisbee's maximum Pc when one covariance is absent, the sigmas of the encounter plane and whether the covariance was
/// raised to CARA's clip, by the public <see cref="CollisionProbability"/> and the encounter of the CDM that holds the
/// two states (<see cref="EncounterMessage"/>, <see cref="IO.Astrodynamics.Ccsds.Cdm.ToEncounter"/>; R19 and
/// decision 110 of #668).
/// </summary>
/// <remarks>
/// <para>
/// The Pc is <see cref="CollisionProbability.Foster2D"/> of the two states (<c>collision_probability</c>), or
/// Frisbee's maximum of the same formula when one covariance is absent (<c>maximum_collision_probability</c>, the
/// library's internal one): the category compares the 2D formula, which the analysis of an encounter no longer gives
/// (#1137, <see cref="CollisionProbability.Of"/>). <c>remediated</c> is
/// <see cref="EncounterQualityFlags.CovarianceRemediated"/> of the encounter.
/// </para>
/// <para>
/// The sigmas are the square roots of the eigenvalues of the framework's encounter-plane covariance
/// (<see cref="CollisionRisk.ProjectedCovariance"/>) of the given covariances alone: an absent covariance is then given
/// as zero, since the projection the framework reports with one covariance absent holds Frisbee's addition. The
/// framework reports that covariance after the clip: an eigenvalue it raised to the clip, (1e-4 HBR)², is not the
/// eigenvalue before the clip that spec.md section 16.2 compares, and its sigma is an output the solver cannot give.
/// </para>
/// </remarks>
public class CollisionProbabilitySolver : ICategorySolver
{
    // CARA's clip of an eigenvalue of the encounter-plane covariance: (1e-4 HBR)² (spec.md section 16.2)
    private const double ClipFactor = 1e-4;

    public string Category => "collision_probability";

    public Dictionary<string, object> Solve(CaseInput caseInput)
    {
        var inputs = InputParser.ParseCollisionProbabilityInputs(caseInput.Inputs);
        var tca = EpochParser.Parse(inputs.Tca);
        double hardBodyRadius = UnitConversion.KmToM(inputs.HardBodyRadiusKm);
        var cdm = EncounterMessage.Of(tca, inputs.Objects);
        var encounter = cdm.ToEncounter(hardBodyRadius);
        var object1 = cdm.ToStateVector(CdmObjectRole.Object1);
        var object2 = cdm.ToStateVector(CdmObjectRole.Object2);
        bool oneAbsent = inputs.Objects.Exists(o => o.CovarianceRtn == null);
        var outputs = new Dictionary<string, object>
        {
            [oneAbsent ? "maximum_collision_probability" : "collision_probability"] = SolverOutput.Of(() =>
                (oneAbsent ? TwoDimensionalMaximum(object1, object2, hardBodyRadius) : CollisionProbability.Foster2D(object1, object2, hardBodyRadius)) ??
                throw new InvalidOperationException($"The framework gives no Pc for this encounter (flags {encounter.EncounterState.QualityFlags}).")),
            ["remediated"] = encounter.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.CovarianceRemediated)
        };

        var given = oneAbsent
            ? EncounterMessage.Of(tca, inputs.Objects, absentAsZero: true).ToEncounter(hardBodyRadius)
            : encounter;
        var (major, minor) = Eigenvalues(given.CollisionRisk.ProjectedCovariance);
        double clip = ClipFactor * hardBodyRadius * (ClipFactor * hardBodyRadius);
        outputs["encounter_plane_sigma_major_km"] = Sigma(major, clip);
        outputs["encounter_plane_sigma_minor_km"] = Sigma(minor, clip);
        return outputs;
    }

    // Frisbee's maximum of the 2D Pc, the covariance of one object given
    private static double? TwoDimensionalMaximum(StateVector object1, StateVector object2, double hardBodyRadius)
    {
        var known = object1.Covariance ?? object2.Covariance;
        if (known == null)
        {
            return null;
        }

        var (miss, covariance) = ConjunctionAssessment.ProjectOntoEncounterPlane(object2.Position - object1.Position,
            object2.Velocity - object1.Velocity, known.Value.SubMatrix(0, 0, 3, 3));
        return ConjunctionAssessment.ComputeSingleCovarianceMaximumCollisionProbability(miss, covariance, hardBodyRadius);
    }

    // The sigma of an eigenvalue in km, or the reason it is not the eigenvalue before the clip
    private static object Sigma(double eigenvalue, double clip)
    {
        return SolverOutput.Of(() => eigenvalue > clip * (1.0 + 1e-9)
            ? UnitConversion.MToKm(System.Math.Sqrt(eigenvalue))
            : throw new InvalidOperationException(
                $"The framework raised this eigenvalue of the encounter-plane covariance to the clip ({eigenvalue:R} m², clip {clip:R} m²) and reports it after the clip only."));
    }

    /// <summary>The eigenvalues of a symmetric 2x2 matrix, the larger first.</summary>
    internal static (double Major, double Minor) Eigenvalues(Matrix matrix)
    {
        double a = matrix.Get(0, 0);
        double b = 0.5 * (matrix.Get(0, 1) + matrix.Get(1, 0));
        double c = matrix.Get(1, 1);
        double mean = 0.5 * (a + c);
        double radius = System.Math.Sqrt(0.25 * (a - c) * (a - c) + b * b);
        double major = mean + radius;

        // The minor one from the determinant, without the cancellation of mean − radius
        double minor = major > 0.0 ? (a * c - b * b) / major : mean - radius;
        return (major, minor);
    }
}
