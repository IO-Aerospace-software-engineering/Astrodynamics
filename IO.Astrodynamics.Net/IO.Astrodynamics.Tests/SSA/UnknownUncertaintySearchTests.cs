// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Ssa;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The search of the greatest probability when the uncertainty of one object alone is known (<see cref="UnknownUncertaintySearch"/>), on the real
/// encounters of NASA: against every line that the other uncertainty could lie along, read on a dense grid of dates and lengths.
/// </summary>
public class UnknownUncertaintySearchTests
{
    private readonly ITestOutputHelper _output;

    public UnknownUncertaintySearchTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // One encounter of NASA, the uncertainty of one of its objects hidden
    private sealed record Hidden(string Id, OrbitUncertainty Known, OrbitUncertainty Unknown, double Radius)
    {
        internal IReadOnlyList<double> Dates { get; } =
            ExpectedCollisions.DatesOf(Known, Unknown, Radius, double.PositiveInfinity, double.PositiveInfinity);

        internal ApproachSpan Approach => new(Dates[0], Dates[^1]);

        internal double Search(double floor = 0.0) => new UnknownUncertaintySearch(Known, Unknown, Radius).Run(floor).Value!.Value;

        private OrbitUncertainty Line(double seconds, double length)
        {
            var place = new double[6];
            Known.Evaluate(Known.Elements, seconds, place, new double[36]);
            return Unknown.Towards(seconds, place.AsSpan(0, 3), System.Math.Exp(length));
        }

        private double Survey(double seconds, double length) =>
            Line(seconds, length) is { } line ? ExpectedCollisions.Survey(Known, line, Radius, Approach) ?? 0.0 : 0.0;

        // The top of every line: 97 even dates and those of the scan, seven lengths each, then the five best followed step by step
        internal (double Value, double Seconds, double Length) Densely()
        {
            var (from, to) = Approach;
            var nodes = Enumerable.Range(0, 97).Select(i => from + (to - from) * i / 96.0).Concat(Dates)
                .SelectMany(seconds => Enumerable.Range(-3, 7).Select(j => (Value: Survey(seconds, 0.5 * j), Seconds: seconds, Length: 0.5 * j))).ToList();
            return nodes.OrderByDescending(node => node.Value).Take(5).Select(node =>
            {
                double step = System.Math.Min((to - from) / 192.0, 0.3 * System.Math.Abs(node.Seconds) + 1.0), longer = 0.25;
                for (int k = 0; k < 12; k++)
                {
                    var beside = Enumerable.Range(0, 9).Where(i => i != 4)
                        .Select(i => (Seconds: System.Math.Clamp(node.Seconds + (i / 3 - 1) * step, from, to), Length: System.Math.Clamp(node.Length + (i % 3 - 1) * longer, -1.5, 1.5)))
                        .Select(next => (Value: Survey(next.Seconds, next.Length), next.Seconds, next.Length)).MaxBy(next => next.Value);
                    (node, step, longer) = beside.Value > node.Value ? (beside, step, longer) : (node, 0.5 * step, 0.5 * longer);
                }

                return (Value: ExpectedCollisions.Of(Known, Line(node.Seconds, node.Length), Radius, Approach).Value ?? 0.0, node.Seconds, node.Length);
            }).MaxBy(node => node.Value);
        }
    }

    private static IEnumerable<Hidden> Encounters()
    {
        foreach (var row in NasaEncounter.Read("encounters.csv"))
        {
            var cdm = Cdm.Parse(row.Message());
            var states = new[] { cdm.ToStateVector(CdmObjectRole.Object1), cdm.ToStateVector(CdmObjectRole.Object2) };
            for (int known = 0; known < 2; known++)
            {
                yield return new Hidden($"{row.Id}/{known + 1}", OrbitUncertainty.FromState(states[known], states[known].Covariance!.Value, out _).Alone(),
                    OrbitUncertainty.FromState(states[1 - known]), row["HBR_m"]);
            }
        }
    }

    private void Compare(IReadOnlyCollection<Hidden> encounters)
    {
        var results = new ConcurrentBag<(double Gap, string Line)>();
        Parallel.ForEach(encounters, new ParallelOptions { MaxDegreeOfParallelism = System.Math.Min(4, Environment.ProcessorCount) }, encounter =>
        {
            double value = encounter.Search();
            var top = encounter.Densely();
            double gap = value / top.Value - 1.0;
            results.Add((gap, string.Create(CultureInfo.InvariantCulture,
                $"{encounter.Id}: {value:E4}, {gap:P2} from the dense reading at {top.Seconds:F0} s and {top.Length:F2}")));
        });
        foreach (var (_, line) in results.OrderBy(result => result.Gap))
        {
            _output.WriteLine(line);
        }

        Assert.Equal(encounters.Count, results.Count);
        Assert.All(results, result => Assert.True(result.Gap > -0.03, result.Line));
    }

    // A greater one found elsewhere leaves the value as it is when it could still be exceeded
    private static void CompareWithAFloorJustBelow(IReadOnlyCollection<Hidden> encounters) =>
        Parallel.ForEach(encounters, new ParallelOptions { MaxDegreeOfParallelism = System.Math.Min(4, Environment.ProcessorCount) }, encounter =>
        {
            double value = encounter.Search(), again = encounter.Search(0.99 * value);
            Assert.True(again >= 0.99 * value, $"{encounter.Id}: {again:E4} for {value:E4}");
        });

    // Those that the search is the hardest on: the four that the first one missed, by 11 to 43 %, which trusted an estimate (#1137), and
    // the four that are the highest above their grid at the distances, by 1.36 to 1.70 times
    private static readonly string[] Hardest =
    [
        "000048901_conj_000048903_20211219_182317_20211217_232706/1",
        "000048901_conj_000048903_20211219_182317_20211217_232706/2",
        "000043613_conj_000052010_20230626_062628_20230619_143324/2",
        "000040115_conj_000030660_20230721_100115_20230720_061903/2",
        "000043613_conj_000050710_20220204_133038_20220130_150419/1",
        "000040115_conj_000030660_20230721_100115_20230720_061903/1",
        "000043613_conj_000051418_20220204_181230_20220129_152147/1",
        "000025994_conj_000026980_20220928_223445_20220924_220647/1"
    ];

    private static List<Hidden> TheHardest(int first, int count)
    {
        var ids = Hardest.Skip(first).Take(count).ToList();
        var encounters = Encounters().Where(encounter => ids.Contains(encounter.Id)).ToList();
        Assert.Equal(count, encounters.Count);
        return encounters;
    }

    /// <summary>
    /// The four encounters of NASA that a search on an estimate missed; all of them are in the long validation.
    /// </summary>
    [Fact]
    public void TheHardestEncountersOfNasa_TheGreatestProbabilityIsTheTopOfEveryLine() => Compare(TheHardest(0, 4));

    /// <summary>
    /// The four that are the highest above their grid are not given up for a floor just below them.
    /// </summary>
    [Fact]
    public void TheHighestAboveTheirGrid_AreNotGivenUp() => CompareWithAFloorJustBelow(TheHardest(4, 4));

    /// <summary>
    /// Searches at the same time, each with a floor of its own: each one gives what it gives alone.
    /// </summary>
    [Fact]
    public void SearchesAtTheSameTime_EachWithItsFloor_GiveWhatTheyGiveAlone()
    {
        var encounters = Encounters().Where(encounter => Hardest.Contains(encounter.Id)).Take(4).ToList();
        var alone = encounters.Select(encounter => encounter.Search()).ToList();

        // One out of two with a floor that gives it up
        var together = new double[16];
        Parallel.For(0, together.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            together[i] = encounters[i / 2 % 4].Search(i % 2 == 0 ? 0.0 : 1.0e6));

        for (int i = 0; i < together.Length; i += 2)
        {
            Assert.Equal(alone[i / 2 % 4], together[i]);
            Assert.True(together[i + 1] < 0.5 * alone[i / 2 % 4], $"{together[i + 1]:E3} for {alone[i / 2 % 4]:E3}");
        }
    }

    /// <summary>
    /// A floor far above an encounter gives its search up after its first grid, and never raises its value.
    /// </summary>
    [Fact]
    public void AFloorFarAbove_GivesTheSearchUpEarly()
    {
        var encounter = Encounters().First(hidden => hidden.Id == Hardest[0]);
        var whole = new UnknownUncertaintySearch(encounter.Known, encounter.Unknown, encounter.Radius);
        var given = new UnknownUncertaintySearch(encounter.Known, encounter.Unknown, encounter.Radius);

        double value = whole.Run().Value!.Value, lower = given.Run(1.0e3 * value).Value!.Value;

        Assert.True(lower <= value);
        Assert.True(given.Surveys < whole.Surveys, $"{given.Surveys} surveys for {whole.Surveys}");
        Assert.Equal(0, given.Estimates);
    }

    /// <summary>
    /// Every encounter of NASA, each object hidden in turn.
    /// </summary>
    [LongValidationFact]
    [Trait("Category", "LongValidation")]
    public void TheEncountersOfNasa_TheGreatestProbabilityIsTheTopOfEveryLine()
    {
        var encounters = Encounters().ToList();
        Compare(encounters);
        CompareWithAFloorJustBelow(encounters);
    }
}
