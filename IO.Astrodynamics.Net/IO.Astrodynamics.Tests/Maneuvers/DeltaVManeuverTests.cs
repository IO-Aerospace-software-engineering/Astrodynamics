using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Events;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers;

/// <summary>
/// The burn of a given delta-V at a given date. The reference is a two-body computation without the library
/// (<c>tools/burn_at_date_reference</c>): the delta-V on the ICRF, the states, the fuel, the burn duration and the
/// covariance of plans of several burns, about the Earth and Mars, with dates in UTC, TT, TAI and TDB, one inside a leap
/// second, one at the start and one at the end of the window.
/// </summary>
public class DeltaVManeuverTests
{
    private readonly ITestOutputHelper _output;

    public DeltaVManeuverTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly JsonElement Reference =
        JsonDocument.Parse(File.ReadAllText("Data/BurnAtDateReference/burn_at_date.json")).RootElement;

    private static readonly PropagationOptions Tight = new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-13, RelativeTolerance = 1e-13 }
    };

    private static PropagationOptions Verlet(double step) => new() { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(step) } };

    private static double[] Doubles(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();

    private static Vector3 Vector(double[] v, int offset = 0) => new(v[offset], v[offset + 1], v[offset + 2]);

    // "2026-03-01T00:00:00 UTC", as the reference writes a date
    private static TimeSystem.Time Date(JsonElement e) => TimeSystem.Time.Parse(e.GetString()!);

    private static Spacecraft Craft(int naifId, StateVector state, int engines = 1)
    {
        var spacecraft = new Spacecraft(naifId, $"DV{-naifId}", 800.0, state, cosparId: "2026-001A");
        var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 300.0, 200.0));
        for (int i = 0; i < engines; i++)
        {
            spacecraft.AddEngine(new Engine($"Engine{i}", 300.0, 0.5, tank));
        }

        return spacecraft;
    }

    private static readonly TimeSystem.Time Start = new(2026, 3, 1, 0, 0, 0, scale: TimeScale.UTC);

    private static Spacecraft Leo(int naifId, TimeSystem.Time? epoch = null, int engines = 1) => Craft(naifId, new StateVector(new Vector3(7000000.0, 0.0, 0.0),
        new Vector3(0.0, 5400.0, 5300.0), new CelestialBody(PlanetsAndMoons.Earth, gravitationalParameter: TestHelpers.EarthKernelGm), epoch ?? Start, Frames.Frame.ICRF), engines);

    private static double Ticks(TimeSystem.Time a, TimeSystem.Time b) => (a.ToTdb().DateTime - b.ToTdb().DateTime).Ticks;

    // Twice the worst of the four cases over Linux x64, Windows and macOS arm64. The labels are ticks:
    // 100 ns of the orbit are 0.8 mm, and the length of a
    // window is a whole number of them
    private const double DeltaVError = 4.5e-9, BurnPosition = 2.1e-3, BurnVelocity = 2.2e-6, EndPosition = 4.2e-4, EndVelocity = 4.2e-7;
    private const double CovarianceError = 2.4e-10, FuelError = 1e-13, WindowError = 1e-7;

    [Theory]
    [InlineData("EarthThreeAxes", -77001)]
    [InlineData("LeapSecond", -77002)]
    [InlineData("StartAndEnd", -77003)]
    [InlineData("Mars", -77004)]
    public void APlanOfDatedBurns_IsThatOfTheTwoBodyComputation(string name, int naifId)
    {
        var entry = Reference.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        var centre = entry.GetProperty("centre").GetString() == "MARS" ? new CelestialBody(499) : new CelestialBody(399, gravitationalParameter: TestHelpers.EarthKernelGm);
        Assert.Equal(1.0, entry.GetProperty("gm").GetDouble() / centre.GM, 1e-15);
        var state = Doubles(entry.GetProperty("state"));
        var start = Date(entry.GetProperty("start"));
        var spacecraft = Craft(naifId, new StateVector(Vector(state), Vector(state, 3), centre, start, Frames.Frame.ICRF,
            Matrix.Diagonal(Doubles(Reference.GetProperty("variances")))));
        var burns = entry.GetProperty("burns").EnumerateArray().ToArray();
        spacecraft.SetManeuvers(burns.Select(b => (Maneuver.Maneuver)new DeltaVManeuver(Date(b.GetProperty("date")),
            Vector(Doubles(b.GetProperty("components"))), Enum.Parse<DeltaVAxes>(b.GetProperty("axes").GetString()!))).ToArray());
        var window = new Window(start, Date(entry.GetProperty("end")));
        var propagator = new CentralBodyPropagator(window, spacecraft, Tight);

        double[] first = null;
        for (int run = 0; run < 2; run++)
        {
            var solution = propagator.Propagate();
            Assert.Equal(burns.Length, solution.Maneuvers.Count);
            double ticks = 0, dv = 0, dr = 0, drDot = 0, fuel = 0, duration = 0, lead = 0;
            for (int i = 0; i < burns.Length; i++)
            {
                var executed = solution.Maneuvers[i];
                var burn = burns[i];
                var after = Doubles(burn.GetProperty("stateAfter"));
                var read = solution.GetStateVector(executed.Epoch);
                ticks = System.Math.Max(ticks, System.Math.Abs(Ticks(executed.Epoch, Date(burn.GetProperty("date")))));
                dv = System.Math.Max(dv, (executed.DeltaV - Vector(Doubles(burn.GetProperty("deltaV")))).Magnitude());
                dr = System.Math.Max(dr, (read.Position - Vector(after)).Magnitude());
                drDot = System.Math.Max(drDot, (read.Velocity - Vector(after, 3)).Magnitude());
                fuel = System.Math.Max(fuel, System.Math.Abs(executed.FuelBurned - burn.GetProperty("fuel").GetDouble()));
                double length = executed.ThrustWindow.Length.TotalSeconds;
                duration = System.Math.Max(duration, System.Math.Abs(length - burn.GetProperty("duration").GetDouble()));
                lead = System.Math.Max(lead, System.Math.Abs((executed.Epoch - executed.ThrustWindow.StartDate).TotalSeconds -
                                                             length * burn.GetProperty("lead").GetDouble()));
            }

            var final = Doubles(entry.GetProperty("final"));
            var last = solution.GetStateVector(solution.Window.EndDate);
            double endPosition = (last.Position - Vector(final)).Magnitude(), endVelocity = (last.Velocity - Vector(final, 3)).Magnitude();
            var covariance = solution.GetCovariance(solution.Window.EndDate);
            var expected = entry.GetProperty("covariance").EnumerateArray().Select(Doubles).ToArray();
            double dc = 0;
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    dc = System.Math.Max(dc, System.Math.Abs(covariance[i, j] - expected[i][j]) / System.Math.Sqrt(expected[i][i] * expected[j][j]));
                }
            }

            _output.WriteLine($"MEASURE F {name} run {run}: date {ticks} ticks, ΔV {dv:E2} m/s, after the burns {dr:E2} m {drDot:E2} m/s, end {endPosition:E2} m " +
                              $"{endVelocity:E2} m/s, covariance {dc:E2}, fuel {fuel:E2} kg, duration {duration:E2} s, lead {lead:E2} s");
            Assert.True(ticks == 0, $"{ticks}");
            Assert.True(dv <= DeltaVError, $"{dv:R}");
            Assert.True(dr <= BurnPosition && drDot <= BurnVelocity, $"{dr:R} {drDot:R}");
            Assert.True(endPosition <= EndPosition && endVelocity <= EndVelocity, $"{endPosition:R} {endVelocity:R}");
            Assert.True(dc <= CovarianceError, $"{dc:R}");
            Assert.True(fuel <= FuelError && duration <= WindowError && lead <= WindowError, $"{fuel:R} {duration:R} {lead:R}");

            // The second run of the same propagator is the first, bit for bit
            var values = new[] { ticks, dv, dr, drDot, fuel, duration, lead, endPosition, endVelocity, dc };
            Assert.Equal(first ??= values, values);
        }
    }

    [Theory]
    [InlineData("on a step", 3600.0, 0.0)]
    [InlineData("inside a step", 3600.4, 0.6)]
    [InlineData("at the end", 7200.0, 0.0)]
    [InlineData("at the start", 0.0, 1.0)]
    public void VelocityVerlet_BurnsAtTheFirstStepEndAtOrAfterTheDate(string what, double seconds, double late)
    {
        foreach (var scale in new[] { TimeScale.UTC, TimeScale.TT, TimeScale.TAI, TimeScale.TDB })
        {
            var spacecraft = Leo(-77010);
            var date = (Start + TimeSpan.FromSeconds(seconds)).ConvertTo(scale);
            spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(0.0, 10.0, 0.0), DeltaVAxes.Rtn));
            var executed = Assert.Single(spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(2.0)), Verlet(1.0)).Maneuvers);
            double ticks = Ticks(executed.Epoch, date);
            _output.WriteLine($"MEASURE F Verlet {what} {scale}: {ticks} ticks after the date");
            Assert.InRange(ticks - late * TimeSpan.TicksPerSecond, late > 0.0 ? -1.0 : 0.0, late > 0.0 ? 1.0 : 0.0);
        }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.1)]
    [InlineData(10.0)]
    public void VelocityVerlet_DoesNotMissADateOnItsSteps_ByTheRoundingOfTheLabels(double step)
    {
        // Several starts and dates on the grid: a label one tick before the date is the date, not one step before it
        for (int k = 0; k < 20; k++)
        {
            var start = Start + TimeSpan.FromSeconds(1234.5678901 * k);
            var spacecraft = Leo(-77011, start);
            var date = start.ConvertTo(k % 2 == 0 ? TimeScale.UTC : TimeScale.TT) + TimeSpan.FromSeconds(10.0 * (7 + k));
            spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(1.0, 0.0, 0.0), DeltaVAxes.Icrf));
            var executed = Assert.Single(spacecraft.Propagate(new Window(start, TimeSpan.FromSeconds(400.0)), Verlet(step)).Maneuvers);
            Assert.Equal(0.0, Ticks(executed.Epoch, date));
        }
    }

    [Theory]
    [InlineData(399, 0.0)]
    [InlineData(399, 60.0)]
    [InlineData(301, 0.0)]
    [InlineData(301, 60.0)]
    public void TheBurnIsAtItsDate_AndAReadThereIsAfterIt_InAnyScale(int body, double fixedStep)
    {
        // #1081: the label was a tick beside the date in about 60 % of the burns, and always at the start of the window, and a
        // read at the date gave the state before the burn. The dates at the start and at the end of the window, on a fixed step,
        // a tick on either side of it, and on any tick
        var centre = new CelestialBody(body);
        double radius = body == 399 ? 7.0e6 : 1.9e6, speed = System.Math.Sqrt(centre.GM / radius);
        var scales = new[] { TimeScale.UTC, TimeScale.TT, TimeScale.TAI, TimeScale.GPS, TimeScale.TDB };
        var options = new PropagationOptions
        {
            Integrator = fixedStep > 0.0 ? new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(fixedStep) } : new RK78IntegratorOptions()
        };
        const long tick = 1, second = TimeSpan.TicksPerSecond;
        long[] offsets = [0, tick, 600 * second - tick, 600 * second, 600 * second + tick, 612345678L * 10 + 9, 987654321L * 10 + 3, 3600 * second - tick, 3600 * second];
        for (int month = 1; month <= 12; month++)
        {
            foreach (var scale in scales)
            {
                var start = new TimeSystem.Time(new DateTime(2026, month, 1).AddTicks(1234567L * month), scale);
                var window = new Window(start, TimeSpan.FromHours(1.0));
                foreach (long offset in offsets)
                {
                    var spacecraft = Craft(-77026, new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.7 * speed, 0.7 * speed), centre, start, Frames.Frame.ICRF));
                    var date = start + TimeSpan.FromTicks(offset);
                    spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(0.0, 100.0, 0.0), DeltaVAxes.Rtn));
                    var solution = spacecraft.Propagate(window, options);
                    var executed = Assert.Single(solution.Maneuvers);
                    Assert.True(executed.Epoch == date, $"{executed.Epoch} for {date}");

                    // The state the segment after the burn starts from, whatever the scale of the read
                    var after = solution.Segments[^1].Steps[0].StartVelocity;
                    foreach (var read in scales)
                    {
                        Assert.True((solution.GetStateVector(date.ConvertTo(read)).Velocity - after).Magnitude() < 1e-6);
                    }

                    // The spacecraft reads the same state, and the state a few ticks before is the one before the burn
                    Assert.True((spacecraft.GetEphemeris(date, centre).Velocity - after).Magnitude() < 1e-6);
                    if (offset > 10)
                    {
                        Assert.Equal(100.0, (solution.GetStateVector(date - TimeSpan.FromTicks(5)).Velocity - after).Magnitude(), 1e-3);
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(399, TimeScale.UTC, false)]
    [InlineData(399, TimeScale.TT, false)]
    [InlineData(301, TimeScale.TDB, false)]
    [InlineData(399, TimeScale.UTC, true)]
    [InlineData(399, TimeScale.TT, true)]
    [InlineData(301, TimeScale.TDB, true)]
    public void ABurnBehindAHoldUpToItsDate_IsAtItsDate(int body, TimeScale scale, bool verlet)
    {
        // #1081, "hold the attitude until the burn", in the scale the hold counts: its end, a tick after the date in 11 to 12 %
        // of the runs about the Earth, moved the burn there; a step end of Velocity-Verlet on the date, a tick before that end in
        // about 15 %, found the gate closed, and the burn was a whole step late
        var centre = new CelestialBody(body);
        double radius = body == 399 ? 7.0e6 : 1.9e6, speed = System.Math.Sqrt(centre.GM / radius);
        for (int seconds = 100; seconds <= 1700; seconds += 8)
        {
            // The rounding of the labels depends on the start: another day of the year each time
            var start = new TimeSystem.Time(2026, 1, 1, 0, 0, 0, scale: scale) + TimeSpan.FromDays(seconds * 7 % 365);
            var window = new Window(start, TimeSpan.FromMinutes(30.0));
            var spacecraft = Craft(-77029, new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.7 * speed, 0.7 * speed), centre, start, Frames.Frame.ICRF));
            var date = start + TimeSpan.FromSeconds(seconds);
            spacecraft.SetManeuvers(new ProgradeAttitude(start, TimeSpan.FromSeconds(seconds)), new DeltaVManeuver(date, new Vector3(0.0, 100.0, 0.0), DeltaVAxes.Rtn));
            var solution = spacecraft.Propagate(window, verlet
                ? new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) } }
                : new PropagationOptions());
            Assert.True(solution.Maneuvers[1].Epoch == date, $"{solution.Maneuvers[1].Epoch} for {date}");
            Assert.True((solution.GetStateVector(date).Velocity - solution.Segments[^1].Steps[0].StartVelocity).Magnitude() < 1e-6);
        }
    }

    [Fact]
    public void TheSpkOfABurn_ReadAtItsDate_GivesTheStateAfterIt()
    {
        // The arcs of the SPK end at the label of the burn, now its date: SPICE reads the later arc there. A burn at the end of
        // the window has no arc after it
        var window = new Window(Start, TimeSpan.FromHours(1.0));
        foreach (double seconds in new[] { 0.0, 600.0, 1234.5678901 })
        {
            var spacecraft = Leo(-77027);
            var date = Start + TimeSpan.FromSeconds(seconds);
            spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(0.0, 100.0, 0.0), DeltaVAxes.Rtn));
            var solution = spacecraft.Propagate(window, new PropagationOptions());
            var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"burn-at-date-{Guid.NewGuid():N}.bsp"));
            spacecraft.WriteEphemeris(file, window, TimeSpan.FromSeconds(30.0));
            SpiceApi.Instance.LoadKernels(file);
            try
            {
                var spk = SpiceApi.Instance.ReadEphemeris(date, 399, spacecraft.NaifId, Frames.Frame.ICRF, Aberration.None);
                double difference = (spk.Velocity - solution.Segments[^1].Steps[0].StartVelocity).Magnitude();
                _output.WriteLine($"MEASURE F SPK at the burn {seconds} s after the start: {difference:E2} m/s from the state after it");
                Assert.True(difference < 1e-3, difference.ToString("R"));
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(file);
                file.Delete();
            }
        }
    }

    [Theory]
    [InlineData("fixed step")]
    [InlineData("outside the library, RK7(8)")]
    [InlineData("outside the library, Velocity-Verlet")]
    public void TheOtherIntegrators_BurnAtTheDates_AndRefuseALostOne(string which)
    {
        // Dates at the start, on a step, one after it, inside a step and at the end, which an integrator outside the library,
        // whose labels count TDB seconds about the Earth, ends a few ticks before
        bool outside = which.StartsWith("outside");
        var window = new Window(Start, TimeSpan.FromHours(1.0));
        double[] dates = [0.0, 600.0, 700.0, 1234.5, outside ? 3590.0 : 3600.0];
        double step = which.EndsWith("Verlet") ? 1.0 : 0.0;

        PropagationSolution Run(int id, params double[] seconds)
        {
            var spacecraft = Leo(id);
            spacecraft.SetManeuvers(seconds.Select(x => (IO.Astrodynamics.Maneuver.Maneuver)new DeltaVManeuver(Start + TimeSpan.FromSeconds(x), new Vector3(0.0, 0.1, 0.0), DeltaVAxes.Rtn)).ToArray());
            if (which == "fixed step")
            {
                return spacecraft.Propagate(window, new PropagationOptions { Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(60.0) } });
            }

            Integrator inner = step > 0.0 ? new VVIntegrator(TimeSpan.FromSeconds(step)) : new RK78Integrator();
            inner.AddForce(new GravitationalAcceleration((CelestialItem)spacecraft.InitialOrbitalParameters.Observer));
            return new CentralBodyPropagator(window, spacecraft, new Outside(inner)).Propagate();
        }

        var executed = Run(-77022, dates).Maneuvers;
        Assert.Equal(dates.Length, executed.Count);
        for (int i = 0; i < dates.Length; i++)
        {
            double ticks = Ticks(executed[i].Epoch, Start + TimeSpan.FromSeconds(dates[i]));
            _output.WriteLine($"MEASURE F {which}, date at {dates[i]} s: {ticks} ticks after it");
            double labels = outside ? 12.0 : 1.0; // 3.3e-10 of an hour, the rate of TDB - TT
            Assert.InRange(ticks, -labels, labels + step * TimeSpan.TicksPerSecond);
        }

        Assert.Throws<MissedManeuverException>(() => Run(-77023, -10.0));
        Assert.Throws<MissedManeuverException>(() => Run(-77024, 1200.0, 600.0));
        if (outside)
        {
            Assert.Contains("the integrator ended before it", Assert.Throws<MissedManeuverException>(() => Run(-77025, 3600.0)).Message);
        }
    }

    // An IIntegrator implemented outside the library
    private sealed class Outside(IIntegrator inner) : IIntegrator
    {
        public void Initialize(StateVector initialState) => inner.Initialize(initialState);

        public IntegrationResult IntegrateSegment(Vector3 startPosition, Vector3 startVelocity, TimeSystem.Time baseEpoch, double durationSeconds,
            IReadOnlyList<IEventDetector> eventDetectors = null) =>
            inner.IntegrateSegment(startPosition, startVelocity, baseEpoch, durationSeconds, eventDetectors);
    }

    [Fact]
    public void AnAttitudeHeldUpToTheDate_DoesNotLoseTheBurn()
    {
        // The holds count TT seconds about the Earth: the end of a hold and a date in TDB differ, up to 3.4 ms over six months
        double worst = 0;
        foreach (var integrator in new[] { new PropagationOptions(), Verlet(10.0) })
        {
            foreach (var scale in new[] { TimeScale.UTC, TimeScale.TT, TimeScale.TDB })
            {
                foreach (double days in new[] { 0.01, 0.5, 3.0 })
                {
                    var spacecraft = Leo(-77012);
                    var hold = TimeSpan.FromDays(days);
                    var date = Start.ConvertTo(scale) + hold;
                    spacecraft.SetManeuvers(new NadirAttitude(Start, hold), new DeltaVManeuver(date, new Vector3(0.0, 5.0, 0.0), DeltaVAxes.Rtn),
                        new ProgradeAttitude());
                    var solution = spacecraft.Propagate(new Window(Start, hold + TimeSpan.FromMinutes(10.0)), integrator);
                    Assert.Equal(3, solution.Maneuvers.Count);
                    double late = Ticks(solution.Maneuvers[1].Epoch, date) / TimeSpan.TicksPerSecond;
                    if (integrator.Integrator is RK78IntegratorOptions)
                    {
                        worst = System.Math.Max(worst, System.Math.Abs(late));
                        Assert.InRange(late, -1.01e-7, 4e-3);
                    }
                    else
                    {
                        Assert.InRange(late, -1.01e-7, 10.0 + 4e-3);
                    }
                }
            }
        }

        _output.WriteLine($"MEASURE F attitude held up to the date: worst {worst:E2} s");
    }

    [Fact]
    public void AHoldThatEndsAtTheDate_AtTheEndOfTheWindow_StillBurns()
    {
        var spacecraft = Leo(-77013);
        var end = Start + TimeSpan.FromHours(1.0);
        foreach (var options in new[] { new PropagationOptions(), Verlet(1.0) })
        {
            spacecraft.SetManeuvers(new NadirAttitude(Start, TimeSpan.FromHours(1.0)), new DeltaVManeuver(end, new Vector3(0.0, 5.0, 0.0), DeltaVAxes.Rtn));
            var solution = spacecraft.Propagate(new Window(Start, end), options);
            Assert.Equal(2, solution.Maneuvers.Count);
            Assert.InRange(Ticks(solution.Maneuvers[1].Epoch, end), -1.0, 1.0);
        }
    }

    [Theory]
    [InlineData(399, "adaptive")]
    [InlineData(399, "fixed step")]
    [InlineData(399, "Verlet")]
    [InlineData(301, "adaptive")]
    [InlineData(301, "fixed step")]
    [InlineData(301, "Verlet")]
    public void ADateAtTheEnd_BehindAHoldThatEndsThereOrJustAfter_Burns(int body, string integrator)
    {
        // #1085: a hold of the length of the window ends a few ticks after it when it counts TT seconds and the window TDB
        // ones, or the reverse, and the run refused the burn. The burn is the one of the same plan without the hold
        var centre = new CelestialBody(body);
        double radius = body == 399 ? 7.0e6 : 1.9e6, speed = System.Math.Sqrt(centre.GM / radius);
        var options = integrator switch
        {
            "Verlet" => Verlet(10.0),
            "fixed step" => new PropagationOptions { Integrator = new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(60.0) } },
            _ => new PropagationOptions()
        };
        var length = TimeSpan.FromHours(2.0);
        int runs = 0;
        double worst = 0.0, latest = 0.0;
        for (int month = 1; month <= 12; month++)
        {
            foreach (var scale in new[] { TimeScale.UTC, TimeScale.TT, TimeScale.TAI, TimeScale.GPS, TimeScale.TDB })
            {
                var start = new TimeSystem.Time(2026, month, 1, 0, 0, 0, scale: scale);
                var window = new Window(start, length);
                Spacecraft Orbiter() => Craft(-77028, new StateVector(new Vector3(radius, 0.0, 0.0), new Vector3(0.0, 0.7 * speed, 0.7 * speed), centre, start, Frames.Frame.ICRF));
                DeltaVManeuver Burn(double before) => new(window.EndDate.AddSeconds(-before), new Vector3(0.0, 5.0, 0.0), DeltaVAxes.Rtn);

                var alone = Orbiter();
                alone.SetManeuvers(Burn(0.0));
                var without = alone.Propagate(window, options);
                var expected = without.GetStateVector(Assert.Single(without.Maneuvers).Epoch);

                // The hold ends at the end of the window, then after it; the date at the end, then just before
                foreach (var (late, before) in new[] { (0.0, 0.0), (1e-3, 0.0), (3.9e-3, 0.0), (1e-3, 2e-3) })
                {
                    var spacecraft = Orbiter();
                    var burn = Burn(before);
                    spacecraft.SetManeuvers(new NadirAttitude(start, length + TimeSpan.FromSeconds(late)), burn);
                    var solution = spacecraft.Propagate(window, options);
                    Assert.Equal(2, solution.Maneuvers.Count);
                    Assert.Same(burn, solution.Maneuvers[1].Definition);
                    Assert.Equal(5.0, solution.Maneuvers[1].DeltaV.Magnitude(), 1e-9);
                    double fromEnd = Ticks(solution.Maneuvers[1].Epoch, window.EndDate);
                    Assert.InRange(fromEnd, -2.0, 1.0);
                    latest = System.Math.Max(latest, System.Math.Abs(fromEnd));
                    var actual = solution.GetStateVector(solution.Maneuvers[1].Epoch);
                    worst = System.Math.Max(worst, (actual.Velocity - expected.Velocity).Magnitude());
                    runs++;
                }

                // Beyond the tolerance, still refused
                var refused = Orbiter();
                refused.SetManeuvers(new NadirAttitude(start, length + TimeSpan.FromSeconds(4.2e-3)), Burn(0.0));
                Assert.Contains("before it in the plan ends after its date", Assert.ThrowsAny<InvalidOperationException>(() => refused.Propagate(window, options)).Message);
            }
        }

        _output.WriteLine($"MEASURE F hold to the end, {integrator}, {body}: {runs} burns, {latest} ticks from the end at most, {worst:E2} m/s from the burn without the hold");
        Assert.True(worst < 1e-5, worst.ToString("R"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADateThatCanNoLongerHappen_StopsTheRun_NamingTheManeuver(bool verlet)
    {
        var options = verlet ? Verlet(1.0) : new PropagationOptions();
        var window = new Window(Start, TimeSpan.FromHours(2.0));
        DeltaVManeuver Burn(double seconds, double holdSeconds = 0.0) => new(Start + TimeSpan.FromSeconds(seconds), new Vector3(0.0, 5.0, 0.0), DeltaVAxes.Rtn,
            holdDuration: TimeSpan.FromSeconds(holdSeconds));

        // Before the start of the window, beyond the tolerance; within it, at the start
        Refused("before the start", 0, "is before", Burn(-10.0));
        Refused("just before the start", 0, "is before", Burn(-0.0041));
        Assert.Single(Run(Burn(-0.0039)).Maneuvers);

        // Inside the window of the burn before it: refused before that burn, so that no fuel is burnt
        Refused("inside the hold of a burn", 0, "before it in the plan ends after its date", Burn(600.0, 300.0), Burn(700.0));
        // Whose window ends after the propagation: the gate would never have opened
        Refused("inside a hold past the end", 0, "before it in the plan ends after its date", Burn(7000.0, 3600.0), Burn(7100.0));
        // Inside the hold of an attitude, at the start of the run
        Refused("inside the hold of an attitude", 1, "before it in the plan ends after its date", new NadirAttitude(Start, TimeSpan.FromHours(1.0)), Burn(600.0));
        // Whose activation the run had not reached: not counted as executed (#794)
        Refused("inside the hold of a later attitude", 0, "before it in the plan ends after its date", new NadirAttitude(Start + TimeSpan.FromMinutes(5.0), TimeSpan.FromHours(1.0)), Burn(600.0));
        // Out of order
        Refused("out of order", 0, "before it in the plan ends after its date", Burn(1200.0), Burn(600.0));
        // Behind a maneuver that never happens: the apogee is not reached, or the attitude is after the end
        Refused("behind an attitude", 0, "waited for the NadirAttitude", new NadirAttitude(Start + TimeSpan.FromHours(3.0)), Burn(600.0));
        Refused("behind an impulse", 0, "waited for the PerigeeHeightManeuver",
            new PerigeeHeightManeuver(6900000.0, minEpoch: Start + TimeSpan.FromSeconds(7190.0)), Burn(600.0));

        // After the end: not executed, as every maneuver, and executed by a longer run
        Assert.Empty(Run(Burn(7300.0)).Maneuvers);
        Assert.Empty(Run(new NadirAttitude(Start + TimeSpan.FromHours(3.0)), Burn(7300.0)).Maneuvers);
        return;

        PropagationSolution Run(params Maneuver.Maneuver[] plan)
        {
            var spacecraft = Leo(-77014);
            spacecraft.SetManeuvers(plan);
            return spacecraft.Propagate(window, options);
        }

        void Refused(string what, int executed, string message, params Maneuver.Maneuver[] plan)
        {
            var spacecraft = Leo(-77014);
            spacecraft.SetManeuvers(plan);
            var error = Assert.Throws<MissedManeuverException>(() => spacecraft.Propagate(window, options));
            _output.WriteLine($"{what}: {error.Message}");
            Assert.Contains(message, error.Message);
            Assert.Contains($"DeltaVManeuver of {((DeltaVManeuver)plan[^1]).Epoch}", error.Message);
            Assert.Contains(spacecraft.Name, error.Message);
            Assert.Equal(executed, spacecraft.ExecutedManeuvers.Count);
            Assert.Equal(200.0, spacecraft.GetRemainingFuel());
            Assert.False(spacecraft.IsPropagated);

            // The spacecraft runs again once its plan is right
            spacecraft.SetManeuvers(Burn(600.0));
            Assert.Single(spacecraft.Propagate(window, options).Maneuvers);
        }
    }

    [Fact]
    public void TheIgnitionOfAnOpm_GivesTheDate_AndTheRoundTripTheSameBurn()
    {
        var spacecraft = Leo(-77015);
        var date = Start + TimeSpan.FromHours(1.0);
        spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(3.0, 400.0, -20.0), DeltaVAxes.Tnw));
        var window = new Window(Start, TimeSpan.FromHours(2.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        var opm = Opm.Parse(spacecraft.ToOpm(epoch: window.EndDate).ToXml());
        var read = Assert.Single(opm.GetManeuvers());
        Assert.Equal(DeltaVAxes.Icrf, read.Axes);

        // The fraction of the mass burned gives the fraction of the burn before the impulse
        double x = -read.MassChange / solution.Maneuvers[0].MassBefore;
        var back = read.Ignition + read.Duration * (1.0 / x + 1.0 / System.Math.Log(1.0 - x));
        double exact = System.Math.Abs(Ticks(back, date)) / TimeSpan.TicksPerSecond;
        double half = System.Math.Abs(Ticks(read.Ignition + read.Duration / 2.0, date)) / TimeSpan.TicksPerSecond;
        double dv = (read.DeltaV - solution.Maneuvers[0].DeltaV).Magnitude();
        _output.WriteLine($"MEASURE F OPM: burn of {read.Duration.TotalSeconds:F1} s, x {x:F4}; date from the ignition {exact:E2} s, by half the duration {half:E2} s; ΔV {dv:E2} m/s");
        Assert.True(exact < 1e-6, exact.ToString("R"));
        Assert.True(dv < 1e-12, dv.ToString("R"));

        // The same orbit from the message's burn
        var again = Leo(-77016);
        again.SetManeuvers(new DeltaVManeuver(back, read.DeltaV, read.Axes));
        double dr = (again.Propagate(window, new PropagationOptions()).GetStateVector(window.EndDate).Position -
                     solution.GetStateVector(window.EndDate).Position).Magnitude();
        _output.WriteLine($"MEASURE F OPM: the orbit of the burn read, {dr:E2} m after 1 h");
        Assert.True(dr < 1e-3, dr.ToString("R"));
    }

    [Fact]
    public void TheHold_DelaysTheNextManeuver_AndTheEnginesAndCentresAreThoseGiven()
    {
        var spacecraft = Leo(-77017, engines: 2);
        var engine = spacecraft.Engines.Last();
        var moon = new CelestialBody(301);
        var date = Start + TimeSpan.FromMinutes(10.0);
        var burn = new DeltaVManeuver(date, new Vector3(0.0, 10.0, 0.0), DeltaVAxes.Rtn, engine, TimeSpan.FromMinutes(5.0), moon);
        spacecraft.SetManeuvers(burn, new ProgradeAttitude());
        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(1.0)), new PropagationOptions());
        var executed = solution.Maneuvers[0];
        Assert.Equal(300.0, executed.ManeuverWindow.Length.TotalSeconds, 6);
        Assert.Equal(executed.ManeuverWindow.EndDate, solution.Maneuvers[1].Epoch);
        Assert.Same(engine, burn.Engine);

        // The transverse axis is about the Moon
        var state = solution.GetStateVector(executed.Epoch);
        var before = new StateVector(state.Position, state.Velocity - executed.DeltaV, state.Observer, state.Epoch, state.Frame)
            .RelativeTo(moon, Aberration.None).ToStateVector();
        var normal = before.Position.Cross(before.Velocity).Normalize();
        Assert.True((normal.Cross(before.Position.Normalize()) * 10.0 - executed.DeltaV).Magnitude() < 1e-9);

        // Two engines and none given
        spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(0.0, 10.0, 0.0), DeltaVAxes.Rtn));
        Assert.Throws<InvalidOperationException>(() => spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(1.0)), new PropagationOptions()));
    }

    [Fact]
    public void WithoutACentre_AboutTheSolarSystemBarycentre_OnlyTheIcrfNeedsNone()
    {
        var sun = new CelestialBody(10);
        var state = new StateVector(new Vector3(1.5e11, 0.0, 0.0), new Vector3(0.0, 29000.0, 1000.0), new Barycenter(0), Start, Frames.Frame.ICRF);
        var date = Start + TimeSpan.FromDays(1.0);
        var window = new Window(Start, TimeSpan.FromDays(2.0));
        var spacecraft = Craft(-77018, state);
        spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(1.0, 2.0, 3.0), DeltaVAxes.Icrf));
        var executed = Assert.Single(spacecraft.Propagate(window, new PropagationOptions()).Maneuvers);
        Assert.Equal(new Vector3(1.0, 2.0, 3.0), executed.DeltaV);

        spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(1.0, 2.0, 3.0), DeltaVAxes.Rtn));
        Assert.Contains("maneuverCenter", Assert.Throws<InvalidOperationException>(() => spacecraft.Propagate(window, new PropagationOptions())).Message);
        spacecraft.SetManeuvers(new DeltaVManeuver(date, new Vector3(1.0, 2.0, 3.0), DeltaVAxes.Rtn, maneuverCenter: sun));
        Assert.Single(spacecraft.Propagate(window, new PropagationOptions()).Maneuvers);
    }

    [Fact]
    public void ADeltaVOnTheIcrf_IsTurnedToTheFrameOfThePropagation()
    {
        var icrf = Leo(-77020);
        var ecliptic = Craft(-77021, icrf.InitialOrbitalParameters.ToStateVector().ToFrame(Frames.Frame.ECLIPJ2000));
        var window = new Window(Start, TimeSpan.FromHours(2.0));
        var components = new Vector3(3.0, -4.0, 12.0);
        var ends = new List<Vector3>();
        foreach (var spacecraft in new[] { icrf, ecliptic })
        {
            spacecraft.SetManeuvers(new DeltaVManeuver(Start + TimeSpan.FromHours(1.0), components, DeltaVAxes.Icrf));
            var solution = spacecraft.Propagate(window, Tight);
            var executed = Assert.Single(solution.Maneuvers);
            var turned = executed.DeltaV.Rotate(solution.Frame.ToFrame(Frames.Frame.ICRF, executed.Epoch).Rotation);
            Assert.True((turned - components).Magnitude() < 1e-14);
            ends.Add(solution.GetStateVector(window.EndDate).ToFrame(Frames.Frame.ICRF).Position);
        }

        double dr = (ends[0] - ends[1]).Magnitude();
        _output.WriteLine($"MEASURE F propagated in ECLIPJ2000: {dr:E2} m from ICRF after 2 h");
        Assert.True(dr < 3.3e-5, dr.ToString("R")); // twice the worst of the three platforms
    }

    [Fact]
    public void ThePreview_IsTheDeltaVOfTheRun_AndChangesNothing()
    {
        var spacecraft = Leo(-77019);
        var date = Start + TimeSpan.FromMinutes(10.0);
        var burn = new DeltaVManeuver(date, new Vector3(1.0, 10.0, -2.0), DeltaVAxes.Tnw);
        spacecraft.SetManeuvers(burn);
        var solution = spacecraft.Propagate(new Window(Start, TimeSpan.FromHours(1.0)), new PropagationOptions());
        var executed = solution.Maneuvers[0];
        var after = solution.GetStateVector(executed.Epoch);
        var atBurn = new StateVector(after.Position, after.Velocity - executed.DeltaV, after.Observer, after.Epoch, after.Frame);
        Assert.True((burn.ComputeDeltaV(atBurn) - executed.DeltaV).Magnitude() < 1e-12);
        Assert.Equal(-600.0, burn.ComputeEventValue(spacecraft.InitialOrbitalParameters.ToStateVector()), 6);
        Assert.Equal(CrossingDirection.NegativeToPositive, burn.EventCrossingDirection);
        Assert.Equal(date, burn.Epoch);
        Assert.Equal(TimeScale.UTC, burn.Epoch.Scale);
        Assert.Equal(new Vector3(1.0, 10.0, -2.0), burn.Components);
        Assert.Equal(DeltaVAxes.Tnw, burn.Axes);
        Assert.Single(spacecraft.ExecutedManeuvers);
    }

    [Fact]
    public void TheConstructor_RefusesWhatIsNoBurn()
    {
        var dv = new Vector3(1.0, 0.0, 0.0);
        Assert.Equal("axes", Assert.Throws<ArgumentException>(() => new DeltaVManeuver(Start, dv, DeltaVAxes.Other)).ParamName);
        Assert.Equal("axes", Assert.Throws<ArgumentOutOfRangeException>(() => new DeltaVManeuver(Start, dv, (DeltaVAxes)17)).ParamName);
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            foreach (var vector in new[] { new Vector3(bad, 0, 0), new Vector3(0, bad, 0), new Vector3(0, 0, bad) })
            {
                Assert.Equal("deltaV", Assert.Throws<ArgumentException>(() => new DeltaVManeuver(Start, vector, DeltaVAxes.Icrf)).ParamName);
            }
        }

        Assert.Equal("holdDuration", Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DeltaVManeuver(Start, dv, DeltaVAxes.Icrf, holdDuration: TimeSpan.FromSeconds(-1.0))).ParamName);
    }
}
