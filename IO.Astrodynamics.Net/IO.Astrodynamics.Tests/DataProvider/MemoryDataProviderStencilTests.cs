// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using BigInteger = System.Numerics.BigInteger;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.DataProvider;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The read of a <see cref="MemoryDataProvider"/> between its entries (#859, decided by S. Guillet, 2026-12-05): the
/// 8 states nearest to the epoch by their own epochs, of a near-coincident pair the farther one left out, the rule of the
/// stored states of a spacecraft (#742, <see cref="PropagatedEphemeris.StencilSpacingFraction"/>). The reference is SGP4
/// (CSPICE <c>evsgp4_c</c>) at the instant read, the states added being its own states, as in #742's measurement; the reads
/// without a near pair are compared bit for bit with the public <see cref="Lagrange.Interpolate(StateVector[], Time, int)"/>
/// of the entries, the read before 11.3.0, and that public method, unchanged, with the exact Lagrange polynomial through
/// its 8 nearest states, computed in rational arithmetic. The providers are instances read directly: no test of this
/// process sets the global provider (#631).
/// </summary>
public class MemoryDataProviderStencilTests
{
    private readonly ITestOutputHelper _output;

    public MemoryDataProviderStencilTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // The ISS of #742: its SGP4 states every 60 s over one hour from the TDB epoch of the TLE
    private static readonly Tle Iss = new("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

    private static readonly Time Start = Iss.Epoch.ToTdb();

    private static StateVector Sgp4(in Time epoch) => Iss.ToStateVector(epoch).ToFrame(Frame.ICRF).ToStateVector();

    private static StateVector[] Grid() => Enumerable.Range(0, 61).Select(i => Sgp4(Start.AddSeconds(60.0 * i))).ToArray();

    private const int TargetId = -8590;

    private static readonly Barycenter SolarSystemBarycenter = new(0);

    private static readonly Spacecraft Target = new(TargetId, "MDPSTENCIL", 1000.0, Sgp4(Start));

    // A provider that holds the states, each under its own epoch
    private static MemoryDataProvider Holding(IEnumerable<StateVector> states)
    {
        var provider = new MemoryDataProvider();
        foreach (var state in states) provider.AddStateVector(TargetId, state.Epoch, state);
        return provider;
    }

    // The state as stored: the provider's state of the target about the barycentre, whose own state is zero
    private static StateVector Read(MemoryDataProvider provider, in Time epoch) =>
        provider.GetEphemeris(epoch, Target, SolarSystemBarycenter, Frame.ICRF, Aberration.None);

    private static void AssertSameState(StateVector expected, StateVector actual, string what)
    {
        Assert.True(expected.Position == actual.Position && expected.Velocity == actual.Velocity,
            $"{what}: {(actual.Position - expected.Position).Magnitude():E3} m, {(actual.Velocity - expected.Velocity).Magnitude():E3} m/s");
    }

    // The bounds of StoredStateStencilTests, twice the worst of its reads against SGP4 over Linux x64, Windows x64 and macOS
    // arm64 (CI run 46534531126, 2026-11-30): the reads of this provider are those of the stored states of a spacecraft
    // holding the same states, bit for bit (asserted below), so the measurement of #742 holds for them. Measured here on
    // Linux x64, Windows x64 and macOS arm64 at most 8.674e-4 m and 1.007e-6 m/s, the pair at the end, within half the bounds
    // (CI run 47551949473, 2026-12-05); before #859, 5.116e3 m
    private const double Position = 1.8e-3;
    private const double Velocity = 2.1e-6;

    /// <summary>
    /// The configurations of #742: the ISS's SGP4 states every 60 s over one hour, plus one 11 ticks or 100 µs after the
    /// last, 11 ticks after the state at +1800 s, and 11 ticks after the first. Read every second within 120 s of the pair
    /// and between the two states of the pair: within <see cref="Position"/> of SGP4, bit for bit the read of a spacecraft
    /// that stores the same states, the reads before the pair those of the states without the extra one; a read at either
    /// state returns it.
    /// </summary>
    [Theory]
    [InlineData(-8591, 3600.0, 0.0000011)]
    [InlineData(-8592, 3600.0, 0.0001)]
    [InlineData(-8593, 1800.0, 0.0000011)]
    [InlineData(-8594, 0.0, 0.0000011)]
    public void NearPair_ReadsSgp4(int naifId, double at, double delta)
    {
        var grid = Grid();
        var paired = grid.Single(x => x.Epoch == Start.AddSeconds(at));
        var extra = Sgp4(paired.Epoch.AddSeconds(delta));
        var provider = Holding(grid.Append(extra));
        var without = Holding(grid);
        var spacecraft = new Spacecraft(naifId, $"MDPSTENCIL{-naifId}", 1000.0, grid[0]);
        spacecraft.AddPropagatedStates(grid.Append(extra).OrderBy(x => x.Epoch).ToArray());

        double position = 0.0, velocity = 0.0;
        var epochs = new List<Time>();
        for (double s = System.Math.Max(0.0, at - 120.0); s <= System.Math.Min(3600.0, at + 120.0); s += 1.0)
            epochs.Add(Start.AddSeconds(s));
        foreach (double q in new[] { 0.25, 0.5, 0.75 })
            epochs.Add(paired.Epoch.AddSeconds(q * delta));

        foreach (var epoch in epochs)
        {
            var read = Read(provider, epoch);
            AssertSameState(spacecraft.GetEphemeris(epoch, spacecraft.PropagatedStates[0].Observer, Frame.ICRF, Aberration.None), read,
                $"the spacecraft at {epoch}");
            if (epoch <= paired.Epoch) AssertSameState(Read(without, epoch), read, $"without the extra state at {epoch}");
            var sgp4 = Sgp4(epoch);
            Assert.True(double.IsFinite(read.Position.X) && double.IsFinite(read.Velocity.X));
            position = System.Math.Max(position, (read.Position - sgp4.Position).Magnitude());
            velocity = System.Math.Max(velocity, (read.Velocity - sgp4.Velocity).Magnitude());
        }

        AssertSameState(extra, Read(provider, extra.Epoch), "the extra state");
        AssertSameState(paired, Read(provider, paired.Epoch), "its pair");
        _output.WriteLine($"MEASURE #859 near pair at +{at} s, {delta:E2} s: {position:E3} m, {velocity:E3} m/s");
        Assert.True(position <= Position, $"{position:E3} m");
        Assert.True(velocity <= Velocity, $"{velocity:E3} m/s");
    }

    /// <summary>
    /// Three states one tick apart at the end, as instants (TAI ticks: two TDB labels one tick apart can be one instant,
    /// #512, and so one key): both later ones left out of the reads before them, each returned at its epoch.
    /// </summary>
    [Fact]
    public void OneTickCluster_IsLeftOut()
    {
        var grid = Grid();
        var last = grid[^1].Epoch.ToTai();
        var cluster = new[] { Sgp4(last.Add(TimeSpan.FromTicks(1))), Sgp4(last.Add(TimeSpan.FromTicks(2))) };
        Assert.True(cluster[0].Epoch > grid[^1].Epoch && cluster[1].Epoch > cluster[0].Epoch);
        var provider = Holding(grid.Concat(cluster));
        var without = Holding(grid);
        for (int s = 3480; s < 3600; s++)
        {
            var epoch = Start.AddSeconds(s);
            AssertSameState(Read(without, epoch), Read(provider, epoch), $"+{s} s");
        }

        foreach (var state in cluster.Append(grid[^1]))
            AssertSameState(state, Read(provider, state.Epoch), $"the state at {state.Epoch}");
    }

    // Reads of the entries around each state: at it, a microsecond on each side, at the midpoints and the thirds of the gaps
    // (ties of the distances at the midpoints), and every 7 s
    private static IEnumerable<Time> EpochsAround(IReadOnlyList<StateVector> states)
    {
        for (int i = 0; i < states.Count; i++)
        {
            yield return states[i].Epoch;
            if (i > 0) yield return states[i].Epoch.AddSeconds(-1e-6);
            if (i + 1 < states.Count)
            {
                yield return states[i].Epoch.AddSeconds(1e-6);
                var gap = states[i + 1].Epoch - states[i].Epoch;
                yield return states[i].Epoch + gap / 2;
                yield return states[i].Epoch + gap / 3;
                yield return states[i + 1].Epoch - gap / 3;
            }
        }

        for (double s = 0.0; s <= (states[^1].Epoch - states[0].Epoch).TotalSeconds; s += 7.0)
            yield return states[0].Epoch.AddSeconds(s);
    }

    /// <summary>
    /// Entries without a near pair (the 60 s grid, the grid with a state 5 s after the last, beyond a twentieth of the
    /// mean spacing, and states at random steps of 20 to 60 s), read bit for bit as the public
    /// <see cref="Lagrange.Interpolate(StateVector[], Time, int)"/> of the entries, the read before 11.3.0; and so are
    /// entries added under epochs 0.3 s after their own, in the same order, whose reads interpolate the states by their own
    /// epochs, a read at an entry's epoch returning that entry.
    /// </summary>
    [Fact]
    public void WithoutNearPair_ReadsAsBefore()
    {
        var grid = Grid();
        var random = new Random(859);
        double t = 0.0;
        var randomSteps = new List<StateVector>();
        while (t < 3600.0)
        {
            randomSteps.Add(Sgp4(Start.AddSeconds(t)));
            t += 20.0 + 40.0 * random.NextDouble();
        }

        int reads = 0;
        foreach (var (states, name) in new[]
                 {
                     (grid, "the grid"), (grid.Append(Sgp4(Start.AddSeconds(3605.0))).ToArray(), "a state 5 s after the last"),
                     (randomSteps.ToArray(), "random steps")
                 })
        {
            var provider = Holding(states);
            foreach (var epoch in EpochsAround(states))
            {
                AssertSameState(Lagrange.Interpolate(states, epoch), Read(provider, epoch), $"{name} at {epoch}");
                reads++;
            }
        }

        // Keys 0.3 s after the states' own epochs: the reads between the keys as the former one, the reads at a key the entry
        var shifted = new MemoryDataProvider();
        foreach (var state in grid) shifted.AddStateVector(TargetId, state.Epoch.AddSeconds(0.3), state);
        foreach (var epoch in EpochsAround(grid).Where(x => x > grid[0].Epoch.AddSeconds(0.3)))
        {
            var key = grid.FirstOrDefault(x => x.Epoch.AddSeconds(0.3) == epoch);
            AssertSameState(key ?? Lagrange.Interpolate(grid, epoch), Read(shifted, epoch), $"shifted keys at {epoch}");
            reads++;
        }

        _output.WriteLine($"{reads} reads bit for bit");
    }

    /// <summary>
    /// A read after an add reads the states added since the last read: the sorted states the first read built are dropped
    /// by the add. A read near +1800 s, then a state added 11 ticks after it (a near pair), then a state 60 s before the
    /// first: each read after an add is bit for bit that of a fresh provider holding every state added so far, and differs
    /// from the read before the add. The reads after the last add from several threads at once, each building the sorted
    /// states or taking those another published, are bit for bit the sequential reads.
    /// </summary>
    [Fact]
    public void ReadAfterAdd_ReadsTheAddedStates()
    {
        var grid = Grid();
        var provider = Holding(grid);
        var added = new List<StateVector>(grid);
        var nearPair = Start.AddSeconds(1830.0);
        var nearStart = Start.AddSeconds(10.0);
        var beforePair = Read(provider, nearPair);
        var beforeStart = Read(provider, nearStart);

        var extra = Sgp4(grid[30].Epoch.Add(TimeSpan.FromTicks(11)));
        provider.AddStateVector(TargetId, extra.Epoch, extra);
        added.Add(extra);
        var afterPair = Read(provider, nearPair);
        AssertSameState(Read(Holding(added), nearPair), afterPair, "after the near pair's add");
        Assert.False(afterPair.Position == beforePair.Position, "the near pair's add did not reach the read");

        var earlier = Sgp4(Start.AddSeconds(-60.0));
        provider.AddStateVector(TargetId, earlier.Epoch, earlier);
        added.Add(earlier);
        var afterStart = Read(provider, nearStart);
        AssertSameState(Read(Holding(added), nearStart), afterStart, "after the earlier state's add");
        Assert.False(afterStart.Position == beforeStart.Position, "the earlier state's add did not reach the read");
        AssertSameState(earlier, Read(provider, earlier.Epoch), "the earlier state");

        // Concurrent reads after an add, the sorted states not built yet
        var last = Sgp4(Start.AddSeconds(3660.0));
        provider.AddStateVector(TargetId, last.Epoch, last);
        added.Add(last);
        var fresh = Holding(added);
        var epochs = Enumerable.Range(0, 256).Select(i => Start.AddSeconds(-59.5 + 14.5 * i)).ToArray();
        var concurrent = new StateVector[epochs.Length];
        System.Threading.Tasks.Parallel.For(0, epochs.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => concurrent[i] = Read(provider, epochs[i]));
        for (int i = 0; i < epochs.Length; i++) AssertSameState(Read(fresh, epochs[i]), concurrent[i], $"concurrent read at {epochs[i]}");
    }

    /// <summary>
    /// Two states of one epoch (that of the grid state at +1800 s), added under different epochs, neither theirs: the
    /// reads between the entries take the one added under the later epoch, whatever the order of the adds, and read as the
    /// grid with that state alone, bit for bit, finite; a read at either key returns the state added under it. The true
    /// state under the later key reads within <see cref="Position"/> of SGP4.
    /// </summary>
    [Fact]
    public void DuplicateEpochs_TheLaterKeyIsRead()
    {
        var grid = Grid();
        var paired = grid[30];
        var marked = new StateVector(paired.Position + new Vector3(1000.0, 0.0, 0.0), paired.Velocity, paired.Observer, paired.Epoch, paired.Frame);
        var earlier = paired.Epoch.AddSeconds(-0.25);
        var later = paired.Epoch.AddSeconds(0.25);
        var others = grid.Where(x => x != paired).ToArray();

        foreach (bool markedFirst in new[] { true, false })
        {
            var provider = new MemoryDataProvider();
            foreach (var state in others) provider.AddStateVector(TargetId, state.Epoch, state);
            if (markedFirst)
            {
                provider.AddStateVector(TargetId, earlier, marked);
                provider.AddStateVector(TargetId, later, paired);
            }
            else
            {
                provider.AddStateVector(TargetId, later, paired);
                provider.AddStateVector(TargetId, earlier, marked);
            }

            double position = 0.0;
            for (double s = 1680.0; s <= 1920.0; s += 1.0)
            {
                var epoch = Start.AddSeconds(s);
                var read = Read(provider, epoch);
                Assert.True(double.IsFinite(read.Position.Magnitude()) && double.IsFinite(read.Velocity.Magnitude()), $"+{s} s");
                AssertSameState(Lagrange.Interpolate(grid, epoch), read, $"+{s} s, marked added first: {markedFirst}");
                position = System.Math.Max(position, (read.Position - Sgp4(epoch).Position).Magnitude());
            }

            AssertSameState(marked, Read(provider, earlier), "the earlier key");
            AssertSameState(paired, Read(provider, later), "the later key");
            Assert.True(position <= Position, $"{position:E3} m");
        }

        // The marked state under the later key: it is the one read
        var swapped = new MemoryDataProvider();
        foreach (var state in others) swapped.AddStateVector(TargetId, state.Epoch, state);
        swapped.AddStateVector(TargetId, later, marked);
        swapped.AddStateVector(TargetId, earlier, paired);
        var withMarked = Holding(others.Append(marked).OrderBy(x => x.Epoch));
        foreach (double s in new[] { 1750.0, 1799.0, 1800.5, 1830.0, 1870.0 })
        {
            var epoch = Start.AddSeconds(s);
            AssertSameState(Read(withMarked, epoch), Read(swapped, epoch), $"+{s} s, the marked state under the later key");
        }

        // Two TDB labels one tick apart that are one instant are one key (#512): the second add replaces the first
        var first = OneInstant(Start);
        Assert.True(first.Add(TimeSpan.FromTicks(1)) == first && !first.Add(TimeSpan.FromTicks(1)).EqualsExact(first));
        var sharing = new MemoryDataProvider();
        sharing.AddStateVector(TargetId, first, marked);
        sharing.AddStateVector(TargetId, first.Add(TimeSpan.FromTicks(1)), paired);
        AssertSameState(paired, Read(sharing, first), "one key, the state added last");
    }

    // A TDB label whose next tick is the same instant, after from: the first window of 2000 s, every 30 days, that counts
    // fewer TAI ticks than TDB ticks (TT − TDB increases there, by up to 3e-10 s/s, a tick every 330 s or more), bisected
    // down to two consecutive ticks
    private static Time OneInstant(Time from)
    {
        static bool Holds(Time a, Time b) => (b.ToTai() - a.ToTai()).Ticks < (b - a).Ticks;
        var lo = Enumerable.Range(0, 13).Select(k => from.AddDays(30.0 * k)).First(x => Holds(x, x.AddSeconds(2000.0)));
        var hi = lo.AddSeconds(2000.0);
        while ((hi.DateTime - lo.DateTime).Ticks > 1)
        {
            var mid = lo.Add(TimeSpan.FromTicks((hi.DateTime - lo.DateTime).Ticks / 2));
            if (Holds(lo, mid)) hi = mid;
            else lo = mid;
        }

        return lo;
    }

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (MEASURE #859 public Lagrange.Interpolate: 2.486 on Linux
    // and macOS, 2.471 on Windows; CI run 47551949473, 2026-12-05)
    private const double RoundingUnits = 5.0;

    /// <summary>
    /// The public <see cref="Lagrange.Interpolate(StateVector[], Time, int)"/> keeps its contract (#859, choice C1 (a),
    /// decided by S. Guillet, 2026-12-05): the polynomial through its 8 nearest states, a near pair among them. Compared
    /// with that polynomial computed exactly in rational arithmetic, the nodes the differences of the epochs in ticks and their
    /// values the doubles given, within the rounding of its evaluation; that polynomial is kilometres off SGP4, where the
    /// provider's read is not.
    /// </summary>
    [Fact]
    public void PublicInterpolate_IsThePolynomialOfTheNearest()
    {
        var grid = Grid();
        var extra = Sgp4(grid[^1].Epoch.Add(TimeSpan.FromTicks(11)));
        var states = grid.Append(extra).ToArray();
        var provider = Holding(states);
        double rounding = 0.0, exactToSgp4 = 0.0, providerToSgp4 = 0.0, amplification = 0.0;
        for (int s = 3481; s < 3600; s++)
        {
            var epoch = Start.AddSeconds(s);
            var interpolated = Lagrange.Interpolate(states, epoch);
            var (position, velocity, positionScale, velocityScale) = ExactPolynomial(states, epoch, 8);
            rounding = System.Math.Max(rounding, System.Math.Max((interpolated.Position - position).Magnitude() / positionScale,
                (interpolated.Velocity - velocity).Magnitude() / velocityScale));
            amplification = System.Math.Max(amplification, positionScale / position.Magnitude());
            exactToSgp4 = System.Math.Max(exactToSgp4, (position - Sgp4(epoch).Position).Magnitude());
            providerToSgp4 = System.Math.Max(providerToSgp4, (Read(provider, epoch).Position - Sgp4(epoch).Position).Magnitude());
        }

        // The rounding of the evaluation, relative to the largest sum of |y_i L_i| over the components (the terms the
        // near pair makes about 1e7 times the result), in units of the double's epsilon 2^-52
        double units = rounding / System.Math.Pow(2.0, -52);
        _output.WriteLine($"MEASURE #859 public Lagrange.Interpolate, a pair 11 ticks apart: {units:F3} epsilons of the sum of |y_i L_i| (that sum up to {amplification:E2} times the result), the polynomial {exactToSgp4:E3} m off SGP4, the provider {providerToSgp4:E3} m");
        Assert.True(units <= RoundingUnits, $"{units:F3}");
        Assert.True(exactToSgp4 > 1e3, $"{exactToSgp4:E3} m");
        Assert.True(providerToSgp4 <= Position, $"{providerToSgp4:E3} m");
    }

    // The Lagrange polynomial through the k states nearest to the epoch (the earlier first at equal distances), at the
    // epoch, in exact rational arithmetic: the nodes the epochs of the states in ticks from it, the values the doubles given; the
    // position, the velocity, and the largest sum of |y_i L_i| over the components, the scale of the rounding of an
    // evaluation in doubles
    private static (Vector3 Position, Vector3 Velocity, double PositionScale, double VelocityScale) ExactPolynomial(StateVector[] states, Time epoch, int k)
    {
        var nodes = states.Select((x, i) => (State: x, Index: i, Ticks: (x.Epoch - epoch).Ticks))
            .OrderBy(x => System.Math.Abs(x.Ticks)).ThenBy(x => x.Index).Take(k).ToArray();
        var basis = new Rational[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            var l = Rational.One;
            for (int j = 0; j < nodes.Length; j++)
            {
                if (j == i) continue;
                l *= new Rational(-nodes[j].Ticks, nodes[i].Ticks - nodes[j].Ticks);
            }

            basis[i] = l;
        }

        var components = new double[6];
        var scales = new double[2];
        for (int c = 0; c < 6; c++)
        {
            var sum = Rational.Zero;
            double magnitude = 0.0;
            for (int i = 0; i < nodes.Length; i++)
            {
                var vector = c < 3 ? nodes[i].State.Position : nodes[i].State.Velocity;
                double y = (c % 3) switch { 0 => vector.X, 1 => vector.Y, _ => vector.Z };
                var term = Rational.FromDouble(y) * basis[i];
                sum += term;
                magnitude += System.Math.Abs(term.ToDouble());
            }

            components[c] = sum.ToDouble();
            scales[c / 3] = System.Math.Max(scales[c / 3], magnitude);
        }

        return (new Vector3(components[0], components[1], components[2]), new Vector3(components[3], components[4], components[5]), scales[0], scales[1]);
    }

    // An exact fraction of two integers
    private readonly struct Rational
    {
        private readonly BigInteger _numerator;
        private readonly BigInteger _denominator;

        public Rational(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.Sign < 0)
            {
                numerator = -numerator;
                denominator = -denominator;
            }

            var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            if (!gcd.IsZero && !gcd.IsOne)
            {
                numerator /= gcd;
                denominator /= gcd;
            }

            _numerator = numerator;
            _denominator = denominator;
        }

        public static Rational Zero => new(BigInteger.Zero, BigInteger.One);
        public static Rational One => new(BigInteger.One, BigInteger.One);

        public static Rational operator *(Rational a, Rational b) => new(a._numerator * b._numerator, a._denominator * b._denominator);

        public static Rational operator +(Rational a, Rational b) =>
            new(a._numerator * b._denominator + b._numerator * a._denominator, a._denominator * b._denominator);

        // A finite double is m 2^e exactly
        public static Rational FromDouble(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            bool negative = bits < 0;
            int exponent = (int)((bits >> 52) & 0x7FF);
            long mantissa = bits & 0xFFFFFFFFFFFFFL;
            if (exponent == 0) exponent++;
            else mantissa |= 1L << 52;
            exponent -= 1075;
            BigInteger numerator = negative ? -mantissa : mantissa;
            return exponent >= 0
                ? new Rational(numerator * BigInteger.Pow(2, exponent), BigInteger.One)
                : new Rational(numerator, BigInteger.Pow(2, -exponent));
        }

        // The nearest double, to a relative 2^-100 before its last rounding
        public double ToDouble()
        {
            if (_numerator.IsZero) return 0.0;
            long shift = (long)(_denominator.GetBitLength() - BigInteger.Abs(_numerator).GetBitLength()) + 100;
            var scaled = shift >= 0 ? (_numerator << (int)shift) / _denominator : _numerator / (_denominator << (int)-shift);
            return (double)scaled * System.Math.Pow(2.0, -shift);
        }
    }
}
