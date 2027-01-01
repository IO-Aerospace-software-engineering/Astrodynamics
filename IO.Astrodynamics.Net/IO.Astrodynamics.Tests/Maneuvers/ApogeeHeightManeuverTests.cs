using IO.Astrodynamics.Tests.Propagators;
using System;
using System.Linq;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Maneuvers
{
    public class ApogeeHeightManeuverTests
    {
        private readonly ITestOutputHelper _output;

        public ApogeeHeightManeuverTests(ITestOutputHelper output)
        {
            _output = output;
            TestKernels.EnsureSolarSystem();
        }

        // Relative agreements with the Hohmann closed form, worst: ΔV 1.33e-14, apogee radius after the burn 1.01e-15, on
        // Linux x64, Windows x64 and macOS arm64 alike (CI run 43595588856, 2026-11-14); twice the worst
        private const double HohmannDeltaVRelative = 2.7e-14;
        private const double HohmannApogeeRelative = 2.1e-15;

        /// <summary>
        /// The target of an <see cref="ApogeeHeightManeuver"/> is a radius from the centre of the maneuver centre, in m, not an
        /// altitude (#677): from a 400 km circular orbit about the Earth, a target of R + 1 000 km gives the first burn of the
        /// Hohmann transfer to that radius and an apogee at that radius after the burn, both computed here by vis-viva.
        /// </summary>
        [Fact]
        public void TargetIsARadiusFromTheCentre()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            double mu = earth.GM;
            double r1 = earth.EquatorialRadius + 400e3;
            double r2 = earth.EquatorialRadius + 1000e3;
            var state = new StateVector(new Vector3(r1, 0.0, 0.0), new Vector3(0.0, System.Math.Sqrt(mu / r1), 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-1110, "GenericSpacecraft1110", 1000.0, state, 3000.0, new Clock("GenericClk1110", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            var maneuver = new ApogeeHeightManeuver(r2, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero, earth);

            var after = maneuver.TryExecute(state).sv;

            // The first burn of the Hohmann transfer from r1 to r2
            double hohmann = System.Math.Sqrt(mu / r1) * (System.Math.Sqrt(2.0 * r2 / (r1 + r2)) - 1.0);
            double deltaV = System.Math.Abs(maneuver.DeltaV.Magnitude() - hohmann) / hohmann;
            // The apogee after the burn by vis-viva from the state after it, at the perigee: a = 1 / (2 / r − v² / μ), r_a = 2a − r
            double r = after.Position.Magnitude();
            double v = after.Velocity.Magnitude();
            double a = 1.0 / (2.0 / r - v * v / mu);
            double apogee = System.Math.Abs(2.0 * a - r - r2) / r2;
            _output.WriteLine($"MEASURE #677 apogee radius target: ΔV {maneuver.DeltaV.Magnitude():R} m/s against {hohmann:R} m/s, relative {deltaV:E2}; " +
                              $"apogee {2.0 * a - r:R} m against {r2:R} m, relative {apogee:E2}");
            Assert.True(deltaV <= HohmannDeltaVRelative, $"ΔV relative {deltaV:E3}");
            Assert.True(apogee <= HohmannApogeeRelative, $"apogee relative {apogee:E3}");
        }

        [Fact]
        public void Create()
        {
            FuelTank fuelTank10 = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank10, "model 1", "sn1");

            ApogeeHeightManeuver apogeeHeightManeuver = new ApogeeHeightManeuver(151000000.0, eng, new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB), TimeSpan.FromDays(1.0), TestHelpers.EarthWithKernelGm);

            Assert.NotNull(apogeeHeightManeuver.Engine);
            Assert.Equal(TimeSpan.FromDays(1.0), apogeeHeightManeuver.HoldDuration);
            LabelAssert.Equal(new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB), apogeeHeightManeuver.MinEpoch);
            Assert.Equal(151000000.0, apogeeHeightManeuver.TargetApogeeRadius);
        }

        [Fact]
        public void Create2()
        {
            FuelTank fuelTank10 = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank10, "model 1", "sn1");

            ApogeeHeightManeuver apogeeHeightManeuver = new ApogeeHeightManeuver(new KeplerianElements(151000000, 0.0, 0.0, 0.0, 0.0, 0.0, TestHelpers.Earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF),
                eng,
                new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB),
                TimeSpan.FromDays(1.0));

            Assert.NotNull(apogeeHeightManeuver.Engine);
            Assert.Equal(TimeSpan.FromDays(1.0), apogeeHeightManeuver.HoldDuration);
            LabelAssert.Equal(new TimeSystem.Time(new DateTime(2021, 01, 01),TimeScale.TDB), apogeeHeightManeuver.MinEpoch);
            Assert.Equal(151000000.0, apogeeHeightManeuver.TargetApogeeRadius);
        }

        [Fact]
        public void TryExecuteIncreaseApogee()
        {
            var orbitalParams = new StateVector(new Vector3(6678000.0, 0.0, 0.0), new Vector3(0.0, 7727.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));

            ApogeeHeightManeuver maneuver = new ApogeeHeightManeuver(42164000.0, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero, TestHelpers.EarthWithKernelGm);

            var res = maneuver.TryExecute(orbitalParams);
            // The state after the impulse, the given state unchanged (#588)
            LabelAssert.Equal(new StateVector(orbitalParams.Position, orbitalParams.Velocity + maneuver.DeltaV, orbitalParams.Observer, orbitalParams.Epoch, orbitalParams.Frame), res.sv);
            LabelAssert.Equal(new StateOrientation(Quaternion.Identity, Vector3.Zero, orbitalParams.Epoch, orbitalParams.Frame), res.so);
            Assert.Equal(new Vector3(0.0, 2424.6084273080614, 0.0), maneuver.DeltaV);
            // The burn's acceleration centred on the impulse (#335): 11:59:51.2365604, 0.5455 of the burn before it (1.93 s
            // later than the 0.666 of 11:59:49.3018440 before 11.0.0)
            TimelineRules.AssertThrustWindow(orbitalParams.Epoch, maneuver.DeltaV.Magnitude(), 450.0, TimeSpan.FromSeconds(16.0632973), maneuver.ThrustWindow);
            LabelAssert.Equal(maneuver.ThrustWindow, maneuver.ManeuverWindow);
            Assert.Equal(803.16486707364015, maneuver.FuelBurned);
        }
        
        [Fact]
        public void TryExecuteDecreaseApogee()
        {
            var orbitalParams = new StateVector(new Vector3(42164000.0, 0.0, 0.0), new Vector3(0.0, 3075.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));

            ApogeeHeightManeuver maneuver = new ApogeeHeightManeuver(6678000.0, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero, TestHelpers.EarthWithKernelGm);

            var res = maneuver.TryExecute(orbitalParams);
            // The state after the impulse, the given state unchanged (#588)
            LabelAssert.Equal(new StateVector(orbitalParams.Position, orbitalParams.Velocity + maneuver.DeltaV, orbitalParams.Observer, orbitalParams.Epoch, orbitalParams.Frame), res.sv);
            LabelAssert.Equal(new StateOrientation(new Quaternion(0.0,-1.0,0.0,0.0), Vector3.Zero, orbitalParams.Epoch, orbitalParams.Frame), res.so);
            Assert.Equal(new Vector3(0.0, -1467.1724438487042, 0.0), maneuver.DeltaV);
            // The burn's acceleration centred on the impulse (#335): 11:59:54.3286628 (11:59:52.8416993 before 11.0.0)
            TimelineRules.AssertThrustWindow(orbitalParams.Epoch, maneuver.DeltaV.Magnitude(), 450.0, TimeSpan.FromSeconds(10.7481993), maneuver.ThrustWindow);
            LabelAssert.Equal(maneuver.ThrustWindow, maneuver.ManeuverWindow);
            Assert.Equal(537.40996740060154, maneuver.FuelBurned);
        }

        /// <summary>
        /// The OPM parameters of an executed impulse are its own ignition, duration, mass and delta-V in CCSDS units (km/s,
        /// the delta-V divided by 1000, the mass expelled negative); an impulse not executed has none.
        /// </summary>
        [Fact]
        public void ToOpmManeuverParameters_AreTheExecutedImpulseInCcsdsUnits()
        {
            var orbitalParams = new StateVector(new Vector3(6678000.0, 0.0, 0.0), new Vector3(0.0, 7727.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var spc = new Spacecraft(-1108, "GenericSpacecraft1108", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk1108", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            var maneuver = new ApogeeHeightManeuver(42164000.0,
                spc.Engines.First(),
                new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB),
                TimeSpan.Zero,
                TestHelpers.EarthWithKernelGm);

            Assert.Throws<InvalidOperationException>(() => maneuver.ToOpmManeuverParameters());

            maneuver.TryExecute(orbitalParams);
            var parameters = maneuver.ToOpmManeuverParameters("ICRF", new[] { "apogee" });
            // The ignition in UTC, the time system of the OPM, whatever the frame of the thrust window (#479)
            Assert.Equal(maneuver.ThrustWindow!.Value.StartDate.ToUtc().DateTime, parameters.ManEpochIgnition);
            Assert.Equal(maneuver.ThrustWindow.Value.Length.TotalSeconds, parameters.ManDurationSeconds);
            Assert.Equal(-maneuver.FuelBurned, parameters.ManDeltaMass);
            Assert.Equal("ICRF", parameters.ManRefFrame);
            Assert.Equal(maneuver.DeltaV.X / 1000.0, parameters.ManDv1);
            Assert.Equal(maneuver.DeltaV.Y / 1000.0, parameters.ManDv2);
            Assert.Equal(maneuver.DeltaV.Z / 1000.0, parameters.ManDv3);
            Assert.Equal(new[] { "apogee" }, parameters.Comments);
        }

        // The delta-V of an execution in ICRF, ECLIPJ2000 and GCRF against the vis-viva closed form in that frame, relative:
        // a rounding bound, not a measurement. The state rotated to the frame keeps |r| and |v| within 4 ε of r and v (ε =
        // 2^-52); vis-viva magnifies them by v/Δv = 3.19 and 0.568 v_p/Δv = 2.38 (Δv = 2424.6 m/s, v_p = 10151.6 m/s), and
        // its own arithmetic adds about 4 ε of v_p, v_p/Δv = 4.19: (4·3.19 + 4·2.38 + 4·4.19) ε = 39 ε = 8.7e-15, rounded
        // up. Measured 0 (ICRF, GCRF) and 4.006e-16 (ECLIPJ2000) on Linux x64 (2026-11-29); a delta-V in the wrong frame is
        // off by 0.4 (23.4°)
        private const double ClosedFormDeltaVRelative = 9.0e-15;

        /// <summary>
        /// Without a label, <c>ToOpmManeuverParameters</c> writes as <c>MAN_REF_FRAME</c> the CCSDS name of the frame its
        /// components are in, the frame of the state the impulse was executed on (#763): <c>GCRF</c> for
        /// <see cref="Frames.Frame.ICRF"/> about the Earth, the frame's own name otherwise (#339); before, <c>EME2000</c>
        /// whatever the frame, 23.4° off for an ECLIPJ2000 delta-V. The reference: the first burn of the transfer from the
        /// perigee of the LEO (6 678 km, 7 727 m/s, r·v = 0) to an apogee of 42 164 km, by vis-viva,
        /// (√(μ (2/r − 2/(r + r_a))) − |v|) v̂, along the velocity of the state in that frame, so that the components written
        /// are those of that frame. A label given is written as given, the components unchanged.
        /// </summary>
        [Theory]
        [InlineData("ICRF", -7631)]
        [InlineData("ECLIPJ2000", -7632)]
        [InlineData("GCRF", -7633)]
        public void ToOpmManeuverParameters_ByDefault_NamesTheFrameOfTheDeltaV(string frameName, int naifId)
        {
            var earth = TestHelpers.EarthWithKernelGm;
            var frame = frameName switch { "ECLIPJ2000" => Frames.Frame.ECLIPJ2000, "GCRF" => Frames.Frame.GCRF, _ => Frames.Frame.ICRF };
            const double r = 6678000.0, v = 7727.0, ra = 42164000.0;
            var icrf = new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, v, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var state = frame == Frames.Frame.ICRF ? icrf : icrf.ToFrame(frame).ToStateVector();
            var spc = new Spacecraft(naifId, $"Opm{-naifId}", 1000.0, state, 3000.0, new Clock($"Opm{-naifId}_CLK", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            var maneuver = new ApogeeHeightManeuver(ra, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero, earth);
            spc.SetManeuvers(maneuver);

            maneuver.TryExecute(state);
            var parameters = maneuver.ToOpmManeuverParameters();

            // The CCSDS name of the frame of the state: GCRF for the ICRF about the Earth, the others by their own name
            Assert.Equal(frameName == "ICRF" ? "GCRF" : frameName, parameters.ManRefFrame);
            Assert.Equal(maneuver.DeltaV.X / 1000.0, parameters.ManDv1);
            Assert.Equal(maneuver.DeltaV.Y / 1000.0, parameters.ManDv2);
            Assert.Equal(maneuver.DeltaV.Z / 1000.0, parameters.ManDv3);
            Assert.Same(frame, maneuver.DeltaVFrame);

            // The components are those of that frame: vis-viva along the velocity of the state in it
            double dv = System.Math.Sqrt(earth.GM * (2.0 / r - 2.0 / (r + ra))) - v;
            var expected = state.Velocity / state.Velocity.Magnitude() * dv;
            var written = new Vector3(parameters.ManDv1, parameters.ManDv2, parameters.ManDv3) * 1000.0;
            double relative = (written - expected).Magnitude() / dv;
            _output.WriteLine($"MEASURE #763 {frameName}: the delta-V written against vis-viva in the frame, relative {relative:E3}; " +
                              $"angle to the ICRF components {System.Math.Acos(System.Math.Clamp(written.Dot(new Vector3(0.0, dv, 0.0)) / (written.Magnitude() * dv), -1.0, 1.0)):E3} rad");
            Assert.True(relative <= ClosedFormDeltaVRelative, $"{frameName}: relative {relative:E3}");

            // A label given is written as given, the components unchanged
            var labelled = maneuver.ToOpmManeuverParameters("EME2000");
            Assert.Equal("EME2000", labelled.ManRefFrame);
            Assert.Equal(parameters.ManDv1, labelled.ManDv1);
            Assert.Equal(parameters.ManDv2, labelled.ManDv2);
            Assert.Equal(parameters.ManDv3, labelled.ManDv3);
        }

        /// <summary>
        /// The frame of the delta-V is a value of the last run, cleared by the re-arm with the delta-V and the windows
        /// (decision 52 of #668): after it, the parameters of an impulse not executed throw, with or without a label.
        /// </summary>
        [Fact]
        public void ToOpmManeuverParameters_AfterTheReArm_Throws()
        {
            var state = new StateVector(new Vector3(6678000.0, 0.0, 0.0), new Vector3(0.0, 7727.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ECLIPJ2000);
            var spc = new Spacecraft(-7634, "Opm7634", 1000.0, state, 3000.0, new Clock("Opm7634_CLK", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            var maneuver = new ApogeeHeightManeuver(42164000.0, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero,
                TestHelpers.EarthWithKernelGm);
            spc.SetManeuvers(maneuver);
            maneuver.TryExecute(state);
            Assert.Equal("ECLIPJ2000", maneuver.ToOpmManeuverParameters().ManRefFrame);

            spc.ResetPropagation();

            Assert.Null(maneuver.DeltaVFrame);
            Assert.Throws<InvalidOperationException>(() => maneuver.ToOpmManeuverParameters());
            Assert.Throws<InvalidOperationException>(() => maneuver.ToOpmManeuverParameters("ECLIPJ2000"));
        }

        /// <summary>A target orbit in another frame than the spacecraft's initial state is rejected by the plan, no more by
        /// the constructor (decision 65 of #668, decided by S. Guillet, 2026-11-23).</summary>
        [Fact]
        public void ATargetOrbitInAnotherFrame_IsRejectedByThePlan()
        {
            var orbitalParams = new StateVector(new Vector3(6678000.0, 0.0, 0.0), new Vector3(0.0, 7727.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var spc = new Spacecraft(-1109, "GenericSpacecraft1109", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk1109", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            var target = new KeplerianElements(42164000.0, 0.0, 0.0, 0.0, 0.0, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ECLIPJ2000);

            var maneuver = new PlaneAlignmentManeuver(target, spc.Engines.First(), TimeSystem.Time.J2000Tdb, TimeSpan.Zero);
            Assert.Equal("maneuvers", Assert.Throws<ArgumentException>(() => spc.SetManeuvers(maneuver)).ParamName);
        }

        // #686: the apogee of the issue's near-circular elements is 7178 km (PerigeeHeightManeuverTests.Issue686Elements);
        // it was 0
        [Fact]
        public void Create_FromNearCircularElements_TargetsTheirApogeeRadius()
        {
            var ke = PerigeeHeightManeuverTests.Issue686Elements();
            FuelTank fuelTank = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank, "model 1", "sn1");
            var maneuver = new ApogeeHeightManeuver(ke, eng, TimeSystem.Time.J2000Tdb, TimeSpan.Zero);
            double error = System.Math.Abs(maneuver.TargetApogeeRadius / 7178e3 - 1.0);
            _output.WriteLine($"MEASURE #686 issue elements: TargetApogee against 7178 km {error:E3}");
            Assert.True(error <= PerigeeHeightManeuverTests.Issue686Tolerance, $"{error:E3}");
        }
}
}
