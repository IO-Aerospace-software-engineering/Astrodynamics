// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// What the expected number of collisions must be whatever the values of NASA are (<see cref="NasaEncountersTests"/>, <see cref="NasaCasesTests"/>):
/// the same around every body, the number of a Monte Carlo on an open orbit, the sum of its parts, and below the greatest that an unknown
/// uncertainty can give.
/// </summary>
public class ExpectedCollisionsTests
{
    private readonly ITestOutputHelper _output;

    public ExpectedCollisionsTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    public static TheoryData<int, string> Bodies
    {
        get
        {
            var data = new TheoryData<int, string>();
            foreach (int body in new[] { 10, 301, 499, 599 })
            {
                foreach (var encounter in new[] { "METOP-A", "Alfano 2", "fast", "open" })
                {
                    data.Add(body, encounter);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// An encounter about the Sun, the Moon, Mars and Jupiter: that of the Earth, its lengths multiplied by the ratio of the radii and its times so
    /// that the gravity of the other body gives the same motion. Its three probabilities are those about the Earth, which NASA's values hold.
    /// </summary>
    /// <remarks>A length, a time or a gravity of the Earth anywhere in the method would show here.</remarks>
    [Theory]
    [MemberData(nameof(Bodies))]
    public void AroundAnotherBody_TheProbabilitiesOfTheSameEncounter(int naifId, string encounter)
    {
        var (first, second, radius) = Encounter(encounter);
        var (earth, body) = ((CelestialBody)first.Observer, new CelestialBody(naifId));
        double length = body.EquatorialRadius / earth.EquatorialRadius;
        double time = System.Math.Sqrt(length * length * length * earth.GM / body.GM);

        var (firstThere, secondThere) = (Scaled(first, body, length, time), Scaled(second, body, length, time));

        var (probability, scaled, single) = AboutTheEarth.GetOrAdd(encounter, _ => Three(first, second, radius));
        var (there, scaledThere, singleThere) = Three(firstThere, secondThere, radius * length);
        Assert.Equal(1.0, there / probability, 1e-8);
        // The place of a maximum is found to a part of its width only: the two searches may stop a little apart
        Assert.Equal(1.0, scaledThere / scaled, 1e-4);
        Assert.Equal(1.0, singleThere / single, 1e-4);
        Write($"{body.Name} {encounter}: {there:E6} ({there / probability - 1.0:E1}), could reach {scaledThere:E6} ({scaledThere / scaled - 1.0:E1}), at most {singleThere:E6} ({singleThere / single - 1.0:E1})");
    }

    /// <summary>
    /// The state of each kind of uncertainty at a date is that of the two-body motion of the library, and its derivatives are the differences of it.
    /// </summary>
    [Theory]
    [InlineData(0.001, 3000.0)]
    [InlineData(0.7, -20000.0)]
    [InlineData(0.9899, 3000.0)]
    [InlineData(0.995, 3000.0)]
    [InlineData(1.0, -2500.0)]
    [InlineData(1.6, 4000.0)]
    public void TheMotionOfAnUncertainOrbit_IsThatOfTheLibrary_AndSoAreItsDerivatives(double eccentricity, double seconds)
    {
        var state = AtPerigee(eccentricity);
        var orbit = OrbitUncertainty.FromState(state);
        Assert.Equal(eccentricity * eccentricity < 0.98, orbit is EquinoctialUncertainty);

        var (read, derivatives) = Evaluated(orbit, orbit.Elements, seconds);

        var expected = state.ToStateVector(state.Epoch.AddSeconds(seconds));
        double position = (new Vector3(read[0], read[1], read[2]) - expected.Position).Magnitude() / expected.Position.Magnitude();
        double velocity = (new Vector3(read[3], read[4], read[5]) - expected.Velocity).Magnitude() / expected.Velocity.Magnitude();
        double worst = 0.0;
        for (int j = 0; j < 6; j++)
        {
            double step = 1e-5 * (orbit is EquinoctialUncertainty && j > 0 ? 1.0 : j < 3 ? state.Position.Magnitude() : state.Velocity.Magnitude());
            if (orbit is EquinoctialUncertainty && j == 0)
            {
                step = 1e-5 * System.Math.Abs(orbit.Elements[0]);
            }

            double[] up = [..orbit.Elements], down = [..orbit.Elements];
            up[j] += step;
            down[j] -= step;
            var (above, below) = (Evaluated(orbit, up, seconds).State, Evaluated(orbit, down, seconds).State);
            for (int half = 0; half < 2; half++)
            {
                // The column of the position, then that of the velocity, each against its own size
                double gap = 0.0, size = 0.0;
                for (int i = 3 * half; i < 3 * half + 3; i++)
                {
                    double difference = (above[i] - below[i]) / (2.0 * step);
                    gap += System.Math.Pow(derivatives[6 * i + j] - difference, 2);
                    size += difference * difference;
                }

                worst = System.Math.Max(worst, System.Math.Sqrt(gap / size));
            }
        }

        Assert.True(position < 1e-12 && velocity < 1e-12);
        // The differences themselves are worth less near the limit of the equinoctial elements
        Assert.True(worst < (eccentricity is > 0.98 and < 0.99 ? 1e-5 : 1e-8), $"{worst}");
        Write($"e = {eccentricity}, {seconds} s: position {position:E1}, velocity {velocity:E1}, derivatives {worst:E1}");
    }

    /// <summary>
    /// A flyby of the Earth by two objects on an open orbit, e = 1.6, that fly together at 7 cm/s: the number of collisions that a Monte Carlo of the two
    /// orbits counts over the same time, which the 2D probability misses.
    /// </summary>
    /// <remarks>The draws follow the differences of the two-body motion of the library: what they leave out of it is of 3 mm.</remarks>
    [Fact]
    public void OnAnOpenOrbit_TheMonteCarlo()
    {
        const int draws = 200_000;
        var (first, second, radius) = Encounter("open");
        var dates = ExpectedCollisions.DatesOf(Uncertain(first), Uncertain(second), radius, double.PositiveInfinity, double.PositiveInfinity);
        double start = dates.Min(), end = dates.Max();

        // The relative position every 40 s: its mean, then what each of the twelve sigmas adds to it
        int steps = (int)System.Math.Ceiling((end - start) / 40.0);
        var nodes = Enumerable.Range(0, steps + 1).Select(k => Relative(first, second, start + k * (end - start) / steps)).ToArray();
        var random = new Random(1137);
        long collisions = 0;
        var draw = new double[12];
        for (int n = 0; n < draws; n++)
        {
            for (int k = 0; k < 12; k += 2)
            {
                // Box and Muller
                double size = System.Math.Sqrt(-2.0 * System.Math.Log(1.0 - random.NextDouble()));
                (draw[k + 1], draw[k]) = System.Math.SinCos(2.0 * System.Math.PI * random.NextDouble());
                draw[k] *= size;
                draw[k + 1] *= size;
            }

            var before = Place(nodes[0], draw);
            for (int k = 1; k <= steps; k++)
            {
                var after = Place(nodes[k], draw);
                collisions += Enters(before, after, radius) ? 1 : 0;
                before = after;
            }
        }

        double counted = (double)collisions / draws, sigma = System.Math.Sqrt(counted * (1.0 - counted) / draws);
        double expected = CollisionProbability.Of(first, second, radius)!.Value, flat = CollisionProbability.Foster2D(first, second, radius)!.Value;
        Assert.True(System.Math.Abs(expected - counted) < 3.0 * sigma);
        Assert.True(counted - flat > 10.0 * sigma);
        Write($"expected {expected:E4}, Monte Carlo {counted:E4} ± {sigma:E1}, 2D {flat:E4}, from {start:F0} s to {end:F0} s");
    }

    /// <summary>
    /// METOP-A and the debris of Fengyun 1C would most probably meet 25 to 92 s before their closest approach: a burn at that approach leaves the whole
    /// probability, a burn two minutes before it none, and the two sides of a burn make the whole.
    /// </summary>
    [Fact]
    public void ABurn_KeepsTheMeetingsOfItsSide()
    {
        var (first, second, radius) = Encounter("METOP-A");
        (double Probability, TimeSystem.Time? Meeting) With(params double[] burns)
        {
            var (probability, meeting) = new EncounterProbability(first, first.Covariance, second, second.Covariance, radius,
                [..burns.Select(seconds => first.Epoch.AddSeconds(seconds))]).Compute();
            return (probability!.Value, meeting);
        }

        var whole = With();
        double meeting = (whole.Meeting!.Value - first.Epoch).TotalSeconds;
        double before = ExpectedCollisions.Of(Uncertain(first), Uncertain(second), radius, double.PositiveInfinity, 60.0).Value!.Value;
        double part = ExpectedCollisions.Of(Uncertain(first), Uncertain(second), radius, -meeting, 0.0).Value!.Value;

        Write($"{whole.Probability:E6}, meeting at {meeting:F2} s, a burn 20 s before {With(-20.0).Probability:E3}, at the meeting {part:E6}, after {With(60.0).Probability:E6}");
        Assert.InRange(meeting, -92.0, -25.0);
        Assert.Equal(whole.Probability, With(60.0).Probability, 1e-5 * whole.Probability);
        Assert.Equal(before, With(60.0).Probability, 1e-12);
        Assert.True(With(-20.0).Probability < 1e-3 * whole.Probability);
        Assert.InRange(part, 0.01 * whole.Probability, 0.99 * whole.Probability);
    }

    /// <summary>
    /// The greatest probability when the uncertainty of one object is hidden is never below the real one: both objects of the 53 encounters of NASA.
    /// </summary>
    [Fact]
    public void AnUnknownUncertainty_TheGreatestProbabilityIsNotBelowTheRealOne()
    {
        double least = double.PositiveInfinity;
        foreach (var row in NasaEncounter.Read("encounters.csv"))
        {
            var cdm = Cdm.Parse(row.Message());
            var (first, second) = (cdm.ToStateVector(CdmObjectRole.Object1), cdm.ToStateVector(CdmObjectRole.Object2));
            double radius = row["HBR_m"], probability = CollisionProbability.Of(first, second, radius)!.Value;
            foreach (var (one, other) in new[] { (first, Without(second)), (Without(first), second) })
            {
                double greatest = CollisionProbability.FrisbeeMax(one, other, radius)!.Value;
                least = System.Math.Min(least, greatest / probability);
                Assert.True(greatest >= probability, $"{row.Id}: {greatest:E3} for {probability:E3}");
            }
        }

        Write($"at least {least:F2} times the probability");
    }

    /// <summary>
    /// The greatest probability when the uncertainty of one object is hidden is the top of every line that it could lie along, read on a grid of
    /// dates and lengths: for an uncertainty so long that it bends with the orbit during the approach too, where the top lies minutes away from
    /// the closest approach, at up to twice the probability of the best line there.
    /// </summary>
    [Theory]
    [InlineData(70.0, 1.0, 1.0)]
    [InlineData(70.0, 10.0, 10.0)]
    [InlineData(70.0, 10.0, 30.0)]
    [InlineData(70.0, 30.0, 10.0)]
    [InlineData(20.0, 10.0, 10.0)]
    [InlineData(110.0, 30.0, 30.0)]
    [InlineData(160.0, 1.0, 0.5)]
    [InlineData(160.0, 10.0, 10.0)]
    public void AnUnknownUncertainty_TheGreatestProbabilityIsTheTopOfEveryLine(double crossingDegrees, double missScale, double velocityScale)
    {
        var earth = TestHelpers.EarthAtJ2000;
        var epoch = new TimeSystem.Time(2024, 3, 1, 2, 0, 0, TimeScale.TDB);
        var exact = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, epoch, Frames.Frame.ICRF).ToStateVector();
        var radial = exact.Position.Normalize();
        var normal = exact.Position.Cross(exact.Velocity).Normalize();
        var (sin, cos) = System.Math.SinCos(crossingDegrees * IO.Astrodynamics.Constants.Deg2Rad);
        var velocity = exact.Velocity * cos + radial.Cross(exact.Velocity) * sin + radial * (radial.Dot(exact.Velocity) * (1.0 - cos));
        var uncertain = ConjunctionCovarianceCase.WithRtnCovariance(new StateVector(exact.Position + (radial * 120.0 + normal * 160.0) * missScale, velocity, earth, epoch, exact.Frame),
            [80.0, 300.0, 60.0, 0.3 * velocityScale, 0.08 * velocityScale, 0.05 * velocityScale]);
        var known = Uncertain(uncertain);
        var unknown = OrbitUncertainty.FromState(exact, new Matrix(6, 6), out _);

        var dates = ExpectedCollisions.DatesOf(known, unknown, 20.0, double.PositiveInfinity, double.PositiveInfinity);
        var nodes = Enumerable.Range(0, 97).AsParallel().Select(i =>
        {
            double seconds = dates[0] + (dates[^1] - dates[0]) * i / 96.0;
            var state = new double[6];
            known.Evaluate(known.Elements, seconds, state, new double[36]);
            return Enumerable.Range(0, 10).Select(j => -1.2 + 0.2 * j)
                .Select(length => (Seconds: seconds, Length: length, Value: unknown.Towards(seconds, state.AsSpan(0, 3), System.Math.Exp(length)) is { } line
                    ? ExpectedCollisions.Survey(known, line, 20.0, double.PositiveInfinity, double.PositiveInfinity) ?? 0.0
                    : 0.0)).MaxBy(node => node.Value);
        }).ToList();
        var top = nodes.MaxBy(node => node.Value);
        double greatest = CollisionProbability.FrisbeeMax(uncertain, exact, 20.0)!.Value;

        double closest = nodes.MinBy(node => System.Math.Abs(node.Seconds)).Value;
        Write($"{crossingDegrees:F0}°, miss ×{missScale}, velocity ×{velocityScale}: {greatest:E4}, the grid {top.Value:E4} at {top.Seconds:F0} s and {top.Length:F1}, {closest:E4} at the closest approach");
        Assert.InRange(greatest / top.Value, 0.98, 1.1);
    }

    /// <summary>
    /// Two uncertainties of hundreds of kilometres along the orbits, where a date read from a far one does not settle: the whole approach is
    /// counted, as by a plain sum over it and by the 1740 meetings in 100 million draws of the long validation (72 h, 30 times the covariance).
    /// </summary>
    [Fact]
    public void ALongUncertainty_TheWholeApproachIsCounted()
    {
        const double radius = 500.0;
        var earth = new ConjunctionCovarianceCase().Earth;
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(72.0);
        var (first, second) = ConjunctionCovarianceCase.Pair(earth, start, tca);
        var crafts = new[] { first, second }.Select((orbit, i) => ConjunctionCovarianceCase.NewSpacecraft(-6811 - i,
            ConjunctionCovarianceCase.WithRtnCovariance(orbit, [3000.0, 3000.0, 3000.0, 3.0, 3.0, 3.0]))).ToArray();
        foreach (var craft in crafts)
        {
            craft.Propagate(new Window(start, tca.AddHours(1.0)), new PropagationOptions { ThirdBodies = [earth] });
        }

        var encounter = ConjunctionAssessment.Analyze(crafts[0], crafts[1], new Window(tca.AddMinutes(-20.0), tca.AddMinutes(20.0)),
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius });
        double probability = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
        double sum = Sum(Uncertain(encounter.ProtectedState), Uncertain(encounter.SecondaryState), radius, 5.0);

        Write($"{probability:E4}, the sum over the approach {sum:E4}");
        Assert.Equal(sum, probability, 1e-4 * sum);
        Assert.InRange(probability, 1.6344e-5, 1.8504e-5);
    }

    /// <summary>
    /// What is read at a date depends on that date alone, whatever the dates read before it: on the encounters of NASA, each uncertainty as it
    /// is and made longer, read from near dates from the closest approach outwards, and in any order from the dates of the scan.
    /// </summary>
    [Fact]
    public void ADate_IsReadTheSameFromAnywhere()
    {
        double worst = 0.0;
        int read = 0;
        foreach (var row in NasaEncounter.Read("encounters.csv"))
        {
            var cdm = Cdm.Parse(row.Message());
            var (first, second) = (Uncertain(cdm.ToStateVector(CdmObjectRole.Object1)), Uncertain(cdm.ToStateVector(CdmObjectRole.Object2)));
            foreach (double scale in new[] { 1.0, 20.0 })
            {
                var (one, other) = (first.Scaled(scale), second.Scaled(scale));
                var dates = ExpectedCollisions.DatesOf(one, other, row["HBR_m"], double.PositiveInfinity, double.PositiveInfinity);
                var fine = dates.Zip(dates.Skip(1)).SelectMany(pair => Enumerable.Range(0, 5).Select(i => pair.First + (pair.Second - pair.First) * i / 5.0)).ToList();
                var (near, far) = (new CollisionRate(one, other, row["HBR_m"]), new CollisionRate(one, other, row["HBR_m"]));
                var values = Outwards(near, fine);
                Outwards(far, dates);
                double least = values.Values.Min();
                for (int i = 0; i < fine.Count; i++)
                {
                    double date = fine[i * 29 % fine.Count], value = far.Read(date);
                    if (System.Math.Min(value, values[date]) < least + 60.0)
                    {
                        worst = System.Math.Max(worst, System.Math.Abs(value - values[date]));
                        read++;
                    }
                }
            }
        }

        Write($"{read} dates, {worst:E2} at most on the logarithm of the density");
        Assert.True(read > 500);
        Assert.InRange(worst, 0.0, 1e-3);
    }

    /// <summary>
    /// The greatest probability with one uncertainty only, when the last digit of the states moves: of the encounters of NASA, those where the
    /// uncertainty is so long and narrow that the rounding of its covariance hid the top.
    /// </summary>
    [Theory]
    [InlineData("000025994_conj_000026980", true)]
    [InlineData("000032060_conj_000035644", true)]
    [InlineData("000043613_conj_000050710", true)]
    [InlineData("000043613_conj_000052010", false)]
    public void AnUnknownUncertainty_TheLastDigitOfTheStatesDoesNotCount(string encounter, bool firstIsKnown)
    {
        var row = NasaEncounter.Read("encounters.csv").First(candidate => candidate.Id.StartsWith(encounter, StringComparison.Ordinal));
        var cdm = Cdm.Parse(row.Message());
        var values = Enumerable.Range(0, 3).Select(seed =>
        {
            var random = new Random(seed);
            double Moved(double value) => value * (1.0 + 1e-15 * (2.0 * random.NextDouble() - 1.0));
            StateVector Read(CdmObjectRole role)
            {
                var state = cdm.ToStateVector(role);
                return new StateVector(new Vector3(Moved(state.Position.X), Moved(state.Position.Y), Moved(state.Position.Z)),
                    new Vector3(Moved(state.Velocity.X), Moved(state.Velocity.Y), Moved(state.Velocity.Z)), state.Observer, state.Epoch, state.Frame, state.Covariance);
            }

            var (first, second) = (Read(CdmObjectRole.Object1), Read(CdmObjectRole.Object2));
            return firstIsKnown ? CollisionProbability.FrisbeeMax(first, Without(second), row["HBR_m"])!.Value : CollisionProbability.FrisbeeMax(Without(first), second, row["HBR_m"])!.Value;
        }).ToList();

        Write($"{encounter}: {values[0]:E6}, {values.Max() / values.Min() - 1.0:E2} between the draws");
        Assert.Equal(values.Min(), values.Max(), 1e-5 * values.Max());
    }

    /// <summary>
    /// The top of such an uncertainty is real: on one of these encounters of NASA, the collisions along that line, counted one by one in draws of
    /// the two orbits that share nothing with the search but the motion.
    /// </summary>
    [Fact]
    public void AnUnknownUncertainty_TheTopOfANarrowOne_IsThatOfTheMonteCarlo()
    {
        const int draws = 60_000;
        const double step = 5.0, top = 230.9, length = 0.11;
        var row = NasaEncounter.Read("encounters.csv").First(candidate => candidate.Id.StartsWith("000043613_conj_000050710", StringComparison.Ordinal));
        var cdm = Cdm.Parse(row.Message());
        var (first, second, radius) = (cdm.ToStateVector(CdmObjectRole.Object1), cdm.ToStateVector(CdmObjectRole.Object2), row["HBR_m"]);
        double greatest = CollisionProbability.FrisbeeMax(first, Without(second), radius)!.Value;

        var (known, exact) = (Uncertain(first), OrbitUncertainty.FromState(Without(second)));
        var dates = ExpectedCollisions.DatesOf(known, exact, radius, double.PositiveInfinity, double.PositiveInfinity);
        var place = new double[6];
        known.Evaluate(known.Elements, top, place, new double[36]);
        var unknown = exact.Towards(top, place.AsSpan(0, 3), System.Math.Exp(length));
        int steps = (int)((dates[^1] - dates[0]) / step);
        int collisions = Enumerable.Range(0, 24).AsParallel().Sum(part =>
        {
            var random = new Random(1137 + part);
            var (one, other, state1, state2, derivatives) = (new double[6], new double[6], new double[6], new double[6], new double[36]);
            int count = 0;
            void Draw(OrbitUncertainty orbit, double[] elements)
            {
                orbit.Elements.CopyTo(elements, 0);
                for (int k = 0; k < 6; k++)
                {
                    double normal = System.Math.Sqrt(-2.0 * System.Math.Log(1.0 - random.NextDouble())) * System.Math.Cos(2.0 * System.Math.PI * random.NextDouble());
                    for (int i = 0; i < 6; i++)
                    {
                        elements[i] += orbit.Root[6 * i + k] * normal;
                    }
                }
            }

            Vector3 Between(double seconds)
            {
                known.Evaluate(one, seconds, state1, derivatives);
                unknown.Evaluate(other, seconds, state2, derivatives);
                return new Vector3(state2[0] - state1[0], state2[1] - state1[1], state2[2] - state1[2]);
            }

            for (int n = 0; n < draws / 24; n++)
            {
                Draw(known, one);
                Draw(unknown, other);
                var before = Between(dates[0]);
                for (int k = 1; k <= steps; k++)
                {
                    double from = dates[0] + (k - 1) * step;
                    var after = Between(from + step);

                    // The way bends by less than 100 m in a step: again by steps that it is straight in, when it comes near
                    if (Enters(before, after, 200.0) || before.Magnitude() <= 200.0)
                    {
                        for (int i = 1; i <= 50; i++)
                        {
                            var next = Between(from + step * i / 50.0);
                            count += Enters(before, next, radius) ? 1 : 0;
                            before = next;
                        }
                    }

                    before = after;
                }
            }

            return count;
        });

        double counted = (double)collisions / draws, sigma = System.Math.Sqrt(counted / draws);
        Write($"{greatest:E4}, Monte Carlo {counted:E4} ± {sigma:E1}, at {(second.Velocity - first.Velocity).Magnitude():F1} m/s");
        Assert.InRange(greatest, counted - 3.0 * sigma, counted + 3.0 * sigma);
    }

    // The dates read from the closest approach outwards, each kept
    private static Dictionary<double, double> Outwards(CollisionRate rate, IEnumerable<double> dates, Action<double> read = null)
    {
        var values = new Dictionary<double, double>();
        foreach (double date in dates.OrderBy(System.Math.Abs))
        {
            values[date] = rate.Read(date);
            rate.Keep(date);
            read?.Invoke(date);
        }

        return values;
    }

    // The collisions over the approach by a plain sum
    private static double Sum(OrbitUncertainty first, OrbitUncertainty second, double radius, double step)
    {
        var dates = ExpectedCollisions.DatesOf(first, second, radius, double.PositiveInfinity, double.PositiveInfinity);
        var rate = new CollisionRate(first, second, radius);
        double sum = 0.0;
        Outwards(rate, Enumerable.Range(0, (int)((dates[^1] - dates[0]) / step)).Select(i => dates[0] + i * step), _ => sum += rate.IsSettled ? step * rate.Flow() : 0.0);
        return sum;
    }

    private static readonly ConcurrentDictionary<string, (double Probability, double Scaled, double Single)> AboutTheEarth = new();

    private static (double, double, double) Three(StateVector first, StateVector second, double radius) => (CollisionProbability.Of(first, second, radius)!.Value,
        CollisionProbability.ScaledMax(first, second, radius)!.Value, CollisionProbability.FrisbeeMax(first, Without(second), radius)!.Value);

    private static OrbitUncertainty Uncertain(StateVector state) => OrbitUncertainty.FromState(state, state.Covariance!.Value, out _);

    private static Vector3[] Relative(StateVector first, StateVector second, double seconds)
    {
        Vector3 At(StateVector state) => state.ToStateVector(state.Epoch.AddSeconds(seconds)).Position;
        var terms = new List<Vector3> { At(second) - At(first) };
        foreach (var (state, side) in new[] { (first, -1.0), (second, 1.0) })
        {
            for (int i = 0; i < 6; i++)
            {
                var step = new double[6];
                step[i] = System.Math.Sqrt(state.Covariance!.Value.Get(i, i));
                var up = At(Moved(state, step));
                step[i] = -step[i];
                terms.Add((up - At(Moved(state, step))) * (0.5 * side));
            }
        }

        return [..terms];
    }

    private static Vector3 Place(Vector3[] node, double[] draw)
    {
        var (x, y, z) = (node[0].X, node[0].Y, node[0].Z);
        for (int i = 0; i < 12; i++)
        {
            x += draw[i] * node[i + 1].X;
            y += draw[i] * node[i + 1].Y;
            z += draw[i] * node[i + 1].Z;
        }

        return new Vector3(x, y, z);
    }

    // Whether the straight way from a place outside the sphere goes into it
    private static bool Enters(in Vector3 from, in Vector3 to, double radius)
    {
        double start = from.Dot(from);
        if (start <= radius * radius)
        {
            return false;
        }

        var way = to - from;
        double share = System.Math.Clamp(-from.Dot(way) / way.Dot(way), 0.0, 1.0);
        var nearest = from + way * share;
        return nearest.Dot(nearest) < radius * radius;
    }

    private static (StateVector, StateVector, double) Encounter(string name)
    {
        if (name == "open")
        {
            var state = AtPerigee(1.6);
            double[] sigmas = [80.0, 150.0, 60.0, 0.15, 0.1, 0.12];
            return (WithSigmas(state, sigmas), WithSigmas(Moved(state, [30.0, -20.0, 50.0, 0.05, 0.02, -0.04]), sigmas), 60.0);
        }

        if (name.StartsWith("Alfano"))
        {
            var row = NasaEncounter.Read("alfano.csv")[int.Parse(name.Split(' ')[1]) - 1];
            return (NasaCasesTests.State(row, 1), NasaCasesTests.State(row, 2), row["HBR_m"]);
        }

        var message = name == "fast" ? NasaEncounter.Read("messages.csv")[2] : NasaEncounter.Read("messages.csv").Single(r => r.Name1 == name);
        var cdm = Cdm.Parse(message.Message());
        return (cdm.ToStateVector(CdmObjectRole.Object1), cdm.ToStateVector(CdmObjectRole.Object2), message["HBR_m"]);
    }

    private static StateVector Scaled(StateVector state, CelestialBody body, double length, double time)
    {
        var covariance = state.Covariance!.Value;
        var terms = new double[6, 6];
        double Scale(int i) => i < 3 ? length : length / time;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                terms[i, j] = covariance.Get(i, j) * Scale(i) * Scale(j);
            }
        }

        return new StateVector(state.Position * length, state.Velocity * (length / time), body, state.Epoch, state.Frame, new Matrix(terms));
    }

    private static StateVector Without(StateVector state) => new(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame);

    private static StateVector Moved(StateVector state, double[] by) => new(state.Position + new Vector3(by[0], by[1], by[2]),
        state.Velocity + new Vector3(by[3], by[4], by[5]), state.Observer, state.Epoch, state.Frame);

    private static StateVector WithSigmas(StateVector state, double[] sigmas)
    {
        var terms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            terms[i, i] = sigmas[i] * sigmas[i];
        }

        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, new Matrix(terms));
    }

    // 1000 s after the perigee of an inclined orbit, at 7000 km
    private static StateVector AtPerigee(double eccentricity)
    {
        var earth = PlanetsAndMoonsEarth;
        const double perigee = 7.0e6;
        double speed = System.Math.Sqrt(earth.GM * (1.0 + eccentricity) / perigee);
        var direction = new Vector3(0.1, 0.8, 0.6).Normalize();
        var across = new Vector3(0.9, 0.2, 0.3).Cross(direction).Normalize();
        var state = new StateVector(direction * perigee, across * speed, earth, TimeSystem.Time.J2000Tdb.ConvertTo(TimeSystem.TimeScale.TT), Frames.Frame.ICRF);
        return state.ToStateVector(state.Epoch.AddSeconds(1000.0));
    }

    private static CelestialBody PlanetsAndMoonsEarth => SolarSystemObjects.PlanetsAndMoons.EarthBody;

    private static (double[] State, double[] Derivatives) Evaluated(OrbitUncertainty orbit, double[] elements, double seconds)
    {
        var (state, derivatives) = (new double[6], new double[36]);
        orbit.Evaluate(elements, seconds, state, derivatives);
        return (state, derivatives);
    }

    private void Write(FormattableString text) => _output.WriteLine(text.ToString(CultureInfo.InvariantCulture));
}
