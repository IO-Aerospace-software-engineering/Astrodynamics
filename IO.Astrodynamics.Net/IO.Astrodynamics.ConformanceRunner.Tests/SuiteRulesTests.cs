// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using Xunit;

namespace IO.Astrodynamics.ConformanceRunner.Tests;

/// <summary>
/// The rules of the suite the runner applies (#345, #456): its report against <c>schemas/v1/runner-report.schema.json</c>,
/// the schemas of each case's <c>schema_version</c>, the log of the frame and kernels of a case, the declared ephemeris
/// kernel, tolerances without fallback, a case named by its id, the runner's kernels checked for Git LFS pointers.
/// </summary>
/// <remarks>Each test writes its own suite from a fixture, deleted at the end.</remarks>
public sealed class SuiteRulesTests : IDisposable
{
    private const string KernelsPath = SuiteFixture.KernelsPath;
    private const string ElementsCase = Lot1Fixture.ElementsCase;
    private const string TimeCase = Lot1Fixture.TimeCase;
    private const string FrameCase = Lot1Fixture.FrameCase;
    private const string PropagatorCase = "cases/propagator/006";
    private const string Pointer = SuiteDataFile.LfsPointerHeader + "v1\noid sha256:a3e65d8acf\nsize 5153792\n";

    private readonly string _directory;

    public SuiteRulesTests()
    {
        _directory = Directory.CreateTempSubdirectory("suite-rules-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void TheReport_ValidatesAgainstTheSuitesSchema_WithTheDeltasAsTheSchemaTakesThem()
    {
        // Arrange: an orbital-elements case, whose angles have no relative delta, a time case and a frame case that reads
        // the suite's Earth orientation file
        Lot1Fixture.WriteSuite(_directory, ElementsCase, TimeCase, FrameCase);
        var report = WithSuiteCommit(new Runner(_directory, KernelsPath).Run());

        // Act
        var json = Program.SerializeReport(report);

        // Assert: valid (#345), no property outside the schema, every number finite, a delta without a relative one -1
        Assert.Null(new SchemaValidator(_directory).ValidateReport(json));
        Assert.All(report.Results, r => Assert.Equal("PASS", r.Status));
        foreach (var name in new[] { "\"golden_value\"", "\"accuracy_by_metric\"", "Infinity", "NaN" })
        {
            Assert.DoesNotContain(name, json);
        }

        var document = JsonNode.Parse(json)!.AsObject();
        Assert.All(document["results"]!.AsArray().SelectMany(r => r!["deltas"]!.AsObject()),
            d => Assert.Equal(new[] { "max_abs_delta", "max_rel_delta" }, d.Value!.AsObject().Select(p => p.Key)));
        var elements = document["results"]!.AsArray().Single(r => r!["case_id"]!.GetValue<string>().StartsWith("orbital_elements"));
        var deltas = elements!["deltas"]!.AsObject();
        Assert.Contains(deltas, d => d.Value!["max_rel_delta"]!.GetValue<double>() == DeltaValue.NoDelta);
        Assert.All(deltas, d => Assert.True(d.Value!["max_abs_delta"]!.GetValue<double>() >= 0.0, d.Key));
        Assert.NotEmpty(report.Summary.AccuracyByMetric);
    }

    [Fact]
    public void TheReport_LogsTheFrameAndTheKernelsOfEachCase_TheEarthOrientationFileByItsInternalName()
    {
        // Arrange
        Lot1Fixture.WriteSuite(_directory, ElementsCase, FrameCase);

        // Act
        var results = new Runner(_directory, KernelsPath).Run().Results;

        // Assert (spec.md sections 2, 10 and 10.1)
        var elements = results.Single(r => r.CaseId.StartsWith("orbital_elements"));
        var frame = results.Single(r => r.CaseId.StartsWith("frame_transformation"));
        Assert.Equal("frame ICRF; ephemeris_kernel none; kernels none", elements.Message);
        Assert.StartsWith("frame ITRF93; ephemeris_kernel none; kernels ", frame.Message);
        Assert.Contains("earth_latest_high_prec.bpc (internal name earth_000101_270122_261026.bpc)", frame.Message);
    }

    [Theory]
    [InlineData(double.NaN, double.NaN)]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity)]
    [InlineData(0.5, double.NaN)]
    public void ADeltaThatIsNotAFiniteNumber_IsWrittenAsMinusOne_AndTheReportValidates(double absolute, double relative)
    {
        // Arrange: a missing element (NaN), a relative delta of a zero golden (+∞, written "Infinity" before #345) or of a
        // kind without one (NaN)
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        var report = Report(new DeltaValue { MaxAbsDelta = absolute, MaxRelDelta = relative });

        // Act
        var json = Program.SerializeReport(report);

        // Assert
        Assert.Null(new SchemaValidator(_directory).ValidateReport(json));
        var delta = JsonNode.Parse(json)!["results"]![0]!["deltas"]!["x"]!;
        Assert.Equal(double.IsFinite(absolute) ? absolute : DeltaValue.NoDelta, delta["max_abs_delta"]!.GetValue<double>());
        Assert.Equal(DeltaValue.NoDelta, delta["max_rel_delta"]!.GetValue<double>());
        Assert.Equal(2, delta.AsObject().Count);
    }

    [Fact]
    public void AReportWithAPropertyOutsideTheSchema_DoesNotValidate()
    {
        // Arrange: the summary property of the runner before #345
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        var document = JsonNode.Parse(Program.SerializeReport(Report(new DeltaValue())))!.AsObject();
        document["summary"]!["accuracy_by_metric"] = new JsonArray();

        // Act
        var error = new SchemaValidator(_directory).ValidateReport(document.ToJsonString());

        // Assert
        Assert.StartsWith("Schema validation failed for runner report", error);
    }

    [Fact]
    public void AReportOfASuiteOutsideGit_DoesNotValidate_ItsCommitUnknown()
    {
        // spec.md section 9: a runner records the full commit of the suite, which the schema requires
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        var report = new Runner(_directory, KernelsPath).Run();

        var error = new SchemaValidator(_directory).ValidateReport(Program.SerializeReport(report));

        Assert.Equal("unknown", report.ReportMeta.ConformanceTestsCommit);
        Assert.Contains("conformance_tests_commit", error);
    }

    [Fact]
    public void WithoutTheReportSchema_TheReportDoesNotValidate()
    {
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        File.Delete(Path.Combine(_directory, "schemas", "v1", "runner-report.schema.json"));

        var error = new SchemaValidator(_directory).ValidateReport(Program.SerializeReport(Report(new DeltaValue())));

        Assert.Contains("schemas/v1/runner-report.schema.json", error);
    }

    [Fact]
    public void ACaseOfAnotherSchemaVersion_IsValidatedAgainstTheSchemasOfThatVersion()
    {
        // Arrange: the case declares v2, and schemas/v2 is a copy of v1 whose expected schema accepts nothing
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        EditInputs(ElementsCase, text => text.Replace("schema_version: \"v1\"", "schema_version: \"v2\""));
        var missing = new Runner(_directory, KernelsPath).Run().Results.Single();
        Directory.CreateDirectory(Path.Combine(_directory, "schemas", "v2"));
        foreach (var file in Directory.GetFiles(Path.Combine(_directory, "schemas", "v1")))
        {
            File.Copy(file, Path.Combine(_directory, "schemas", "v2", Path.GetFileName(file)));
        }

        var v2 = new Runner(_directory, KernelsPath).Run().Results.Single();
        File.WriteAllText(Path.Combine(_directory, "schemas", "v2", "expected.schema.json"), "{ \"not\": {} }");

        // Act
        var rejected = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert: v2 missing, then v2 read, then its expected schema applied (before #456, always v1)
        Assert.Equal("ERROR", missing.Status);
        Assert.Contains("schemas/v2/case.schema.json", missing.Message);
        Assert.Equal("PASS", v2.Status);
        Assert.Equal("ERROR", rejected.Status);
        Assert.StartsWith("Schema validation failed for expected result", rejected.Message);
    }

    [Theory]
    [InlineData("schema_version: \"../v1\"")]
    [InlineData("schema_version: \"1\"")]
    [InlineData("")]
    public void ASchemaVersionThatIsNotADirectoryOfSchemas_IsAnError(string line)
    {
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        EditInputs(ElementsCase, text => text.Replace("schema_version: \"v1\"", line));

        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        Assert.Equal("ERROR", result.Status);
        Assert.Contains("schema_version", result.Message);
    }

    [Fact]
    public void ACaseThatFailsItsSchema_WithoutAnId_IsNamedByItsCategoryAndDirectory()
    {
        // Arrange: no id, which the schema requires (#456: named 001 before, ambiguous across the categories)
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        EditInputs(ElementsCase, text => string.Join('\n', text.Split('\n').Where(line => !line.StartsWith("id:"))));

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert
        Assert.Equal("ERROR", result.Status);
        Assert.Equal("orbital_elements/001", result.CaseId);
    }

    [Theory]
    [InlineData(ElementsCase, "ICRF", "EME2000")]
    [InlineData(ElementsCase, "ICRF", "J2000")]
    [InlineData(TimeCase, "none", "ICRF")]
    [InlineData(FrameCase, "ITRF93", "ICRF")]
    [InlineData(PropagatorCase, "ICRF", "EME2000")]
    public void AReferenceFrameThatIsNotTheFrameOfTheGolden_IsAnError(string caseDirectory, string frame, string declared)
    {
        // spec.md sections 2 and 10, every category, before any computation (#456: EME2000 mapped to ICRF without a word,
        // and not read at all by several categories)
        (caseDirectory == PropagatorCase ? SuiteFixture.Lot2 : SuiteFixture.Lot1).WriteSuite(_directory, caseDirectory);
        EditInputs(caseDirectory, text => text.Replace($"reference_frame: \"{frame}\"", $"reference_frame: \"{declared}\""));

        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        Assert.Equal("ERROR", result.Status);
        Assert.Contains($"reference frame {declared}", result.Message);
    }

    [Fact]
    public void AnEphemerisKernelInASubdirectoryOfTheRunnersKernels_IsFound()
    {
        // The runner loads its set recursively: de440s.bsp one level down
        SuiteFixture.Lot2.WriteSuite(_directory, PropagatorCase);
        var kernels = Directory.CreateDirectory(Path.Combine(_directory, "kernels"));
        var spk = Directory.CreateDirectory(Path.Combine(kernels.FullName, "spk"));
        File.Copy(Path.Combine(KernelsPath, "de440s.bsp"), Path.Combine(spk.FullName, "de440s.bsp"));
        var log = new CaseLog(_directory, kernels.FullName);
        var caseInput = SuiteFixture.ReadCase(_directory, PropagatorCase);

        Assert.Contains("ephemeris_kernel de440s.bsp", log.Describe(caseInput));
    }

    [Fact]
    public void ATopLevelKeyOfTolerancesYamlTheRunnerDoesNotRead_IsLeftAside()
    {
        // Arrange: before #456 the runner aborted ("Property 'notes' not found on type 'ToleranceConfig'")
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        File.AppendAllText(Path.Combine(_directory, "tolerances.yaml"), "\nnotes: \"a key of a later suite\"\n");

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert
        Assert.Equal("PASS", result.Status);
    }

    [Fact]
    public void AnEphemerisKernelTheRunnersKernelsDoNotHold_IsAnError()
    {
        // Arrange
        SuiteFixture.Lot2.WriteSuite(_directory, PropagatorCase);
        EditInputs(PropagatorCase, text => text.Replace("ephemeris_kernel: \"de440s.bsp\"", "ephemeris_kernel: \"de441.bsp\""));

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert (spec.md section 10: fail loudly)
        Assert.Equal("ERROR", result.Status);
        Assert.Contains("de441.bsp", result.Message);
        Assert.Contains("do not hold", result.Message);
    }

    [Fact]
    public void AnEphemerisKernelOfTheRunnerThatIsNotTheSuitesFile_IsAnError()
    {
        // Arrange: the suite's data/ holds another de440s.bsp than the runner's
        SuiteFixture.Lot2.WriteSuite(_directory, PropagatorCase);
        File.WriteAllText(Path.Combine(_directory, "data", "de440s.bsp"), "another ephemeris");

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert
        Assert.Equal("ERROR", result.Status);
        Assert.Contains("is not the file of the suite's data/", result.Message);
    }

    [Fact]
    public void TheRunnersKernels_WithAGitLfsPointer_AreRefusedBeforeAnyCase()
    {
        // Arrange: the suite's data/ given as the runner's kernels, one of them left as a pointer
        Lot1Fixture.WriteSuite(_directory, ElementsCase);
        var kernels = Directory.CreateDirectory(Path.Combine(_directory, "kernels"));
        File.WriteAllText(Path.Combine(kernels.FullName, "de440s.bsp"), Pointer);

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => new Runner(_directory, kernels.FullName).Run());

        // Assert
        Assert.Contains("git lfs pull", exception.Message);
    }

    // A report of one entry of one delta x, with the case's meta
    private RunnerReport Report(DeltaValue delta)
    {
        var report = WithSuiteCommit(new Runner(_directory, KernelsPath).Run());
        report.Results[0].Deltas = new() { ["x"] = delta };
        return report;
    }

    // The suite a test writes is no Git checkout, so its runner records no commit, which the schema requires (40 hex
    // digits, spec.md section 9): the commit of the fixture's source stands for it
    private static RunnerReport WithSuiteCommit(RunnerReport report)
    {
        Assert.Equal("unknown", report.ReportMeta.ConformanceTestsCommit);
        report.ReportMeta.ConformanceTestsCommit = File.ReadAllText(Path.Combine(Lot1Fixture.Root, "SOURCE")).Trim();
        return report;
    }

    private void EditInputs(string caseDirectory, Func<string, string> edit)
    {
        var path = Path.Combine(_directory, caseDirectory, "inputs.yaml");
        File.WriteAllText(path, edit(File.ReadAllText(path)));
    }
}
