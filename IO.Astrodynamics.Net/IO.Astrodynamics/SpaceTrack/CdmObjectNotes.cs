// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// What a CDM says of one of its objects outside the fields of the standard, in the comments of its segment, and how good its
/// orbit is (<see cref="CdmNotes"/>).
/// </summary>
public sealed class CdmObjectNotes
{
    /// <summary>The share of the residuals in percent under which the observations are to be looked at
    /// (<see cref="SpaceTrack.TrackingIssues.FewResidualsAccepted"/>), of the NASA handbook.</summary>
    public const double MinimumResidualsAcceptedPercent = 80.0;

    private const double PayloadMaximumWeightedRms = 1.5;
    private const double RocketBodyMaximumWeightedRms = 2.0;
    private const double OtherMaximumWeightedRms = 5.0;

    // The radii the service uses when it knows none (NASA, volume 2)
    private static readonly double[] UsualRadii = [5.0, 3.0, 1.0];

    // An area is written with few digits: 78.5 m² for the disc of 5 m gives 4.9988 m
    private const double UsualRadiusRounding = 0.005;

    private readonly (double Error, Vector3 Position, Vector3 Velocity)? _atmosphere;

    internal CdmObjectNotes(CdmSegment segment, Time tca)
    {
        var data = segment.Data;
        Comments = Array.AsReadOnly(new[]
        {
            segment.Metadata?.Comments, data?.Comments, data?.OdParameters?.Comments, data?.AdditionalParameters?.Comments,
            data?.StateVector?.Comments, data?.CovarianceMatrix?.Comments
        }.SelectMany(comments => comments ?? []).ToArray());

        OperatorHardBodyRadiusMeters = CdmCommentReader.Radius(Comments, "Operator Hard Body Radius");
        ServiceRadiusMeters = CdmCommentReader.Radius(Comments, "Exclusion Volume Radius");
        CollisionAreaRadiusMeters = RadiusOf(data?.AdditionalParameters?.AreaPcSquareMeters);
        DensityForecastUncertainty = CdmCommentReader.Number(Comments, null, "DCP Density Forecast Uncertainty");
        DensitySensitivityPosition = CdmCommentReader.Vector(Comments, "m", "DCP Sensitivity Vector RTN Pos", "DCP Sensitivity Vector Position");
        DensitySensitivityVelocity = CdmCommentReader.Vector(Comments, "m/s", "DCP Sensitivity Vector RTN Vel", "DCP Sensitivity Vector Velocity");
        (_atmosphere, AtmosphereErrorRefusal) = ReadAtmosphere(data?.CovarianceMatrix?.StateCovarianceRtn);
        MaximumWeightedRms = segment.Metadata?.ObjectType switch
        {
            ObjectType.Payload => PayloadMaximumWeightedRms,
            ObjectType.RocketBody => RocketBodyMaximumWeightedRms,
            _ => OtherMaximumWeightedRms
        };
        LastObservationAge = tca - (data?.OdParameters?.TimeLastObservationEnd ?? data?.OdParameters?.TimeLastObservationStart);
        TrackingIssues = FindIssues(data?.OdParameters);
    }

    /// <summary>Every comment of the segment of the object, as written, in the order of the blocks of the standard.</summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>The radius in m that the operator of the object gave to the service, <c>Operator Hard Body Radius</c>; null when it
    /// is not given, or is 0.</summary>
    public double? OperatorHardBodyRadiusMeters { get; }

    /// <summary>The radius in m that the service used, <c>Exclusion Volume Radius</c>; null when it is not given, or is 0. An
    /// <c>HBR</c> is the radius of the two objects together (<see cref="CdmNotes.CombinedHardBodyRadiusMeters"/>).</summary>
    public double? ServiceRadiusMeters { get; }

    /// <summary>The radius of the object in m: that of its operator, otherwise that of the service, null without
    /// either.</summary>
    public double? HardBodyRadiusMeters => OperatorHardBodyRadiusMeters ?? ServiceRadiusMeters;

    /// <summary>Who gave <see cref="HardBodyRadiusMeters"/>; null when it is null.</summary>
    public RadiusSource? HardBodyRadiusSource => OperatorHardBodyRadiusMeters != null ? RadiusSource.Operator
        : ServiceRadiusMeters != null ? RadiusSource.Service : null;

    /// <summary>Whether <see cref="HardBodyRadiusMeters"/> is one of the values that the service gives to an object whose size it does
    /// not know (5, 3 or 1 m) rather than the size of this one; false for the radius of an operator.</summary>
    public bool IsUsualServiceRadius => HardBodyRadiusSource == RadiusSource.Service && UsualRadii.Contains(HardBodyRadiusMeters!.Value);

    /// <summary>The radius in m of the disc that has the area of the object, √(<c>AREA_PC</c>/π); null when the message gives no
    /// area, or 0, and when it gives back one of the values of <see cref="IsUsualServiceRadius"/>, within 5 mm.</summary>
    /// <remarks>
    /// <c>AREA_PC</c> is a field of the standard, the actual area of the object (CCSDS 508.0-B-1, annex E), where
    /// <see cref="HardBodyRadiusMeters"/> comes from the comments: the two need not agree, and an object longer than wide goes past
    /// the disc of its area. It is there for an object whose radius nobody gives.
    /// </remarks>
    public double? CollisionAreaRadiusMeters { get; }

    /// <summary>The relative uncertainty (one sigma) of the forecast density of the air on the orbit of the object,
    /// <c>DCP Density Forecast Uncertainty</c>; null when it is not given.</summary>
    /// <remarks>With the two sensitivities it gives the <see cref="OrbitalParameters.StateVector.AtmosphereError"/> of the states of the
    /// message (<see cref="Cdm.ToStateVector"/>), which the probabilities count once for the two objects.</remarks>
    public double? DensityForecastUncertainty { get; }

    /// <summary>The change of position at the encounter for a relative change of 1 of the density of the air, in m along the RTN axes
    /// of the object, <c>DCP Sensitivity Vector RTN Pos</c>; null when it is not given.</summary>
    public Vector3? DensitySensitivityPosition { get; }

    /// <summary>The change of velocity at the encounter for a relative change of 1 of the density of the air, in m/s along the RTN axes
    /// of the object, <c>DCP Sensitivity Vector RTN Vel</c>; null when it is not given.</summary>
    public Vector3? DensitySensitivityVelocity { get; }

    /// <summary>Why the states of the message are read without what it says of the density of the air
    /// (<see cref="Cdm.ToStateVector"/>): an incomplete or negative value, or a displacement larger than the covariance of the
    /// message; null when it is taken, and when the message says nothing of it.</summary>
    public string? AtmosphereErrorRefusal { get; }

    /// <summary>The limits that the observations of the object pass, by the fields of the CDM; a field it does not hold passes
    /// none.</summary>
    public TrackingIssues TrackingIssues { get; }

    /// <summary>The error of the density of the air of <paramref name="body"/> that the message gives for the state of the object; null
    /// when it gives none, or one that is refused (<see cref="AtmosphereErrorRefusal"/>).</summary>
    internal AtmosphereError? AtmosphereErrorOf(CelestialBody body) =>
        _atmosphere is var (error, position, velocity) ? new AtmosphereError(body, error, position, velocity) : null;

    // A density known exactly, or that moves nothing, is none whatever is left out
    private ((double, Vector3, Vector3)? Values, string? Refusal) ReadAtmosphere(in Matrix? covarianceRtn)
    {
        if (DensityForecastUncertainty is null && DensitySensitivityPosition is null && DensitySensitivityVelocity is null || covarianceRtn is not { } covariance)
        {
            return (null, null);
        }

        if (DensityForecastUncertainty == 0.0 || DensitySensitivityPosition == Vector3.Zero && DensitySensitivityVelocity == Vector3.Zero)
        {
            return ((0.0, Vector3.Zero, Vector3.Zero), null);
        }

        if (DensityForecastUncertainty is not { } error || DensitySensitivityPosition is not { } position || DensitySensitivityVelocity is not { } velocity)
        {
            return (null, "the message gives the uncertainty of the density of the air or its effect on the position or on the velocity, not the three");
        }

        var refusal = error < 0.0
            ? "the message gives a negative uncertainty of the density of the air"
            : AtmosphereError.RefusalFor(covariance, error, position, velocity);
        return refusal is null ? ((error, position, velocity), null) : (null, refusal);
    }

    private static double? RadiusOf(double? area)
    {
        if (area is not > 0.0)
        {
            return null;
        }

        double radius = System.Math.Sqrt(area.Value / System.Math.PI);
        return UsualRadii.Any(usual => System.Math.Abs(radius - usual) < UsualRadiusRounding) ? null : radius;
    }

    /// <summary>The weighted residual (<c>WEIGHTED_RMS</c>) above which the observations of the object are to be looked at
    /// (<see cref="SpaceTrack.TrackingIssues.HighWeightedRms"/>), of the NASA handbook: 1.5 for a payload, 2 for a rocket body, 5 for
    /// a debris or an object of another type or without one.</summary>
    public double MaximumWeightedRms { get; }

    /// <summary>The time from the last observation of the object to the encounter, by <c>TIME_LASTOB_END</c>, or
    /// <c>TIME_LASTOB_START</c> without it: what is compared with <c>ACTUAL_OD_SPAN</c>
    /// (<see cref="SpaceTrack.TrackingIssues.LastObservationTooOld"/>). Null when the CDM gives neither.</summary>
    public TimeSpan? LastObservationAge { get; }

    private TrackingIssues FindIssues(CdmOdParameters? observations)
    {
        var issues = TrackingIssues.None;
        if (observations == null)
        {
            return issues;
        }

        if (LastObservationAge?.TotalDays > observations.ActualOdSpanDays)
        {
            issues |= TrackingIssues.LastObservationTooOld;
        }

        if (observations.ResidualsAcceptedPercent < MinimumResidualsAcceptedPercent)
        {
            issues |= TrackingIssues.FewResidualsAccepted;
        }

        return observations.WeightedRms > MaximumWeightedRms ? issues | TrackingIssues.HighWeightedRms : issues;
    }
}
