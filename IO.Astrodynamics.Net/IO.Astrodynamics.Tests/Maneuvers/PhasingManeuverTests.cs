using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Tests.Propagators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers
{
    public class PhasingManeuverTests
    {
        private const double Deg = Astrodynamics.Constants.Deg2Rad;

        private readonly ITestOutputHelper _output;

        public PhasingManeuverTests(ITestOutputHelper output)
        {
            _output = output;
            TestKernels.EnsureSolarSystem();
        }

        [Fact]
        public void Create()
        {
            FuelTank fuelTank10 = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank10, "model 1", "sn1");

            PhasingManeuver maneuver = new PhasingManeuver(3.0, 2, eng, new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB), TestHelpers.EarthWithKernelGm);

            Assert.NotNull(maneuver.Engine);
            // No hold before the burn: the phasing maneuver takes none, the burn sets 0.9 N T2 (decision 51 of #668)
            Assert.Equal(TimeSpan.Zero, maneuver.HoldDuration);
            LabelAssert.Equal(new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB), maneuver.MinEpoch);
            Assert.Equal(3.0, maneuver.TargetTrueLongitude);
            Assert.Equal((uint)2, maneuver.RevolutionNumber);
        }

        /// <summary>
        /// A revolution number of 0 and a true longitude that is not finite are refused by the constructors, naming the
        /// parameter (#810, step 10 of #850). Before, they were accepted, and the burn threw
        /// <see cref="ArgumentException"/> naming <c>seconds</c> inside the run, from the hold 0.9 N T₂ of an infinite or NaN
        /// T₂.
        /// </summary>
        [Theory]
        [InlineData("orbit", 0.0, 0u, "revolutionNumber")]
        [InlineData("longitude", 0.0, 0u, "revolutionNumber")]
        [InlineData("longitude", double.NaN, 1u, "trueLongitude")]
        [InlineData("longitude", double.PositiveInfinity, 1u, "trueLongitude")]
        [InlineData("longitude", double.NegativeInfinity, 1u, "trueLongitude")]
        public void Constructors_RefuseRevolutionNumber0AndANonFiniteTrueLongitude(string constructor, double trueLongitude,
            uint revolutions, string parameter)
        {
            // Arrange
            var target = new KeplerianElements(42164000.0, 0.0, 0.0, 0.0, 0.0, 0.5, TestHelpers.EarthWithKernelGm,
                TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            // Act
            var exception = Record.Exception(() => constructor == "orbit"
                ? new PhasingManeuver(target, revolutions)
                : new PhasingManeuver(trueLongitude, revolutions, maneuverCenter: TestHelpers.EarthWithKernelGm));

            // Assert
            var rejected = Assert.IsType<ArgumentOutOfRangeException>(exception);
            Assert.Equal(parameter, rejected.ParamName);
        }

        [Fact]
        public void Execute()
        {
            var orbitalParams = new KeplerianElements(42164000.0, 0.0, 0.0, 0.0, 0.0, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var targtOrbitalParams = new KeplerianElements(42164000.0, 0.0, 0.0, 0.0, 0.0, 345.0 * Astrodynamics.Constants.Deg2Rad, TestHelpers.EarthWithKernelGm,
                TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            PhasingManeuver maneuver = new PhasingManeuver(targtOrbitalParams, 3, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB));
            var atStart = orbitalParams.ToStateVector();
            maneuver.TryExecute(atStart);

            Assert.Equal(new Vector3(0.0, 14.039767793719875, 0.0), maneuver.DeltaV,TestHelpers.VectorComparer);
            Assert.Equal(6.0351723087570868, maneuver.FuelBurned,3);
            // The burn's acceleration centred on the impulse (#335): from 11:59:59.9396163 (11:59:59.9196115 at 0.666 of
            // the burn before 11.0.0); the maneuver window its hold from there
            TimelineRules.AssertThrustWindow(atStart.Epoch, maneuver.DeltaV.Magnitude(), 450.0, TimeSpan.FromSeconds(0.1207034), maneuver.ThrustWindow);
            LabelAssert.Equal(new Window(maneuver.ThrustWindow!.Value.StartDate, TimeSpan.Parse("2.17:31:12.7762440")), maneuver.ManeuverWindow);
        }

        // ---------------------------------------------------------------------------------------------------------------
        // The true-longitude constructor (#588): a virtual target on the spacecraft's current orbit, Δθ = λ − λ_sc(burn)
        // ---------------------------------------------------------------------------------------------------------------

        // The orbits of the closed-form tests: the circular orbit of Execute, and an inclined eccentric orbit
        private static KeplerianElements Orbit(string orbit, double meanAnomaly, CelestialItem center, TimeSystem.Time epoch) => orbit switch
        {
            "circular" => new KeplerianElements(42164000.0, 0.0, 0.0, 0.0, 0.0, meanAnomaly, center, epoch, Frames.Frame.ICRF),
            "eccentric" => new KeplerianElements(10000000.0, 0.2, 0.5, 0.3, 1.1, meanAnomaly, center, epoch, Frames.Frame.ICRF),
            _ => throw new ArgumentOutOfRangeException(nameof(orbit))
        };

        // The longitude of the perigee Ω + ω of the orbits above, the true longitude of the spacecraft at the burn
        private static double PerigeeLongitude(string orbit) => orbit == "circular" ? 0.0 : 0.3 + 1.1;

        private static Spacecraft NewSpacecraft(int naifId, IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit)
        {
            var spc = new Spacecraft(naifId, $"Phasing{-naifId}", 1000.0, orbit, 3000.0, new Clock($"Phasing{-naifId}Clk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            return spc;
        }

        /// <summary>
        /// The phasing orbit of the two-body closed form, written here: the target Δθ ahead on the orbit
        /// <paramref name="k"/> (behind beyond π) is reached after N revolutions of the orbit of period
        /// T₂ = T₁ − t(Δθ) / N, t(Δθ) the time from the perigee to Δθ by Kepler's equation in (−T₁/2, T₁/2], of semi-major
        /// axis a₂ = (√μ T₂ / 2π)^(2/3); the burn at the perigee, ΔV = √(μ (2 / r_p − 1 / a₂)) − v_p by vis-viva.
        /// </summary>
        private static (double T2, double A2, double DeltaV) ClosedFormPhasing(KeplerClosedForm k, double deltaTheta, uint revolutions)
        {
            double m = k.MeanOfTrue(KeplerClosedForm.Normalized(deltaTheta));
            if (m > System.Math.PI) m -= 2.0 * System.Math.PI;
            double t2 = k.T - m / k.N / revolutions;
            double a2 = System.Math.Cbrt(k.Mu * System.Math.Pow(t2 / (2.0 * System.Math.PI), 2.0));
            double rp = k.PerigeeRadius;
            return (t2, a2, System.Math.Sqrt(k.Mu * (2.0 / rp - 1.0 / a2)) - k.SpeedAt(rp));
        }

        private static KeplerClosedForm ClosedForm(StateVector sv, double t0)
        {
            var local = sv.RelativeTo(sv.Observer, Aberration.None).ToStateVector();
            return new KeplerClosedForm(sv.Observer.GM, local.Position, local.Velocity, t0);
        }

        /// <summary>
        /// The true-longitude constructor no longer throws at its burn (#588: TargetOrbit was null and Execute dereferenced
        /// it): the circular orbit of <see cref="Execute"/> with a target at 345°, 15° behind, after 3 revolutions, the
        /// delta-V of the closed form, the same as the target-orbit constructor's with the target at 345° on that orbit.
        /// </summary>
        [Fact]
        public void ExecuteFromTargetTrueLongitude()
        {
            var orbitalParams = Orbit("circular", 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb);
            var spc = NewSpacecraft(-666, orbitalParams);
            PhasingManeuver maneuver = new PhasingManeuver(345.0 * Deg, 3, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TestHelpers.EarthWithKernelGm);
            Assert.Null(maneuver.TargetOrbit);

            var (_, _, dv) = ClosedFormPhasing(ClosedForm(orbitalParams.ToStateVector(), 0.0), 345.0 * Deg, 3);
            var atStart = orbitalParams.ToStateVector();
            maneuver.TryExecute(atStart);

            double error = System.Math.Abs(maneuver.DeltaV.Y - dv);
            _output.WriteLine($"MEASURE #588 345 deg, 3 rev: dV {maneuver.DeltaV.Y:R} m/s, closed form {dv:R} m/s, |delta| {error:E2} m/s");
            Assert.True(error < DeltaVTolerance, $"{error:E2}");
            Assert.Equal(0.0, maneuver.DeltaV.X);
            Assert.Equal(0.0, maneuver.DeltaV.Z);
        }

        /// <summary>
        /// Through TryExecute at the perigee, the delta-V and the hold of the true-longitude constructor against the
        /// two-body closed form, on a circular and an eccentric inclined orbit, the target ahead (30°) and behind (330°),
        /// after 1 and 3 revolutions; and the target-orbit constructor with the target on the same orbit at that phase
        /// gives the same delta-V, the formula of #588 being the target-orbit formula with the current orbit's angular
        /// momentum.
        /// </summary>
        [Theory]
        [InlineData("circular", 30.0, 1u)]
        [InlineData("circular", 30.0, 3u)]
        [InlineData("circular", 330.0, 1u)]
        [InlineData("circular", 330.0, 3u)]
        [InlineData("eccentric", 30.0, 1u)]
        [InlineData("eccentric", 30.0, 3u)]
        [InlineData("eccentric", 330.0, 1u)]
        [InlineData("eccentric", 330.0, 3u)]
        public void TryExecute_TheTwoBodyClosedForm(string orbit, double phaseDeg, uint revolutions)
        {
            var center = TestHelpers.EarthWithKernelGm;
            var epoch = TimeSystem.Time.J2000Tdb;
            var initial = Orbit(orbit, 0.0, center, epoch);
            double deltaTheta = phaseDeg * Deg;
            var k = ClosedForm(initial.ToStateVector(), 0.0);
            var (t2, _, dv) = ClosedFormPhasing(k, deltaTheta, revolutions);

            var spc = NewSpacecraft(-5881, initial);
            var maneuver = new PhasingManeuver(PerigeeLongitude(orbit) + deltaTheta, revolutions, spc.Engines.First(), TimeSystem.Time.J2000Tdb, center);
            var sv = initial.ToStateVector();
            var velocity = sv.Velocity;
            maneuver.TryExecute(sv);

            double dvError = System.Math.Abs(maneuver.DeltaV.Dot(velocity.Normalize()) - dv);
            double alongError = (maneuver.DeltaV - velocity.Normalize() * maneuver.DeltaV.Dot(velocity.Normalize())).Magnitude();
            double holdError = System.Math.Abs(maneuver.HoldDuration.TotalSeconds - 0.9 * revolutions * t2);

            // The target-orbit constructor with the target on the same orbit at Δθ: its mean anomaly from the closed form
            var target = Orbit(orbit, k.MeanOfTrue(deltaTheta), center, epoch);
            var reference = new PhasingManeuver(target, revolutions, NewSpacecraft(-5882, initial).Engines.First(), epoch);
            reference.TryExecute(initial.ToStateVector());
            double pathsError = (maneuver.DeltaV - reference.DeltaV).Magnitude();

            _output.WriteLine($"MEASURE #588 TryExecute {orbit} {phaseDeg} deg {revolutions} rev: dV {dv:F6} m/s, |dV - closed form| {dvError:E2} m/s, " +
                              $"off the velocity {alongError:E2} m/s, |hold - 0.9 N T2| {holdError:E2} s, |dV - target-orbit path| {pathsError:E2} m/s");
            Assert.True(dvError < DeltaVTolerance, $"{dvError:E2}");
            Assert.True(alongError < RoundingTolerance, $"{alongError:E2}");
            Assert.True(holdError < HoldTolerance, $"{holdError:E2}");
            Assert.True(pathsError < PathsTolerance, $"{pathsError:E2}");
        }

        /// <summary>
        /// In a propagation about a point-mass Earth, on both integrators: the spacecraft of the eccentric orbit, from
        /// 949.999 s before its perigee, burns at the perigee of the closed form with the closed-form delta-V,
        /// and after N revolutions of the phasing orbit is where the virtual target is, the target on the initial orbit
        /// Δθ ahead at the burn carried by Kepler's equation, back at the perigee.
        /// </summary>
        [Theory]
        [InlineData("RK", 30.0, 1u)]
        [InlineData("RK", 30.0, 3u)]
        [InlineData("RK", 330.0, 1u)]
        [InlineData("RK", 330.0, 3u)]
        [InlineData("VV", 30.0, 1u)]
        [InlineData("VV", 30.0, 3u)]
        [InlineData("VV", 330.0, 1u)]
        [InlineData("VV", 330.0, 3u)]
        public void Propagation_MeetsTheVirtualTarget(string integrator, double phaseDeg, uint revolutions)
        {
            var center = TestHelpers.EarthWithKernelGm;
            var start = TimeSystem.Time.J2000Tdb;
            double deltaTheta = phaseDeg * Deg;
            // The perigee 1 ms before the end of the Velocity-Verlet step of 950 s, which fires at the end of the step that
            // holds the crossing
            double n = System.Math.Sqrt(center.GM / System.Math.Pow(10000000.0, 3.0));
            var initial = Orbit("eccentric", 2.0 * System.Math.PI - n * (950.0 - 1.0e-3), center, start);
            var k = ClosedForm(initial.ToStateVector(), 0.0);
            double tBurn = k.NextApsis(0.0, false);
            var (t2, _, dv) = ClosedFormPhasing(k, deltaTheta, revolutions);
            double tArrival = tBurn + revolutions * t2;

            // The virtual target: Δθ ahead on the initial orbit at the burn, carried by Kepler's equation
            var (rt, vt) = k.StateAtTrue(deltaTheta);
            var (targetAtArrival, _) = new KeplerClosedForm(k.Mu, rt, vt, tBurn).StateAt(tArrival);

            var spc = NewSpacecraft(integrator == "RK" ? -5883 : -5884, initial);
            var maneuver = new PhasingManeuver(PerigeeLongitude("eccentric") + deltaTheta, revolutions, spc.Engines.First(), start, center);
            spc.SetManeuvers(maneuver);
            var window = new Window(start, PropagationTimeArgument.Tt.EpochAt(start, tArrival + 600.0));
            IntegratorOptions NewIntegrator() => integrator == "RK" ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 } : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) };
            var solution = spc.Propagate(window, new PropagationOptions { Integrator = NewIntegrator(), ThirdBodies = [center], CovariancePropagation = CovariancePropagationOptions.None });

            Assert.Equal(2, solution.Segments.Count);
            double burnError = PropagationTimeArgument.Tt.SecondsBetween(start, solution.Segments[1].BaseEpoch) - tBurn;
            double dvError = System.Math.Abs(maneuver.DeltaV.Magnitude() - System.Math.Abs(dv));
            var (position, _) = solution.InterpolateAtElapsed(tArrival);
            double separation = (position - targetAtArrival).Magnitude();
            double angle = position.Angle(targetAtArrival);

            _output.WriteLine($"MEASURE #588 propagation {integrator} {phaseDeg} deg {revolutions} rev: burn - closed form {burnError:E2} s, " +
                              $"|dV - closed form| {dvError:E2} m/s (dV {dv:F6} m/s), at N T2 {separation:E2} m and {angle:E2} rad from the virtual target");
            if (integrator == "RK")
            {
                // RK7(8) fires within 1.5e-7 s of the Keplerian epoch, the 100 ns tick of the label included (#569)
                Assert.True(System.Math.Abs(burnError) < 1.5e-7, $"{burnError:E2}");
                Assert.True(dvError < RkDeltaVTolerance, $"{dvError:E2}");
                Assert.True(separation < RkSeparationTolerance, $"{separation:E2}");
            }
            else
            {
                // Velocity-Verlet fires at the end of the step that holds the perigee, 950 s, to the tick of the label
                Assert.True(System.Math.Abs(burnError - 1.0e-3) < 1.0e-7, $"{burnError:E2}");
                Assert.True(dvError < VvDeltaVTolerance, $"{dvError:E2}");
                Assert.True(separation < VvSeparationTolerance, $"{separation:E2}");
            }
        }

        // Twice the worst value over Linux x64, Windows x64 and macOS arm64, .NET 10, Release (CI of #589, 2026-11-05): the
        // delta-V of TryExecute against the closed form 9.23e-9 m/s (eccentric orbit; 5.19e-10 m/s circular), against the
        // target-orbit path 1.83e-12 m/s (Windows, eccentric orbit; 4.55e-13 m/s on Linux and macOS), off the velocity
        // 1.48e-14 m/s, the hold 2.22e-7 s, the same on the three platforms otherwise
        private const double DeltaVTolerance = 2.0e-8;
        private const double HoldTolerance = 5.0e-7;
        private const double PathsTolerance = 3.7e-12;
        private const double RoundingTolerance = 1.0e-12;

        // The propagations, Linux x64, Windows x64 and macOS arm64, .NET 10, Release (CI of #589, 2026-11-05): RK7(8) at
        // 1e-12, the delta-V 1.29e-8 m/s and the separation from the virtual target 1.36e-3 m; Velocity-Verlet at 1 s,
        // 2.01e-4 m/s and 49.1 m (the burn 1 ms after the perigee, 7.7 m along the orbit), the same on the three platforms.
        // Twice the worst value, rounded up
        private const double RkDeltaVTolerance = 3.0e-8;
        private const double RkSeparationTolerance = 3.0e-3;
        private const double VvDeltaVTolerance = 5.0e-4;
        private const double VvSeparationTolerance = 100.0;
    }
}
