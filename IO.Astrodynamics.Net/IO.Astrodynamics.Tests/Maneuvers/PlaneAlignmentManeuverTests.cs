using System;
using System.Linq;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Maneuvers
{
    public class PlaneAlignmentManeuverTests
    {
        public PlaneAlignmentManeuverTests()
        {
            TestKernels.EnsureSolarSystem();
        }

        [Fact]
        public void Create()
        {
            FuelTank fuelTank10 = new FuelTank("My fuel tank10", 4000.0, 3000.0, "ft2021", "sn0");
            Engine eng = new Engine("My engine", 350.0, 50.0, fuelTank10, "model 1", "sn1");

            var targetOrbit = KeplerianElements.Parabolic(6800000.0, 0.0, 0.0, 0.0, 0.0, TestHelpers.Sun,
                new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB), Frames.Frame.ECLIPJ2000);

            PlaneAlignmentManeuver planeAlignmentManeuver =
                new PlaneAlignmentManeuver(targetOrbit, eng, new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB), TimeSpan.FromDays(1.0));

            Assert.NotNull(planeAlignmentManeuver.Engine);
            Assert.Equal(TimeSpan.FromDays(1.0), planeAlignmentManeuver.HoldDuration);
            LabelAssert.Equal(new TimeSystem.Time(new DateTime(2021, 01, 01), TimeScale.TDB), planeAlignmentManeuver.MinEpoch);
            LabelAssert.Equal(targetOrbit, planeAlignmentManeuver.TargetOrbit.AtEpoch(new TimeSystem.Time(2021, 01, 01, TimeScale.TDB)));
            Assert.Equal(eng, planeAlignmentManeuver.Engine);
        }

        [Fact]
        public void ExecuteAtAscendingNode()
        {
            var orbitalParams = new KeplerianElements(11480000.0, 0.0, 60.0 * Astrodynamics.Constants.Deg2Rad, 10.0 * Astrodynamics.Constants.Deg2Rad, 0.0, 0.0,
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var targtOrbitalParams = new KeplerianElements(11480000.0, 0.0, 45.0 * Astrodynamics.Constants.Deg2Rad, 55.0 * Astrodynamics.Constants.Deg2Rad,
                0.0 * Astrodynamics.Constants.Deg2Rad, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 2000.0, 1900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            PlaneAlignmentManeuver planeAlignmentManeuver =
                new PlaneAlignmentManeuver(targtOrbitalParams, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero);
            var dnTrueAnomaly = 2.197937654;
            var anTrueAnomaly = dnTrueAnomaly + Astrodynamics.Constants.PI;

            //Execute at ascending node
            var res = planeAlignmentManeuver.TryExecute(orbitalParams.ToStateVector(anTrueAnomaly));

            Assert.Equal(new Vector3(-1485.9760225904602, 2563.0404801133755, -2458.4753263817515), planeAlignmentManeuver.DeltaV, TestHelpers.VectorComparer);
            Assert.Equal(1687.9426869962556, planeAlignmentManeuver.FuelBurned, 6);
        }

        [Fact]
        public void ExecuteAtDescendingNode()
        {
            var orbitalParams = new KeplerianElements(11480000.0, 0.0, 60.0 * Astrodynamics.Constants.Deg2Rad, 10.0 * Astrodynamics.Constants.Deg2Rad, 0.0, 0.0,
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var targtOrbitalParams = new KeplerianElements(11480000.0, 0.0, 45.0 * Astrodynamics.Constants.Deg2Rad, 55.0 * Astrodynamics.Constants.Deg2Rad,
                0.0 * Astrodynamics.Constants.Deg2Rad, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var spc = new Spacecraft(-666, "GenericSpacecraft", 1000.0, orbitalParams, 3000.0, new Clock("GenericClk", 65536));
            spc.AddFuelTank(new FuelTank("ft", 2000.0, 1900.0, "ftA", "123456"));
            spc.AddEngine(new Engine("eng", 450, 50, spc.FuelTanks.First(), "engmk1", "12345"));
            PlaneAlignmentManeuver planeAlignmentManeuver =
                new PlaneAlignmentManeuver(targtOrbitalParams, spc.Engines.First(), new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB), TimeSpan.Zero);
            var dnTrueAnomaly = 2.197937654;
            var anTrueAnomaly = dnTrueAnomaly + Astrodynamics.Constants.PI;

            //Execute at descending node
            var res = planeAlignmentManeuver.TryExecute(orbitalParams.ToStateVector(dnTrueAnomaly));

            Assert.Equal(new Vector3(1485.9760225904588, -2563.040480113374, 2458.47532638175), planeAlignmentManeuver.DeltaV, TestHelpers.VectorComparer);
            Assert.Equal(1687.9426869962549, planeAlignmentManeuver.FuelBurned, 6);
        }
    }
}