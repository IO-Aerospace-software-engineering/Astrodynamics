using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace IO.Astrodynamics.ConformanceRunner.Models;

public class RunnerReport
{
    [JsonPropertyName("report_meta")]
    public ReportMeta ReportMeta { get; set; }

    [JsonPropertyName("results")]
    public List<ResultEntry> Results { get; set; } = new();

    [JsonPropertyName("summary")]
    public ReportSummary Summary { get; set; }
}

public class ReportMeta
{
    [JsonPropertyName("runner_name")]
    public string RunnerName { get; set; }

    [JsonPropertyName("runner_version")]
    public string RunnerVersion { get; set; }

    [JsonPropertyName("framework")]
    public string Framework { get; set; }

    [JsonPropertyName("framework_version")]
    public string FrameworkVersion { get; set; }

    /// <summary>
    /// AssemblyInformationalVersion of the framework, e.g. <c>10.1.0+&lt;commit&gt;</c>.
    /// </summary>
    [JsonPropertyName("framework_informational_version")]
    public string FrameworkInformationalVersion { get; set; }

    /// <summary>
    /// Commit of the framework that was tested, taken from the informational version.
    /// </summary>
    [JsonPropertyName("framework_commit")]
    public string FrameworkCommit { get; set; }

    [JsonPropertyName("run_timestamp")]
    public string RunTimestamp { get; set; }

    [JsonPropertyName("conformance_tests_commit")]
    public string ConformanceTestsCommit { get; set; }
}

public class ResultEntry
{
    [JsonPropertyName("case_id")]
    public string CaseId { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; }

    [JsonPropertyName("deltas")]
    public Dictionary<string, DeltaValue> Deltas { get; set; } = new();

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Message { get; set; }

    /// <summary>
    /// The category of the case, once its inputs are read: the rows of <c>accuracy_by_metric</c> of the conversion
    /// categories are named after it. Not written to the report.
    /// </summary>
    [JsonIgnore]
    public string Category { get; set; }

    /// <summary>
    /// The comparison of each output of a conversion case (<see cref="Comparison.OutputComparer"/>), for the
    /// <c>MEASURE</c> lines of the tests; empty for the other categories. Not written to the report.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<Comparison.OutputMeasure> Measures { get; set; } = new List<Comparison.OutputMeasure>();
}

/// <summary>
/// The deltas of an output, as <c>schemas/v1/runner-report.schema.json</c> takes them (<c>delta_value</c>: the two numbers
/// and nothing else, #345).
/// </summary>
public class DeltaValue
{
    /// <summary>
    /// The value the report writes for a delta that is not a finite number. A relative delta: that of a kind without one
    /// (spec.md section 6.1: an angle, a time, an exact output) and of a zero golden; an absolute delta: that of an
    /// element the solver does not give or of TLE lines that cannot be decoded, which FAIL. The schema takes a number
    /// only and JSON has no NaN nor infinity; -1 is the convention of the suite's own runner for a relative delta
    /// (<c>tools/cspice_runner</c>, <c>NO_RELATIVE</c>), a value no delta, a magnitude, can take, which this runner extends
    /// to the absolute delta of an output that FAILS without one (the suite's runner makes such an output an ERROR).
    /// </summary>
    public const double NoDelta = -1.0;

    /// <summary>The absolute delta as computed: NaN where the output has none. Not written to the report.</summary>
    [JsonIgnore]
    public double MaxAbsDelta { get; set; }

    /// <summary>The absolute delta written to the report: <see cref="MaxAbsDelta"/>, or <see cref="NoDelta"/> where it
    /// is not a finite number.</summary>
    [JsonPropertyName("max_abs_delta")]
    public double ReportedMaxAbsDelta => double.IsFinite(MaxAbsDelta) ? MaxAbsDelta : NoDelta;

    /// <summary>The relative delta as computed: NaN or +∞ where it is not defined. Not written to the report.</summary>
    [JsonIgnore]
    public double MaxRelDelta { get; set; }

    /// <summary>The relative delta written to the report: <see cref="MaxRelDelta"/>, or <see cref="NoDelta"/> where it
    /// is not a finite number.</summary>
    [JsonPropertyName("max_rel_delta")]
    public double ReportedMaxRelDelta => double.IsFinite(MaxRelDelta) ? MaxRelDelta : NoDelta;

    /// <summary>Whether the output passed its tolerance, for the accuracy table of the console. Not written to the
    /// report, whose schema has no such property (#345).</summary>
    [JsonIgnore]
    public bool Passed { get; set; }

    /// <summary>The golden of a component of the final state, for the magnitude rows of the accuracy table. Not written
    /// to the report (#345).</summary>
    [JsonIgnore]
    public double? GoldenValue { get; set; }
}

public class ReportSummary
{
    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("passed")]
    public int Passed { get; set; }

    [JsonPropertyName("failed")]
    public int Failed { get; set; }

    [JsonPropertyName("skipped")]
    public int Skipped { get; set; }

    [JsonPropertyName("errors")]
    public int Errors { get; set; }

    /// <summary>The accuracy of each metric over the cases, printed by the console. Not written to the report, whose
    /// schema has no such property (#345).</summary>
    [JsonIgnore]
    public List<AccuracyMetricSummary> AccuracyByMetric { get; set; } = new();
}

public class AccuracyMetricSummary
{
    [JsonPropertyName("metric")]
    public string Metric { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; }

    [JsonPropertyName("cases_evaluated")]
    public int CasesEvaluated { get; set; }

    [JsonPropertyName("pass_count")]
    public int PassCount { get; set; }

    [JsonPropertyName("fail_count")]
    public int FailCount { get; set; }

    [JsonPropertyName("min_abs_delta")]
    public double MinAbsDelta { get; set; }

    [JsonPropertyName("max_abs_delta")]
    public double MaxAbsDelta { get; set; }

    [JsonPropertyName("avg_abs_delta")]
    public double AvgAbsDelta { get; set; }

    [JsonPropertyName("min_rel_delta")]
    public double MinRelDelta { get; set; }

    [JsonPropertyName("max_rel_delta")]
    public double MaxRelDelta { get; set; }

    [JsonPropertyName("avg_rel_delta")]
    public double AvgRelDelta { get; set; }
}
