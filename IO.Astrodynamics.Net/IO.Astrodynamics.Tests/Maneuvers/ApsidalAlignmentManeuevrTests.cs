using IO.Astrodynamics.Tests.Propagators;
using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Maneuvers
{
    public class ApsidalAlignmentManeuevrTests
    {
        public ApsidalAlignmentManeuevrTests()
        {
            TestKernels.EnsureSolarSystem();
        }

        [Fact]
        public void Create()
        {
            CelestialBody sun = new CelestialBody(Stars.Sun);

            var ke = new KeplerianElements(150000000.0, 0.0, 0.0, 0.0, 0.0, 0.0, sun, new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB),
                Frames.Frame.ECLIPJ2000);
            Clock clk1 = new Clock("My clock", 256);
            Payload pl1 = new Payload("pl1", 300, "sn");
            Spacecraft spc1 = new Spacecraft(-1001, "MySpacecraft", 1000.0, ke, 10000.0, clk1);
            FuelTank fuelTank10 = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            FuelTank fuelTank11 = new FuelTank("My fuel tank11", 4000.0, 4000.0, "ft2021", "sn1");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank10, "model 1", "sn1");

            spc1.AddFuelTank(fuelTank10);
            spc1.AddFuelTank(fuelTank11);
            spc1.AddPayload(pl1);
            spc1.AddEngine(eng);

            var targetOrbit = KeplerianElements.Parabolic(6800000.0, 0.0, 0.0, 0.0, 0.0, sun, new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB),
                Frames.Frame.ECLIPJ2000);

            ApsidalAlignmentManeuver maneuver = new ApsidalAlignmentManeuver(targetOrbit, spc1.Engines.First(), new TimeSystem.Time(2021, 1, 1, TimeScale.TDB), TimeSpan.FromDays(1.0));
            Assert.NotNull(maneuver.Engine);
            Assert.Equal(TimeSpan.FromDays(1.0), maneuver.HoldDuration);
            LabelAssert.Equal(new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB), maneuver.MinEpoch);
            Assert.Equal(eng, maneuver.Engine);
            LabelAssert.Equal(targetOrbit, maneuver.TargetOrbit);
        }

        [Fact]
        public void ExecuteAtP()
        {
            var orbitalParams = new KeplerianElements(14999992.500003746, 0.333333, 0.0, 0.0, 0.0, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var targtOrbitalParams = new KeplerianElements(18000000.000000004, 0.5, 0.0, 0.0, 30.0 * Astrodynamics.Constants.Deg2Rad, 0.0, TestHelpers.EarthWithKernelGm,
                TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));

            ApsidalAlignmentManeuver maneuver =
                new ApsidalAlignmentManeuver(targtOrbitalParams, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero);
            // At the intersection itself, 156.413°, from p2 (1 + e1 cos ν) = p1 (1 + e2 cos(ν − 30°)); at the 156.5° of before 13.2.0
            // the delta-V was that of the intersection, on a state 0.087° past it (#1066). The expected values are those of the two
            // conics there, at 40 digits (mpmath): the delta-V, and by the rocket equation the fuel and the duration
            var atP = orbitalParams.ToStateVector(2.7299287162132353);
            maneuver.TryExecute(atP);
            Assert.Equal(-1344.8977434760, maneuver.DeltaV.X, 5);
            Assert.Equal(561.3799242767, maneuver.DeltaV.Y, 5);
            Assert.Equal(0.0, maneuver.DeltaV.Z);
            // The burn's acceleration centred on the impulse (#335), at the true anomaly in TT seconds (#501, #508)
            TimelineRules.AssertThrustWindow(atP.Epoch, maneuver.DeltaV.Magnitude(), 450.0, TimeSpan.FromTicks(106875349), maneuver.ThrustWindow);
            LabelAssert.Equal(maneuver.ThrustWindow, maneuver.ManeuverWindow);
            Assert.Equal(534.3767437244, maneuver.FuelBurned, 5);
        }

        [Fact]
        public void ExecuteAtQ()
        {
            var orbitalParams = new KeplerianElements(14999992.500003746, 0.333333, 0.0, 0.0, 0.0, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var targetOrbitalParams = new KeplerianElements(18000000.000000004, 0.5, 0.0, 0.0, 30.0 * Astrodynamics.Constants.Deg2Rad, 0.0, TestHelpers.EarthWithKernelGm,
                TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 1000.0, 900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));

            ApsidalAlignmentManeuver maneuver =
                new ApsidalAlignmentManeuver(targetOrbitalParams, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero);
            // At the intersection itself, 341.768° (341.77° before 13.2.0), the expected values as at P
            var atQ = orbitalParams.ToStateVector(5.9649718256766161);
            maneuver.TryExecute(atQ);
            Assert.Equal(-1369.0374803583, maneuver.DeltaV.X, 5);
            Assert.Equal(498.1954670532, maneuver.DeltaV.Y, 5);
            Assert.Equal(0.0, maneuver.DeltaV.Z);
            TimelineRules.AssertThrustWindow(atQ.Epoch, maneuver.DeltaV.Magnitude(), 450.0, TimeSpan.FromTicks(106844871), maneuver.ThrustWindow);
            LabelAssert.Equal(maneuver.ThrustWindow, maneuver.ManeuverWindow);
            Assert.Equal(534.2243543691, maneuver.FuelBurned, 5);
        }
    }
}
