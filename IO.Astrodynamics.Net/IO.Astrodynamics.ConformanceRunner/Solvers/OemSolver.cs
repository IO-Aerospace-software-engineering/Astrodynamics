using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.ConformanceRunner.Comparison;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The <c>oem</c> category (spec.md section 17): the fields of an OEM read by the framework (<c>decode</c>), the states it
/// gives at samples (<c>interpolate</c>), and the OEM the framework writes for a propagation, read back
/// (<c>export</c>).
/// </summary>
/// <remarks>
/// <para>
/// <c>decode</c> and <c>interpolate</c> read the text form (KVN) and the XML form next to <c>inputs.yaml</c> with
/// <see cref="Oem.Load"/>, which checks the schema and the content: the two give the same outputs to the bit, or the case is
/// an ERROR. The states of <c>interpolate</c> are those of <see cref="Oem.GetStateVector"/>, which the framework gives in
/// ICRF.
/// </para>
/// <para>
/// <c>export</c> propagates the case as <see cref="PropagatorSolver"/>, or as <see cref="ManeuverSolver"/> with a chain of
/// maneuvers, writes the document by <c>Spacecraft.ToOem</c>, reads it back in its two forms, and takes every output from the
/// document: the states at the samples from its interpolation, a burn from the last state of a block and the first state of
/// the next one, a covariance from the state of its date.
/// </para>
/// </remarks>
public class OemSolver : ICategorySolver
{
    private const string Blocks = "blocks";
    private const string States = "states";
    private const string Covariances = "covariances";
    private const string Samples = "samples";
    private const string Trajectory = "trajectory";

    // The date of a covariance of a document is that of its sample within 1 µs
    private const double SameEpochSeconds = 1e-6;

    // The text form has 16 digits, the XML as many as a number needs to be read back: the outputs of the two differ by the
    // rounding of a state, 1e-16 of it, that the interpolation carries
    private const double WrittenDigits = 1e-12;

    private readonly string _conformanceTestsPath;
    private readonly string _dataPath;

    /// <param name="conformanceTestsPath">The root of the suite, whose <c>data/</c> holds the kernels of the cases.</param>
    /// <param name="dataPath">The directory of the field files; the suite's <c>data/</c> when null.</param>
    public OemSolver(string conformanceTestsPath, string dataPath = null)
    {
        _conformanceTestsPath = conformanceTestsPath;
        _dataPath = dataPath ?? Path.Combine(conformanceTestsPath, "data");
    }

    public string Category => "oem";

    public Dictionary<string, object> Solve(CaseInput caseInput)
    {
        var inputs = InputParser.ParseOemInputs(caseInput.Inputs);
        if (inputs.Operation == OemInputs.Export)
        {
            return Export(caseInput, inputs);
        }

        if (caseInput.Directory == null)
        {
            throw new InvalidOperationException("The runner gives no directory of the case, where its OEM lies.");
        }

        Dictionary<string, object> Outputs(string file)
        {
            var oem = Oem.Load(Path.Combine(caseInput.Directory, file));
            return inputs.Operation == OemInputs.Decode ? Fields(oem) : StatesAt(oem, inputs.Samples);
        }

        return SolverOutput.SameOf(inputs.OemFile, Outputs(inputs.OemFile), inputs.XmlFile, Outputs(inputs.XmlFile));
    }

    /// <summary>The fields of an OEM (spec.md section 17.1), its numbers and frames as the document gives them.</summary>
    internal static Dictionary<string, object> Fields(Oem oem)
    {
        var outputs = new Dictionary<string, object>
        {
            ["creation_date"] = Instant(oem.Header.CreationDate, TimeScale.UTC),
            ["originator"] = oem.Header.Originator,
            [Blocks] = oem.Segments.Count,
            [States] = oem.Segments.Sum(s => s.States.Count),
            [Covariances] = oem.Segments.Sum(s => s.Covariances.Count)
        };
        if (oem.Header.MessageId != null)
        {
            outputs["message_id"] = oem.Header.MessageId;
        }

        int state = 0;
        int covariance = 0;
        for (int k = 0; k < oem.Segments.Count; k++)
        {
            var segment = oem.Segments[k];
            var scale = Scale(segment.Metadata.TimeSystem);
            AddBlock(outputs, k, segment, scale);
            foreach (var s in segment.States)
            {
                string Name(string field) => OutputComparer.IndexedOutput(States, state, field);
                outputs[Name("block")] = k;
                outputs[Name("epoch")] = Instant(s.Epoch, scale);
                outputs[Name("position_km")] = new[] { s.X, s.Y, s.Z };
                outputs[Name("velocity_km_s")] = new[] { s.XDot, s.YDot, s.ZDot };
                if (s.Acceleration is { } a)
                {
                    outputs[Name("acceleration_km_s2")] = new[] { a.X, a.Y, a.Z };
                }

                state++;
            }

            foreach (var c in segment.Covariances)
            {
                string Name(string field) => OutputComparer.IndexedOutput(Covariances, covariance, field);
                outputs[Name("block")] = k;
                outputs[Name("epoch")] = Instant(c.Epoch, scale);
                outputs[Name("ref_frame")] = c.Matrix.ReferenceFrame ?? segment.Metadata.ReferenceFrame;
                outputs[Name("covariance")] = LowerTriangle.Of(c.Matrix.ToMatrix());
                covariance++;
            }
        }

        return outputs;
    }

    private static void AddBlock(Dictionary<string, object> outputs, int k, OemSegment segment, TimeScale scale)
    {
        string Name(string field) => OutputComparer.IndexedOutput(Blocks, k, field);
        var metadata = segment.Metadata;
        outputs[Name("object_name")] = metadata.ObjectName;
        outputs[Name("object_id")] = metadata.ObjectId;
        outputs[Name("center_name")] = metadata.CenterName;
        outputs[Name("ref_frame")] = metadata.ReferenceFrame;
        outputs[Name("time_system")] = metadata.TimeSystem;
        outputs[Name("start_time")] = Instant(metadata.StartTime, scale);
        outputs[Name("stop_time")] = Instant(metadata.StopTime, scale);
        if (metadata.UseableStartTime is { } useableStart)
        {
            outputs[Name("useable_start_time")] = Instant(useableStart, scale);
        }

        if (metadata.UseableStopTime is { } useableStop)
        {
            outputs[Name("useable_stop_time")] = Instant(useableStop, scale);
        }

        if (metadata.Interpolation != null)
        {
            outputs[Name("interpolation")] = metadata.Interpolation;
        }

        if (metadata.InterpolationDegree is { } degree)
        {
            outputs[Name("interpolation_degree")] = degree;
        }

        outputs[Name("state_count")] = segment.States.Count;
        outputs[Name("covariance_count")] = segment.Covariances.Count;
    }

    // The states an OEM gives at the instants of a case (spec.md section 17.2)
    private static Dictionary<string, object> StatesAt(Oem oem, IReadOnlyList<string> samples)
    {
        var outputs = new Dictionary<string, object> { [Samples] = samples.Count };
        for (int k = 0; k < samples.Count; k++)
        {
            outputs[OutputComparer.IndexedOutput(Samples, k, "epoch")] = samples[k];
            AddState(outputs, Samples, k, oem.GetStateVector(EpochParser.Parse(samples[k])));
        }

        return outputs;
    }

    private Dictionary<string, object> Export(CaseInput caseInput, OemInputs inputs)
    {
        if (inputs.HasManeuvers && inputs.InitialCovarianceRtn != null)
        {
            throw new InvalidOperationException("The case has maneuvers and a covariance: spec.md section 17.3 takes one of them.");
        }

        using var kernels = new CaseKernels(_conformanceTestsPath, InputParser.ParseKernels(caseInput.Inputs));
        // The covariance of the inputs in km and km/s, the framework's in m and m/s
        Matrix? covariance = inputs.InitialCovarianceRtn == null
            ? null
            : LowerTriangle.ToMatrix(inputs.InitialCovarianceRtn, UnitConversion.KmToM(UnitConversion.KmToM(1.0)));
        var propagationCase = PropagationCase.Build(caseInput, _dataPath, initialCovarianceRtn: covariance);
        IReadOnlyList<string> labels = [];
        if (inputs.HasManeuvers)
        {
            var chain = InputParser.ParseManeuverInputs(caseInput.Inputs);
            ManeuverSolver.Propagate(chain, propagationCase);
            labels = chain.Steps.Select(s => s.Label).ToList();
        }
        else
        {
            propagationCase.Spacecraft.Propagate(propagationCase.Window, PropagatorSolver.Options(propagationCase,
                covariance == null ? null : new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }));
        }

        var written = propagationCase.Spacecraft.ToOem(propagationCase.Window, TimeSpan.FromSeconds(inputs.OutputStepS),
            new OemExportOptions { Originator = "IO.Astrodynamics.ConformanceRunner", ReferenceFrame = Frame(inputs.ReferenceFrame) });
        var start = propagationCase.Window.StartDate;
        return SolverOutput.SameOf("the KVN written", Exported(Oem.Parse(written.ToKvn()), inputs, labels, start),
            "the XML written", Exported(Oem.Parse(written.ToXml()), inputs, labels, start), WrittenDigits);
    }

    // The outputs of a document written for a propagation (spec.md section 17.3)
    private static Dictionary<string, object> Exported(Oem oem, OemInputs inputs, IReadOnlyList<string> labels, Time start)
    {
        var outputs = new Dictionary<string, object> { ["block_count"] = oem.Segments.Count, [Trajectory] = inputs.SamplesS.Count };
        for (int k = 0; k < System.Math.Min(labels.Count, oem.Segments.Count - 1); k++)
        {
            var before = oem.Segments[k].ToStateVectors()[^1];
            var after = oem.Segments[k + 1].ToStateVectors()[0];
            if (!before.Epoch.Equals(after.Epoch))
            {
                throw new InvalidOperationException($"The blocks {k} and {k + 1} of the document do not share a date: {before.Epoch}, {after.Epoch}.");
            }

            string Name(string field) => OutputComparer.LabelledOutput(MetricTable.Burns, labels[k], field);
            outputs[Name("elapsed_s")] = TerrestrialSeconds.Between(start, after.Epoch);
            outputs[Name("position_km")] = Km(after.Position);
            outputs[Name("delta_v_km_s")] = Km(after.Velocity - before.Velocity);
        }

        for (int k = 0; k < inputs.SamplesS.Count; k++)
        {
            outputs[OutputComparer.IndexedOutput(Trajectory, k, "elapsed_s")] = inputs.SamplesS[k];
            AddState(outputs, Trajectory, k, oem.GetStateVector(TerrestrialSeconds.After(start, inputs.SamplesS[k])));
        }

        if (inputs.CovarianceSamplesS != null)
        {
            outputs[Covariances] = inputs.CovarianceSamplesS.Count;
            for (int k = 0; k < inputs.CovarianceSamplesS.Count; k++)
            {
                AddCovariance(outputs, k, oem, inputs.CovarianceSamplesS[k], start);
            }
        }

        return outputs;
    }

    // The covariance of the state of a date of the document, in the RTN of that state
    private static void AddCovariance(Dictionary<string, object> outputs, int k, Oem oem, double sample, Time start)
    {
        var covariance = oem.Segments.SelectMany(s => s.Covariances, (s, c) => (Epoch: Instant(c.Epoch, Scale(s.Metadata.TimeSystem)), c.Matrix))
            .Where(c => System.Math.Abs(TerrestrialSeconds.Between(start, c.Epoch) - sample) < SameEpochSeconds)
            .Select(c => c.Matrix)
            .FirstOrDefault() ?? throw new InvalidOperationException($"The document has no covariance {sample} s after the start.");
        if (covariance.ReferenceFrame != "RTN")
        {
            throw new InvalidOperationException($"The covariance {sample} s after the start is in {covariance.ReferenceFrame ?? "the frame of the document"}, not in RTN.");
        }

        var (sigmas, correlations) = LowerTriangle.SigmasAndCorrelations(covariance.ToMatrix());
        outputs[OutputComparer.IndexedOutput(Covariances, k, "elapsed_s")] = sample;
        outputs[OutputComparer.IndexedOutput(Covariances, k, "sigma_rtn")] = sigmas;
        outputs[OutputComparer.IndexedOutput(Covariances, k, "correlation_rtn")] = correlations;
    }

    private static void AddState(Dictionary<string, object> outputs, string array, int k, StateVector state)
    {
        if (state.Frame != Frames.Frame.ICRF)
        {
            throw new InvalidOperationException($"The framework gives a state of the OEM in {state.Frame}, not in ICRF.");
        }

        outputs[OutputComparer.IndexedOutput(array, k, "position_km")] = Km(state.Position);
        outputs[OutputComparer.IndexedOutput(array, k, "velocity_km_s")] = Km(state.Velocity);
    }

    private static CcsdsReferenceFrame Frame(string name) => name switch
    {
        "ICRF" => CcsdsReferenceFrame.ICRF,
        "EME2000" => CcsdsReferenceFrame.EME2000,
        _ => throw new ArgumentException($"The ref_frame '{name}' of an export is neither ICRF nor EME2000 (spec.md section 17.3).")
    };

    private static TimeScale Scale(string timeSystem) => timeSystem switch
    {
        "UTC" => TimeScale.UTC,
        "TAI" => TimeScale.TAI,
        "TT" => TimeScale.TT,
        "TDB" => TimeScale.TDB,
        _ => throw new InvalidOperationException($"The time system '{timeSystem}' of the OEM is not one of spec.md section 3.")
    };

    private static Time Instant(DateTime reading, TimeScale scale) => new(DateTime.SpecifyKind(reading, DateTimeKind.Unspecified), scale);

    private static double[] Km(Vector3 vector) =>
        [UnitConversion.MToKm(vector.X), UnitConversion.MToKm(vector.Y), UnitConversion.MToKm(vector.Z)];
}
