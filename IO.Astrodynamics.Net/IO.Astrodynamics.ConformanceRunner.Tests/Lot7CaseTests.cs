// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.ConformanceRunner.Comparison;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Solvers;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.ConformanceRunner.Tests;

/// <summary>
/// The cases of the trajectory message (design PR #1097) and of the orbit message (#1125): an OEM read in its two forms against its decimal text, its
/// interpolation against exact rational polynomials, and the OEM written for a propagation against GMAT R2026a; an OPM read, turned
/// to ICRF against 50 digits and written; run by the whole runner on the fixture <c>Fixture/Lot7</c> synced from the suite (<see cref="SuiteFixture.Lot7"/>); and the
/// comparison of the two forms of a message (the CDMs of lot 6 included), and what the parser refuses.
/// </summary>
/// <remarks>
/// Each test that runs the runner writes its own suite from the fixture, deleted at the end. Only
/// <see cref="EveryCaseOfTheFixture_Passes"/> prints <c>MEASURE</c> lines, one per compared output, which the CI logs of
/// the three platforms carry: the framework's margin to the tolerance of each output.
/// </remarks>
public sealed class Lot7CaseTests : IDisposable
{
    private const string KernelsPath = SuiteFixture.KernelsPath;
    private const string DecodeCase = "cases/oem/001";
    private const string OpmCase = "cases/opm/001";
    private const string OpmExportCase = "cases/opm/005";
    private const string BurnCase = "cases/oem/006";
    private const string CdmCase = "cases/cdm/001";

    private readonly string _directory;
    private readonly ITestOutputHelper _output;

    public Lot7CaseTests(ITestOutputHelper output)
    {
        _output = output;
        _directory = Directory.CreateTempSubdirectory("lot7-fixture-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void EveryCaseOfTheFixture_Passes()
    {
        // Arrange
        SuiteFixture.Lot7.WriteSuite(_directory);

        // Act
        var report = new Runner(_directory, KernelsPath).Run();

        // Assert: the measures first, so that a failing case still prints them, with the worst ratio of each case
        foreach (var result in report.Results)
        {
            foreach (var measure in result.Measures)
            {
                _output.WriteLine(measure.ToMeasureLine(result.CaseId));
            }

            var worst = result.Measures.Where(m => !double.IsNaN(m.Ratio)).OrderByDescending(m => m.Ratio).FirstOrDefault();
            _output.WriteLine($"WORST {result.CaseId} {worst?.Output} ratio={worst?.Ratio:R}");
        }

        Assert.All(report.Results, r => Assert.True(r.Status == "PASS", $"{r.CaseId}: {r.Status} {r.Message}"));
        Assert.Equal(12, report.Summary.Passed);
        Assert.Equal(SuiteFixture.Lot7.CaseDirectories().Count, report.Summary.Total);

        // Every output is compared against the override of its key when the case has one, the default of its key
        // otherwise, an exact output against nothing
        var defaults = SuiteFixture.ReadTolerances(_directory).Defaults;
        foreach (var caseDirectory in SuiteFixture.Lot7.CaseDirectories())
        {
            var caseInput = SuiteFixture.ReadCase(_directory, caseDirectory);
            var overrides = caseInput.TolerancesOverride ?? new Dictionary<string, TolerancePair>();
            foreach (var measure in report.Results.Single(r => r.CaseId == caseInput.Id).Measures)
            {
                Assert.True(MetricTable.TryGet(MetricTable.Table(caseInput.Category, caseInput.Inputs), measure.Output, out var metric), measure.Output);
                if (metric.Kind is MetricKind.Exact)
                {
                    Assert.Equal("exact", measure.ToleranceName);
                    continue;
                }

                Assert.Equal(metric.Key, measure.ToleranceName);
                var tolerance = overrides.TryGetValue(metric.Key, out var o) ? o : defaults[metric.Key];
                Assert.Equal(tolerance.RelTol == 0.0 ? tolerance.AbsTol : tolerance.RelTol, measure.Threshold);
            }
        }
    }

    [Theory]
    [InlineData(DecodeCase, "oem.kvn", "oem.xml", "ORIGINATOR", "originator")]
    [InlineData(OpmCase, "opm.kvn", "opm.xml", "ORIGINATOR", "originator")]
    [InlineData(CdmCase, "cdm.xml", "cdm.kvn", "MISS_DISTANCE", "miss_distance_km")]
    public void TwoFormsThatDiffer_AreAnError(string caseDirectory, string firstForm, string secondForm, string keyword, string output)
    {
        // Arrange: one field of the text form changed
        var fixture = caseDirectory == CdmCase ? SuiteFixture.Lot6 : SuiteFixture.Lot7;
        fixture.WriteSuite(_directory, caseDirectory);
        var text = Path.Combine(_directory, caseDirectory, firstForm.EndsWith(".kvn") ? firstForm : secondForm);
        var lines = File.ReadAllLines(text);
        int line = Array.FindIndex(lines, l => l.StartsWith(keyword + " ", StringComparison.Ordinal));
        lines[line] = $"{keyword} = 1";
        File.WriteAllLines(text, lines);

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert
        Assert.Equal("ERROR", result.Status);
        Assert.Contains($"{firstForm} and {secondForm} hold the same message, but their {output} differs", result.Message);
    }

    [Fact]
    public void ABurnTheDocumentDoesNotHold_IsAnErrorThatNamesIt()
    {
        // Arrange: the inputs of 006 without their second maneuver, whose golden stays
        const string label = "raise_periapsis";
        SuiteFixture.Lot7.WriteSuite(_directory, BurnCase);
        var path = Path.Combine(_directory, BurnCase, "inputs.yaml");
        var lines = File.ReadAllLines(path).ToList();
        int first = lines.FindIndex(l => l == $"    - label: \"{label}\"");
        lines.RemoveRange(first, 1 + lines.Skip(first + 1).TakeWhile(l => l.StartsWith("      ", StringComparison.Ordinal)).Count());
        File.WriteAllLines(path, lines);

        // Act
        var result = new Runner(_directory, KernelsPath).Run().Results.Single();

        // Assert
        Assert.Equal("ERROR", result.Status);
        Assert.Contains(label, result.Message);
    }

    [Fact]
    public void AnOemInputOutsideTheSpec_IsRefusedByTheParser()
    {
        var inputs = SuiteFixture.ReadCaseFromFixture(SuiteFixture.Lot7, DecodeCase).Inputs;
        inputs["operation"] = "encode";
        Assert.Contains("is not decode, interpolate or export", Refusal(inputs));

        inputs["operation"] = "decode";
        inputs["xml_file"] = "../oem.xml";
        Assert.Contains("not a file name", Refusal(inputs));

        inputs.Remove("xml_file");
        Assert.Contains("xml_file", Refusal(inputs));

        static string Refusal(Dictionary<string, object> inputs) => Assert.Throws<ArgumentException>(() => InputParser.ParseOemInputs(inputs)).Message;
    }

    [Fact]
    public void AnOpmInputOutsideTheSpec_IsRefusedByTheParser()
    {
        var inputs = SuiteFixture.ReadCaseFromFixture(SuiteFixture.Lot7, OpmCase).Inputs;
        inputs["operation"] = "encode";
        Assert.Contains("is not decode, to_inertial or export", Refusal(inputs));

        inputs["operation"] = "decode";
        inputs["opm_file"] = "../opm.kvn";
        Assert.Contains("not a file name", Refusal(inputs));

        var export = SuiteFixture.ReadCaseFromFixture(SuiteFixture.Lot7, OpmExportCase).Inputs;
        export["covariance_rtn"] = Enumerable.Repeat((object)"1.0", 20).ToList();
        Assert.Contains("is not 21 numbers", Refusal(export));

        export.Remove("orbit");
        Assert.Contains("orbit", Refusal(export));

        static string Refusal(Dictionary<string, object> inputs) => Assert.Throws<ArgumentException>(() => InputParser.ParseOpmInputs(inputs)).Message;
    }

    [Fact]
    public void TheTableOfAnOpmThatIsTurnedOrWritten_IsItsOwn()
    {
        static string Table(string operation) => MetricTable.Table("opm", new Dictionary<string, object> { ["operation"] = operation });
        Assert.Equal("opm", Table("decode"));
        Assert.Equal(MetricTable.OpmStateTable, Table("to_inertial"));
        Assert.Equal(MetricTable.OpmStateTable, Table("export"));
        Assert.True(MetricTable.TryGet(MetricTable.OpmStateTable, "maneuvers[1].delta_v_km_s", out var turned));
        Assert.True(MetricTable.TryGet("opm", "maneuvers[1].delta_v_km_s", out var decoded));
        Assert.Equal((MetricKind.Vector3, MetricKind.Relative), (turned.Kind, decoded.Kind));
    }

    [Fact]
    public void AnExportWithManeuversAndACovariance_IsRefused()
    {
        var caseInput = SuiteFixture.ReadCaseFromFixture(SuiteFixture.Lot7, BurnCase);
        caseInput.Inputs["initial_covariance_rtn"] = Enumerable.Repeat((object)"1.0", 21).ToList();
        caseInput.Inputs["covariance_samples_s"] = new List<object> { "0.0" };

        var error = Assert.Throws<InvalidOperationException>(() => new OemSolver(SuiteFixture.Lot7.Root).Solve(caseInput));
        Assert.Contains("spec.md section 17.3", error.Message);
    }

    [Fact]
    public void TheOutputsOfTwoForms_AreTheSameToTheBit_OrWithinTheDigitsGiven()
    {
        var epoch = new Time(2026, 3, 1, 12, 0, 0, scale: TimeScale.UTC);
        Dictionary<string, object> Outputs(double x, double small, Time date, object name) =>
            new() { ["x"] = x, ["v"] = new[] { 1.0, small }, ["t"] = date, ["n"] = name };
        var one = Outputs(7000.0, 1e-9, epoch, "SAT A");

        Assert.Same(one, SolverOutput.SameOf("a", one, "b", Outputs(7000.0, 1e-9, epoch, "SAT A")));

        // The last bit, in a number and in the smallest component of a vector
        var close = Outputs(System.Math.BitIncrement(7000.0), 1e-9 + 1e-15, epoch, "SAT A");
        Assert.Contains("their x differs", Refusal(close, 0.0));
        Assert.Same(one, SolverOutput.SameOf("a", one, "b", close, 1e-12));
        Assert.Contains("their v differs", Refusal(Outputs(7000.0, 1e-9 + 2e-12, epoch, "SAT A"), 1e-12));

        // The same instant in another scale, another text, an output of one form only, on either side
        Assert.Contains("their t differs", Refusal(Outputs(7000.0, 1e-9, epoch.ToTai(), "SAT A"), 1e-12));
        Assert.Contains("their n differs", Refusal(Outputs(7000.0, 1e-9, epoch, "SAT B"), 1e-12));
        var more = Outputs(7000.0, 1e-9, epoch, "SAT A");
        more["m"] = 1;
        Assert.Contains("their m differs or is in one of them only", Refusal(more, 1e-12));
        Assert.Throws<InvalidOperationException>(() => SolverOutput.SameOf("a", more, "b", one, 1e-12));

        string Refusal(Dictionary<string, object> other, double relative) =>
            Assert.Throws<InvalidOperationException>(() => SolverOutput.SameOf("a", one, "b", other, relative)).Message;
    }
}
