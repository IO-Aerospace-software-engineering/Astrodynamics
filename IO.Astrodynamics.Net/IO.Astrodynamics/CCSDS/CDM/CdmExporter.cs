// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;

namespace IO.Astrodynamics.Ccsds;

internal static class CdmExporter
{
    public static Cdm Export(EncounterCase encounterCase, CdmExportOptions? options)
    {
        ArgumentNullException.ThrowIfNull(encounterCase);
        options ??= CdmExportOptions.Default;

        if (encounterCase.ProtectedState == null || encounterCase.SecondaryState == null)
        {
            throw new InvalidOperationException(
                "EncounterCase does not retain participant TCA states. Re-run conjunction assessment with the current version before exporting to CDM.");
        }

        // The covariance the analysis used, with its source; for a case built by hand, the same resolution as the analysis
        // without propagation: covariance at TCA, otherwise the initial-state covariance held fixed in RTN.
        var protectedCovariance = encounterCase.ProtectedCovariance ??
                                  EncounterCovariance.Resolve(encounterCase.ProtectedSpacecraft, encounterCase.ProtectedState);
        var secondaryCovariance = encounterCase.SecondaryCovariance ??
                                  EncounterCovariance.Resolve(encounterCase.SecondaryObject, encounterCase.SecondaryState);

        if (protectedCovariance.CovarianceInertial == null)
        {
            throw new InvalidOperationException(
                "Protected object covariance is required to export a standards-compliant CDM.");
        }

        if (secondaryCovariance.CovarianceInertial == null)
        {
            throw new InvalidOperationException(
                "Secondary object covariance is required to export a standards-compliant CDM.");
        }

        // The maximum Pc of a single covariance (Frisbee) has no value in the SANA registry cdm_cpm, and a CDM carries both
        // covariances: refused, as an encounter with one covariance is above (#618 with #342, decided by S. Guillet,
        // 2026-11-17; before, a case built with the flag and both covariances was written FOSTER-2D-MAX-PC)
        if (encounterCase.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.SingleCovarianceMaximumPcUsed))
        {
            throw new InvalidOperationException(
                "The collision probability of the encounter is the maximum probability of a single covariance " +
                "(EncounterQualityFlags.SingleCovarianceMaximumPcUsed), which a CDM cannot carry: it holds both covariances, and the " +
                "SANA registry of COLLISION_PROBABILITY_METHOD holds no value for that method.");
        }

        if (encounterCase.EncounterState.QualityFlags.HasFlag(EncounterQualityFlags.StaleCovarianceUsed) && !options.AllowStaleCovariance)
        {
            throw new InvalidOperationException(
                $"The encounter used a stale covariance (protected: {FormatAge(protectedCovariance.Age)}, secondary: " +
                $"{FormatAge(secondaryCovariance.Age)} from TCA, held fixed in RTN, not propagated). " +
                "Set CdmExportOptions.AllowStaleCovariance to export it anyway.");
        }

        var protectedMetadata = MergeMetadata(
            InferMetadata(
                encounterCase,
                CdmObjectRole.Object1,
                encounterCase.ProtectedSpacecraft,
                encounterCase.ProtectedState,
                protectedCovariance),
            options.ProtectedParticipantMetadata);

        var secondaryMetadata = MergeMetadata(
            InferMetadata(
                encounterCase,
                CdmObjectRole.Object2,
                encounterCase.SecondaryObject,
                encounterCase.SecondaryState,
                secondaryCovariance),
            options.SecondaryParticipantMetadata);

        var protectedRadius = encounterCase.ProtectedSpacecraft.HardBodyRadius;
        var secondaryRadius = System.Math.Max(
            encounterCase.CollisionRisk.CombinedHardBodyRadiusMeters - protectedRadius,
            0.0);

        var segments = new[]
        {
            BuildSegment(
                protectedMetadata,
                encounterCase.ProtectedSpacecraft,
                encounterCase.ProtectedState,
                RotateCovarianceToRtn(protectedCovariance.CovarianceInertial!.Value, encounterCase.ProtectedState),
                protectedRadius,
                protectedCovariance,
                options.ProtectedStateSource),
            BuildSegment(
                secondaryMetadata,
                encounterCase.SecondaryObject,
                encounterCase.SecondaryState,
                RotateCovarianceToRtn(secondaryCovariance.CovarianceInertial!.Value, encounterCase.SecondaryState),
                secondaryRadius,
                secondaryCovariance,
                options.SecondaryStateSource)
        };

        var header = new CdmHeader
        {
            CreationDateUtc = CcsdsDates.ToUtc(options.CreationDateUtc ?? DateTime.UtcNow),
            Originator = options.Originator,
            MessageFor = options.MessageFor ?? protectedMetadata.ObjectName,
            MessageId = string.IsNullOrWhiteSpace(options.MessageId)
                ? CreateMessageId(encounterCase)
                : options.MessageId
        };

        return new Cdm(
            header,
            BuildRelativeMetadataData(encounterCase, options),
            segments);
    }

    private static CdmRelativeMetadataData BuildRelativeMetadataData(EncounterCase encounterCase, CdmExportOptions options)
    {
        var comments = new List<string>();
        if (encounterCase.EncounterState.QualityFlags != EncounterQualityFlags.None)
        {
            comments.Add($"Encounter quality flags: {encounterCase.EncounterState.QualityFlags}.");
        }

        double? probability = encounterCase.CollisionRisk.ProbabilityOfCollision;
        if (probability.HasValue)
        {
            comments.Add(ExpectedCollisionsComment);
            if (encounterCase.EncounterState.CommonAtmosphereError == CommonAtmosphereError.Counted)
            {
                comments.Add(CommonAtmosphereComment);
            }
        }

        return new CdmRelativeMetadataData
        {
            Comments = comments,
            TcaDate = CcsdsDate.FromInstant(encounterCase.EncounterState.Epoch),
            MissDistanceMeters = encounterCase.EncounterState.MissDistanceMeters,
            RelativeSpeedMetersPerSecond = encounterCase.EncounterState.RelativeState.RelativeVelocityInertial.Magnitude(),
            RelativeStateVector = options.IncludeRelativeStateVector
                ? new CdmRelativeStateVector
                {
                    RelativePositionRtnMeters = encounterCase.EncounterState.RelativeState.RelativePositionRtn,
                    RelativeVelocityRtnMetersPerSecond = encounterCase.EncounterState.RelativeState.RelativeVelocityRtn
                }
                : null,
            StartScreenPeriodDate = options.IncludeScreeningWindow
                ? CcsdsDate.FromInstant(encounterCase.ScreeningWindow.StartDate)
                : null,
            StopScreenPeriodDate = options.IncludeScreeningWindow
                ? CcsdsDate.FromInstant(encounterCase.ScreeningWindow.EndDate)
                : null,
            CollisionProbability = probability,
            CollisionProbabilityMethod = probability.HasValue ? options.CollisionProbabilityMethod : null
        };
    }

    private static CdmSegment BuildSegment(
        CdmParticipantMetadata metadata,
        ILocalizable source,
        StateVector state,
        Matrix covarianceRtn,
        double hardBodyRadiusMeters,
        EncounterCovariance covariance,
        CdmStateSource? stateSource)
    {
        var dataComments = new List<string>();
        if (covariance.FromInitialState)
        {
            dataComments.Add($"Covariance taken from the participant's initial state, {FormatAge(covariance.Age)} from TCA, " +
                             "held fixed in the RTN frame (not propagated).");
        }

        var covarianceMatrix = CdmCovarianceMatrix.FromRtnCovariance(covarianceRtn);
        if (covariance.Source == CovarianceSource.Propagated && covariance.Solution != null)
        {
            dataComments.AddRange(PropagatedCovarianceComments(covariance));
            covarianceMatrix = WithConsiderParameters(covarianceMatrix, source, state, covariance.Solution);
        }

        if (stateSource != null)
        {
            dataComments.AddRange(stateSource.Comments);
        }

        return new CdmSegment
        {
            Metadata = metadata,
            Data = new CdmData
            {
                Comments = dataComments,
                OdParameters = stateSource?.Copied,
                AdditionalParameters = BuildAdditionalParameters(source, hardBodyRadiusMeters, state.Epoch, covariance),
                StateVector = new CdmStateVector
                {
                    Comments = AtmosphereComments(covariance.Atmosphere, state).ToArray(),
                    PositionMeters = state.Position,
                    VelocityMetersPerSecond = state.Velocity
                },
                CovarianceMatrix = covarianceMatrix
            }
        };
    }

    // The error of the density of the air of the object, in the words of the service of space-track.org, which Cdm.ToStateVector reads:
    // they name no body, so that of another body than the centre of the message is not written
    private static IEnumerable<string> AtmosphereComments(AtmosphereError? error, StateVector state)
    {
        if (error == null || error.Body.NaifId != state.Observer.NaifId)
        {
            yield break;
        }

        yield return $"DCP Density Forecast Uncertainty = {CcsdsValues.Format(error.RelativeDensityError)}";
        yield return $"DCP Sensitivity Vector RTN Pos = {Format(error.PositionSensitivityRtn)} [m]";
        yield return $"DCP Sensitivity Vector RTN Vel = {Format(error.VelocitySensitivityRtn)} [m/sec]";

        static string Format(in Vector3 vector) =>
            $"{CcsdsValues.Format(vector.X)} {CcsdsValues.Format(vector.Y)} {CcsdsValues.Format(vector.Z)}";
    }

    // The source of a propagated covariance, its process noise and its non-linearity index, in the comments of the data
    private static IEnumerable<string> PropagatedCovarianceComments(EncounterCovariance covariance)
    {
        var options = covariance.Solution!.CovariancePropagation;
        yield return "Covariance propagated to TCA by the variational equations of the RK7(8) propagation of the " +
                     "participant, from the covariance of its initial state (IO.Astrodynamics).";
        yield return options?.ProcessNoise is { } noise
            ? string.Create(CultureInfo.InvariantCulture,
                $"Process noise applied: RTN white acceleration noise q_R = {noise.Radial:E3}, q_T = {noise.Transverse:E3}, " +
                $"q_N = {noise.Normal:E3} m**2/s**3.")
            : "No process noise applied: linear propagation of the initial covariance only, which is often optimistic.";
        if (options?.ConsiderParameters is { } consider)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"Consider parameters: Cd sigma {FormatSigma(consider.DragCoefficientSigma)}, Cr sigma " +
                $"{FormatSigma(consider.ReflectivityCoefficientSigma)}{(consider.RelativeDensitySigma is { } density ? $", relative density of the air sigma {FormatSigma(density)}" : "")}.");
        }

        if (covariance.NonlinearityIndex is { } index)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"Non-linearity index of the propagation (Junkins and Singla, 2004): {index:E3}.");
        }
    }

    private static string FormatSigma(double? sigma) =>
        sigma.HasValue ? sigma.Value.ToString("G6", CultureInfo.InvariantCulture) : "none";

    /// <summary>
    /// The rows CDRG and CSRP of the CDM covariance from the extended covariance at TCA (C4; CCSDS 508.0-B-1, §3.5 and
    /// annex: the parameters are Cd·A/m and Cr·A/m). The cross terms cov(x, C) of the state and of a coefficient are
    /// rotated to RTN as the state block, a pure rotation (CDM convention), and scaled by A/m; the variance of a
    /// coefficient by (A/m)². A is the area of the coefficient, <see cref="Spacecraft.SectionalArea"/> for Cd and
    /// <see cref="Spacecraft.SolarRadiationArea"/> for Cr, m the total mass at TCA. Cd and Cr are independent consider
    /// parameters, so CSRP_DRG is zero when both are.
    /// </summary>
    private static CdmCovarianceMatrix WithConsiderParameters(CdmCovarianceMatrix matrix, ILocalizable source,
        StateVector encounterState, PropagationSolution solution)
    {
        var tca = encounterState.Epoch;
        var parameters = solution.ExtendedCovarianceParameters;
        if (parameters.Count == 0 || source is not Spacecraft spacecraft || solution.ContextAt(tca) is not { } context ||
            !(context.TotalMass > 0.0))
        {
            return matrix;
        }

        // The cross terms in the frame of the propagation, rotated to the RTN frame of the state block: that of the
        // encounter state when it is in the same frame, otherwise that of the propagated state (the RTN axes do not depend
        // on the inertial frame)
        var extended = solution.GetExtendedCovariance(tca);
        var state = encounterState.Frame == solution.Frame ? encounterState : solution.GetStateVector(tca);
        var areasOverMass = parameters.Select(parameter =>
            (parameter == ForceParameter.ReflectivityCoefficient ? spacecraft.SolarRadiationArea : spacecraft.SectionalArea) / context.TotalMass).ToArray();

        // Row 6 + c: cov(x, C_c), rotated to RTN, times A/m; the variances and covariances of the parameters times the A/m of each
        (double[] Row, double[] Parameters) RowOf(int c)
        {
            int k = 6 + c;
            var position = state.ToRtn(new Vector3(extended.Get(k, 0), extended.Get(k, 1), extended.Get(k, 2)));
            var velocity = state.ToRtn(new Vector3(extended.Get(k, 3), extended.Get(k, 4), extended.Get(k, 5)));
            var row = new[] { position.X, position.Y, position.Z, velocity.X, velocity.Y, velocity.Z }
                .Select(value => value * areasOverMass[c]).ToArray();
            var block = Enumerable.Range(0, parameters.Count)
                .Select(j => extended.Get(k, 6 + j) * areasOverMass[c] * areasOverMass[j]).ToArray();
            return (row, block);
        }

        int drag = IndexOf(parameters, ForceParameter.DragCoefficient);
        int reflectivity = IndexOf(parameters, ForceParameter.ReflectivityCoefficient);
        if (drag >= 0)
        {
            var (row, block) = RowOf(drag);
            matrix = matrix with
            {
                CdrgR = row[0], CdrgT = row[1], CdrgN = row[2], CdrgRdot = row[3], CdrgTdot = row[4], CdrgNdot = row[5],
                CdrgDrg = block[drag]
            };
        }

        if (reflectivity >= 0)
        {
            var (row, block) = RowOf(reflectivity);
            matrix = matrix with
            {
                CsrpR = row[0], CsrpT = row[1], CsrpN = row[2], CsrpRdot = row[3], CsrpTdot = row[4], CsrpNdot = row[5],
                CsrpDrg = drag >= 0 ? block[drag] : null,
                CsrpSrp = block[reflectivity]
            };
        }

        return matrix;
    }

    private static int IndexOf(IReadOnlyList<ForceParameter> parameters, ForceParameter parameter)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            if (parameters[i] == parameter)
                return i;
        }

        return -1;
    }

    private static CdmAdditionalParameters? BuildAdditionalParameters(ILocalizable source, double hardBodyRadiusMeters, in TimeSystem.Time tca,
        EncounterCovariance covariance)
    {
        double? mass = source.Mass > 0.0 ? source.Mass : null;
        double? areaPc = hardBodyRadiusMeters > 0.0 ? System.Math.PI * hardBodyRadiusMeters * hardBodyRadiusMeters : null;

        if (source is Spacecraft spacecraft)
        {
            var totalMass = MassAt(spacecraft, tca, covariance);
            return new CdmAdditionalParameters
            {
                MassKilograms = totalMass > 0.0 ? totalMass : mass,
                AreaPcSquareMeters = areaPc,
                AreaDragSquareMeters = spacecraft.SectionalArea,
                AreaSrpSquareMeters = spacecraft.SolarRadiationArea,
                CdAreaOverMass = totalMass > 0.0 ? spacecraft.DragCoefficient * spacecraft.SectionalArea / totalMass : null,
                CrAreaOverMass = totalMass > 0.0 ? spacecraft.SolarRadiationCoefficient * spacecraft.SolarRadiationArea / totalMass : null
            };
        }

        if (mass.HasValue || areaPc.HasValue)
        {
            return new CdmAdditionalParameters
            {
                MassKilograms = mass,
                AreaPcSquareMeters = areaPc
            };
        }

        return null;
    }

    /// <summary>
    /// The total mass of a participant at TCA, that of the consider terms (<see cref="WithConsiderParameters"/>): the mass in
    /// the segment of its propagation that holds TCA, after a burn at that epoch. The propagation is that of its covariance
    /// when it was propagated, the last one of the spacecraft otherwise. Without a propagation that covers TCA (the two-body
    /// orbit, a TLE), <see cref="Spacecraft.GetTotalMass"/>, which after a run is the mass left by every burn of the plan,
    /// those after TCA included (#1100: written until 13.3.0).
    /// </summary>
    private static double MassAt(Spacecraft spacecraft, in TimeSystem.Time tca, EncounterCovariance covariance)
    {
        var propagation = covariance.Propagation ?? covariance.Solution ?? spacecraft.LastPropagation;
        return propagation != null && propagation.Covers(tca, PropagationSolution.EpochTick) && propagation.ContextAt(tca) is { } context
            ? context.TotalMass
            : spacecraft.GetTotalMass();
    }

    private static CdmParticipantMetadata InferMetadata(
        EncounterCase encounterCase,
        CdmObjectRole role,
        ILocalizable source,
        StateVector state,
        EncounterCovariance covariance)
    {
        var comments = new List<string>();
        if (covariance.FromInitialState)
        {
            comments.Add($"Participant covariance at TCA was unavailable; the initial state covariance, {FormatAge(covariance.Age)} " +
                         "from TCA, was exported instead.");
        }

        if (source.IsSpiceBacked)
        {
            comments.Add("Participant ephemeris is backed by SPICE.");
        }

        // The force model the propagation of a propagated covariance actually used (E5)
        var forceModel = covariance.Source == CovarianceSource.Propagated && covariance.Solution?.Dynamics is { } dynamics
            ? CdmForceModel.From(dynamics)
            : null;

        // Object 1, the protected spacecraft whose avoidance the library computes: always YES, its post-maneuver trial
        // without engines included (decision 109 of #668, decided by S. Guillet, 2026-11-26; YES from the default
        // ManeuverConstraints of its profile before 11.0.0); ProtectedParticipantMetadata overrides it.
        // Object 2: YES for a spacecraft with an engine; otherwise N/A, "not available" or "not applicable" (CCSDS 508.0-B-1
        // Cor. 2, 1.4.3.1, which the MANEUVERABLE row of Table 3-3 refers to): the library knows the model of the object,
        // not its maneuver capacity (#683: YES for any spacecraft). An engine counts whatever its tank holds, an empty tank
        // (lot L5b, R10) included: the letter of #683's rule; SecondaryParticipantMetadata overrides it
        var maneuverable = role == CdmObjectRole.Object1
            ? CdmManeuverable.Yes
            : source is Spacecraft { Engines.Count: > 0 }
                ? CdmManeuverable.Yes
                : CdmManeuverable.NotApplicable;

        return new CdmParticipantMetadata
        {
            Comments = comments,
            Object = role,
            ObjectDesignator = InferObjectDesignator(source),
            CatalogName = source is TrackedObject { NoradCatalogId: not null } ? "SATCAT" : "NAIF",
            ObjectName = source.Name,
            InternationalDesignator = InferInternationalDesignator(source),
            ObjectType = InferObjectType(source),
            EphemerisName = source.IsSpiceBacked ? "SPICE" : "IO.Astrodynamics",
            CovarianceMethod = CdmCovarianceMethod.Calculated,
            Maneuverable = maneuverable,
            OrbitCenter = state.Observer.Name,
            ReferenceFrame = MapReferenceFrame(state.Frame),
            GravityModel = forceModel?.GravityModel,
            AtmosphericModel = forceModel?.AtmosphericModel,
            NBodyPerturbations = forceModel?.NBodyPerturbations,
            // Whether solar radiation pressure was used for the OD (CCSDS 508.0-B-1 Cor. 2, Table 3-3), as the other
            // force-model keywords: YES or NO from the forces of the propagation of a covariance this library propagated,
            // omitted otherwise (YES from a reflectivity coefficient above 0, a capability, before)
            SolarRadPressure = forceModel?.SolarRadiationPressure,
            // Whether solid Earth and ocean tides were used for the OD: YES with the tides of the gravity model of the Earth
            EarthTides = forceModel?.EarthTides,
            // Whether in-track thrust modeling was used for the OD (CCSDS 508.0-B-1 Cor. 2, Table 3-3), not the capability
            // MANEUVERABLE states: NO for a covariance this library propagated, whose force model holds no thrust; omitted
            // otherwise, the library running no OD (#684, decided by S. Guillet, 2026-11-13: YES for a spacecraft with an
            // engine before)
            IntrackThrust = forceModel?.IntrackThrust
        };
    }

    // A catalogue object (TrackedObject, R19 of #668) is written under its NORAD number in the SATCAT, its international
    // designator in the form YYYY-NNNP or UNKNOWN and its own object type; without a NORAD number, under its NAIF
    // identifier in the NAIF catalogue, as any other object
    private static string InferObjectDesignator(ILocalizable source)
    {
        return source is TrackedObject { NoradCatalogId: { } norad }
            ? norad.ToString(CultureInfo.InvariantCulture)
            : System.Math.Abs(source.NaifId).ToString(CultureInfo.InvariantCulture);
    }

    private static string InferInternationalDesignator(ILocalizable source)
    {
        if (source is TrackedObject tracked)
        {
            return string.IsNullOrWhiteSpace(tracked.CosparId) ? OmmMetadata.UnknownObjectId : tracked.CosparId;
        }

        if (source is Spacecraft spacecraft && !string.IsNullOrWhiteSpace(spacecraft.CosparId))
        {
            return spacecraft.CosparId;
        }

        return System.Math.Abs(source.NaifId).ToString(CultureInfo.InvariantCulture);
    }

    private static ObjectType InferObjectType(ILocalizable source)
    {
        return source switch
        {
            Spacecraft => ObjectType.Payload,
            TrackedObject tracked => tracked.ObjectType,
            _ => ObjectType.Other
        };
    }

    private static CdmParticipantMetadata MergeMetadata(
        CdmParticipantMetadata defaults,
        CdmParticipantMetadata? overrides)
    {
        if (overrides == null)
        {
            return defaults;
        }

        return defaults with
        {
            Comments = overrides.Comments.Count > 0 ? overrides.Comments : defaults.Comments,
            ObjectDesignator = overrides.ObjectDesignator ?? defaults.ObjectDesignator,
            CatalogName = overrides.CatalogName ?? defaults.CatalogName,
            ObjectName = overrides.ObjectName ?? defaults.ObjectName,
            InternationalDesignator = overrides.InternationalDesignator ?? defaults.InternationalDesignator,
            ObjectType = overrides.ObjectType ?? defaults.ObjectType,
            OperatorContactPosition = overrides.OperatorContactPosition ?? defaults.OperatorContactPosition,
            OperatorOrganization = overrides.OperatorOrganization ?? defaults.OperatorOrganization,
            OperatorPhone = overrides.OperatorPhone ?? defaults.OperatorPhone,
            OperatorEmail = overrides.OperatorEmail ?? defaults.OperatorEmail,
            EphemerisName = overrides.EphemerisName ?? defaults.EphemerisName,
            CovarianceMethod = overrides.CovarianceMethod ?? defaults.CovarianceMethod,
            Maneuverable = overrides.Maneuverable ?? defaults.Maneuverable,
            OrbitCenter = overrides.OrbitCenter ?? defaults.OrbitCenter,
            ReferenceFrame = overrides.ReferenceFrame ?? defaults.ReferenceFrame,
            GravityModel = overrides.GravityModel ?? defaults.GravityModel,
            AtmosphericModel = overrides.AtmosphericModel ?? defaults.AtmosphericModel,
            NBodyPerturbations = overrides.NBodyPerturbations ?? defaults.NBodyPerturbations,
            SolarRadPressure = overrides.SolarRadPressure ?? defaults.SolarRadPressure,
            EarthTides = overrides.EarthTides ?? defaults.EarthTides,
            IntrackThrust = overrides.IntrackThrust ?? defaults.IntrackThrust
        };
    }

    // The probability the analysis computes, in words: COLLISION_PROBABILITY_METHOD is optional and its values are those of
    // the SANA registry cdm_cpm (CCSDS 508.0-B-1 Cor. 2, annex E, E1), none of which names this quantity (confirmed by
    // S. Guillet, 2027-01-01; the nearest, COPPOLA-2012, does not take the uncertainty in orbital elements). Before #1137,
    // the 2D probability of Foster and Estes, FOSTER-1992 (decided by S. Guillet, 2027-01-01)
    internal const string ExpectedCollisionsComment =
        "COLLISION_PROBABILITY is the expected number of collisions over the encounter (D. T. Hall, Expected Collision Rates for " +
        "Tracked Satellites, 2021), not a 2D probability.";

    // Written beside the probability when the error that the two objects share is counted once: the covariances of the message alone
    // give another number
    internal const string CommonAtmosphereComment =
        "COLLISION_PROBABILITY counts once the error of the density of the air that both objects share (DCP comments of each object).";

    private static string CreateMessageId(EncounterCase encounterCase)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"CDM-{System.Math.Abs(encounterCase.ProtectedSpacecraft.NaifId)}-{System.Math.Abs(encounterCase.SecondaryObject.NaifId)}-{encounterCase.EncounterState.Epoch.ToUtc().DateTime:yyyyMMddHHmmssfff}");
    }

    private static string FormatAge(TimeSpan? age)
    {
        return age.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{age.Value.TotalSeconds:F1} s")
            : "no covariance";
    }

    /// <summary>
    /// Maps the frame of a participant state onto a CDM REF_FRAME. The axes of the ICRF are labelled GCRF, the
    /// CDM's name for them; no frame bias is involved. A frame named EME2000 keeps its label. The ITRS
    /// (an <see cref="ItrsFrame"/>, #994) is labelled ITRF, the CDM's only terrestrial value, which
    /// <see cref="Cdm.ToStateVector"/> reads back as the Earth's body-fixed frame of the process.
    /// </summary>
    internal static CdmReferenceFrame MapReferenceFrame(Frame frame)
    {
        if (frame is ItrsFrame)
        {
            return CdmReferenceFrame.Itrf;
        }

        var frameName = frame.Name;
        return frameName.ToUpperInvariant() switch
        {
            "ICRF" => CdmReferenceFrame.Gcrf,
            "EME2000" => CdmReferenceFrame.Eme2000,
            "ITRF" => CdmReferenceFrame.Itrf,
            "ITRF93" => CdmReferenceFrame.Itrf,
            _ => throw new InvalidOperationException(
                $"CDM export only supports ICRF/GCRF/EME2000/ITRF participant states. Encounter state frame '{frameName}' is not supported.")
        };
    }

    private static Matrix RotateCovarianceToRtn(Matrix covarianceIcrf, StateVector referenceState)
    {
        return referenceState.RotateCovarianceToRtn(covarianceIcrf);
    }
}
