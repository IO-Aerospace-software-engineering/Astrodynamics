// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System.Globalization;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// Stores the collision-risk products derived from an encounter.
/// </summary>
/// <remarks>
/// A result of the library: <see cref="ConjunctionAssessment"/> and <see cref="IO.Astrodynamics.Ccsds.Cdm.ToEncounter"/> build
/// it, its constructors internal (R17 of #668, choice 4, lot L7; public before 11.0.0).
/// </remarks>
public sealed class CollisionRisk
{
    /// <summary>
    /// Initializes a collision-risk result.
    /// </summary>
    internal CollisionRisk(
        double combinedHardBodyRadiusMeters,
        double? probabilityOfCollision,
        Matrix projectedCovariance,
        double radialSigmaMeters,
        double inTrackSigmaMeters,
        double crossTrackSigmaMeters)
    {
        CombinedHardBodyRadiusMeters = combinedHardBodyRadiusMeters;
        ProbabilityOfCollision = probabilityOfCollision;
        _projectedCovariance = projectedCovariance.Copy();
        RadialSigmaMeters = radialSigmaMeters;
        InTrackSigmaMeters = inTrackSigmaMeters;
        CrossTrackSigmaMeters = crossTrackSigmaMeters;
    }

    /// <summary>
    /// Gets the combined hard-body radius used for collision-probability calculations, in meters.
    /// </summary>
    public double CombinedHardBodyRadiusMeters { get; }

    /// <summary>
    /// Gets the probability of collision: the expected number of collisions over the approach
    /// (<see cref="CollisionProbability.Of"/>), or the greatest one (<see cref="CollisionProbability.FrisbeeMax"/>) when the
    /// covariance of one object alone is known; <see langword="null"/> when it could not be computed, an encounter to take
    /// as unsafe (#1137: the 2D probability before 14.0.0), unless it carries
    /// <see cref="EncounterQualityFlags.BeyondSingleCovarianceMaximumDistance"/>, where it was not asked for.
    /// </summary>
    public double? ProbabilityOfCollision { get; }

    /// <summary>
    /// Gets the date when the two objects would most probably meet, which can be minutes away from the closest approach of
    /// the two mean orbits when they come slowly together or when the uncertainty bends with the orbit;
    /// <see langword="null"/> without a probability, or when no meeting is possible.
    /// </summary>
    public Time? MostProbableMeeting { get; internal init; }

    /// <summary>
    /// Gets the combined position covariance projected on the encounter plane at the closest approach, what a 2D
    /// probability takes (<see cref="CollisionProbability.Foster2D"/>), with the unknown covariance that makes it the
    /// greatest when one alone is known. It describes the encounter; <see cref="ProbabilityOfCollision"/> is not computed from
    /// it. A copy of the one the result holds, which the constructor copied too, so that a term set on the matrix given or
    /// returned does not reach it (#722).
    /// </summary>
    public Matrix ProjectedCovariance => _projectedCovariance.Copy();

    private readonly Matrix _projectedCovariance;

    /// <summary>
    /// Gets the radial 1-sigma value from the combined RTN covariance, in meters.
    /// </summary>
    public double RadialSigmaMeters { get; }

    /// <summary>
    /// Gets the in-track 1-sigma value from the combined RTN covariance, in meters.
    /// </summary>
    public double InTrackSigmaMeters { get; }

    /// <summary>
    /// Gets the cross-track 1-sigma value from the combined RTN covariance, in meters.
    /// </summary>
    public double CrossTrackSigmaMeters { get; }

    /// <summary>
    /// The probability (4 significant digits, "Pc n/a" without one), the combined radius and the RTN sigmas, in invariant
    /// culture, for instance "Pc 0.0002715, HBR 13 m, sigma R/T/N 94.3/360.6/67.1 m" (R17 of #668).
    /// </summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"Pc {FormatProbability(ProbabilityOfCollision)}, HBR {CombinedHardBodyRadiusMeters} m, sigma R/T/N {RadialSigmaMeters:F1}/{InTrackSigmaMeters:F1}/{CrossTrackSigmaMeters:F1} m");

    // A probability with 4 significant digits, "n/a" without one
    internal static string FormatProbability(double? probability) =>
        probability?.ToString("G4", CultureInfo.InvariantCulture) ?? "n/a";
}
