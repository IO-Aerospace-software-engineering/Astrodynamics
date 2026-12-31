using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.ConformanceRunner.Comparison;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The <c>opm</c> category (spec.md section 18): the fields of an OPM read by the framework (<c>decode</c>), its state, its
/// covariance and its changes of velocity in ICRF (<c>to_inertial</c>), and the OPM the framework writes for a state and its
/// burns, read back (<c>export</c>).
/// </summary>
/// <remarks>
/// Each operation takes the text form (KVN) and the XML form of the message: the two give the same outputs to the bit, or
/// the case is an ERROR. <c>to_inertial</c> takes the state and the covariance of <see cref="Opm.ToStateVector"/> and the
/// burns of <see cref="Opm.GetManeuvers"/>, each turned by <see cref="OpmManeuver.DeltaVIn"/> on that state.
/// </remarks>
public class OpmSolver : ICategorySolver
{
    private const string Maneuvers = "maneuvers";
    private const string UserDefined = "user_defined";

    // The text form has 16 digits, the XML as many as a number needs to be read back
    private const double WrittenDigits = 1e-12;

    // m², m²/s and m²/s² in km², km²/s and km²/s²
    private const double SquareKm = 1e-6;

    public string Category => "opm";

    public Dictionary<string, object> Solve(CaseInput caseInput)
    {
        var inputs = InputParser.ParseOpmInputs(caseInput.Inputs);
        if (inputs.Operation == OpmInputs.Export)
        {
            var written = Written(inputs);
            return SolverOutput.SameOf("the KVN written", Exported(Opm.Parse(written.ToKvn())),
                "the XML written", Exported(Opm.Parse(written.ToXml())), WrittenDigits);
        }

        if (caseInput.Directory == null)
        {
            throw new InvalidOperationException("The runner gives no directory of the case, where its OPM lies.");
        }

        Dictionary<string, object> Outputs(string file)
        {
            var opm = Opm.Load(Path.Combine(caseInput.Directory, file));
            return inputs.Operation == OpmInputs.Decode ? Fields(opm) : Inertial(opm);
        }

        return SolverOutput.SameOf(inputs.OpmFile, Outputs(inputs.OpmFile), inputs.XmlFile, Outputs(inputs.XmlFile));
    }

    /// <summary>The fields of an OPM (spec.md section 18.1), its numbers and frames as the document gives them.</summary>
    internal static Dictionary<string, object> Fields(Opm opm)
    {
        var data = opm.Data;
        var state = data.StateVector;
        var outputs = new Dictionary<string, object>
        {
            ["creation_date"] = new Time(DateTime.SpecifyKind(opm.Header.CreationDate, DateTimeKind.Unspecified), TimeScale.UTC),
            ["originator"] = opm.Header.Originator,
            ["object_name"] = opm.ObjectName,
            ["object_id"] = opm.ObjectId,
            ["center_name"] = opm.Metadata.CenterName,
            ["ref_frame"] = opm.Metadata.ReferenceFrame,
            ["time_system"] = opm.Metadata.TimeSystem,
            ["epoch"] = opm.GetEpoch(),
            ["position_km"] = new[] { state.X, state.Y, state.Z },
            ["velocity_km_s"] = new[] { state.XDot, state.YDot, state.ZDot }
        };
        Optional(outputs, "message_id", opm.Header.MessageId);
        if (data.KeplerianElements is { } elements)
        {
            outputs["semi_major_axis_km"] = elements.SemiMajorAxis;
            outputs["eccentricity"] = elements.Eccentricity;
            outputs["inclination_deg"] = elements.Inclination;
            outputs["raan_deg"] = elements.RightAscensionOfAscendingNode;
            outputs["argp_deg"] = elements.ArgumentOfPericenter;
            Optional(outputs, "true_anomaly_deg", elements.TrueAnomaly);
            Optional(outputs, "mean_anomaly_deg", elements.MeanAnomaly);
            outputs["gm_km3_s2"] = elements.GravitationalParameter;
        }

        Optional(outputs, "mass_kg", data.Mass);
        Optional(outputs, "solar_rad_area_m2", data.SolarRadiationPressureArea);
        Optional(outputs, "solar_rad_coeff", data.SolarRadiationCoefficient);
        Optional(outputs, "drag_area_m2", data.DragArea);
        Optional(outputs, "drag_coeff", data.DragCoefficient);
        if (data.Covariance is { } covariance)
        {
            outputs["covariance_ref_frame"] = covariance.ReferenceFrame ?? opm.Metadata.ReferenceFrame;
            outputs["covariance"] = LowerTriangle.Of(covariance.ToMatrix());
        }

        if (data.HasManeuvers)
        {
            AddManeuvers(outputs, opm, (_, written) => [written.ManDv1, written.ManDv2, written.ManDv3]);
        }

        if (data.HasUserDefinedParameters)
        {
            var parameters = data.UserDefinedParameters.Parameters.ToList();
            outputs[UserDefined] = parameters.Count;
            for (int k = 0; k < parameters.Count; k++)
            {
                outputs[OutputComparer.IndexedOutput(UserDefined, k, "name")] = parameters[k].Key;
                outputs[OutputComparer.IndexedOutput(UserDefined, k, "value")] = parameters[k].Value;
            }
        }

        return outputs;
    }

    // The state, the covariance and the changes of velocity in ICRF (spec.md section 18.2)
    private static Dictionary<string, object> Inertial(Opm opm)
    {
        var state = InertialState(opm);
        var outputs = new Dictionary<string, object>
        {
            ["position_km"] = Km(state.Position),
            ["velocity_km_s"] = Km(state.Velocity),
            ["covariance"] = LowerTriangle.Of(state.Covariance!.Value, SquareKm)
        };
        var maneuvers = opm.GetManeuvers();
        outputs[Maneuvers] = maneuvers.Count;
        for (int k = 0; k < maneuvers.Count; k++)
        {
            outputs[OutputComparer.IndexedOutput(Maneuvers, k, "delta_v_km_s")] = Km(maneuvers[k].DeltaVIn(state));
        }

        return outputs;
    }

    // The message of the state, the covariance, the spacecraft and the burns of an export (spec.md section 18.3)
    private static Opm Written(OpmInputs inputs)
    {
        var epoch = EpochParser.Parse(inputs.Epoch).ToUtc();
        var state = new StateVector(Metres(inputs.Orbit.PositionKm), Metres(inputs.Orbit.VelocityKmS), PlanetsAndMoons.EarthBody, epoch, Frames.Frame.ICRF);
        // The covariance of the inputs in km and km/s, the framework's in m and m/s
        var covariance = LowerTriangle.ToMatrix(inputs.CovarianceRtn, UnitConversion.KmToM(UnitConversion.KmToM(1.0)));
        var burns = inputs.Maneuvers.ConvertAll(m => new OpmManeuverParameters(EpochParser.Parse(m.Ignition).ToUtc().DateTime, m.DurationS, m.DeltaMassKg,
            m.ReferenceFrame, m.DeltaVKmS[0], m.DeltaVKmS[1], m.DeltaVKmS[2]));
        var spacecraft = inputs.Spacecraft;
        return new Opm(CcsdsHeader.Create("IO.Astrodynamics.ConformanceRunner"), OpmMetadata.CreateDefault("CONFORMANCE", "2026-001A"),
            new OpmData(OpmStateVector.FromStateVector(state), mass: spacecraft.MassKg, solarRadiationPressureArea: spacecraft.SectionalAreaM2,
                solarRadiationCoefficient: spacecraft.RadiationPressureCoefficient, dragArea: spacecraft.SectionalAreaM2,
                dragCoefficient: spacecraft.DragCoefficient, covariance: CovarianceMatrix.FromMatrixWithUnitConversion(covariance, "RTN"), maneuvers: burns));
    }

    // The outputs of a document written for a state and its burns, read back
    private static Dictionary<string, object> Exported(Opm opm)
    {
        var state = InertialState(opm);
        var outputs = new Dictionary<string, object>
        {
            ["epoch"] = opm.GetEpoch(),
            ["position_km"] = Km(state.Position),
            ["velocity_km_s"] = Km(state.Velocity),
            ["covariance_rtn"] = LowerTriangle.Of(state.RotateCovarianceToRtn(state.Covariance!.Value), SquareKm),
            ["mass_kg"] = opm.Data.Mass
        };
        AddManeuvers(outputs, opm, (read, _) => Km(read.DeltaV));
        return outputs;
    }

    private static void AddManeuvers(Dictionary<string, object> outputs, Opm opm, Func<OpmManeuver, OpmManeuverParameters, double[]> deltaV)
    {
        var read = opm.GetManeuvers();
        outputs[Maneuvers] = read.Count;
        for (int k = 0; k < read.Count; k++)
        {
            string Name(string field) => OutputComparer.IndexedOutput(Maneuvers, k, field);
            var written = opm.Data.Maneuvers[k];
            outputs[Name("ignition")] = read[k].Ignition;
            outputs[Name("duration_s")] = written.ManDurationSeconds;
            outputs[Name("delta_mass_kg")] = written.ManDeltaMass;
            outputs[Name("ref_frame")] = written.ManRefFrame;
            outputs[Name("delta_v_km_s")] = deltaV(read[k], written);
        }
    }

    private static StateVector InertialState(Opm opm)
    {
        var state = opm.ToStateVector();
        return state.Frame == Frames.Frame.ICRF
            ? state
            : throw new InvalidOperationException($"The framework gives the state of the OPM in {state.Frame}, not in ICRF.");
    }

    private static void Optional(Dictionary<string, object> outputs, string name, object value)
    {
        if (value != null)
        {
            outputs[name] = value;
        }
    }

    private static Vector3 Metres(double[] km) => new(UnitConversion.KmToM(km[0]), UnitConversion.KmToM(km[1]), UnitConversion.KmToM(km[2]));

    private static double[] Km(Vector3 vector) =>
        [UnitConversion.MToKm(vector.X), UnitConversion.MToKm(vector.Y), UnitConversion.MToKm(vector.Z)];
}
