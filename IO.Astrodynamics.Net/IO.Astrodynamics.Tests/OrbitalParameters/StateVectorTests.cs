using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters
{
    public class StateVectorTests
    {
        private readonly ITestOutputHelper _output;

        public StateVectorTests(ITestOutputHelper output)
        {
            _output = output;
            TestKernels.EnsureSolarSystem();
        }

        [Fact]
        public void Create()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            Vector3 pos = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel = new Vector3(4.0, 5.0, 6.0);
            var epoch = new TimeSystem.Time(2021, 12, 12, TimeScale.TDB);
            StateVector sv = new StateVector(pos, vel, earth, epoch, Frames.Frame.ICRF);
            Assert.Equal(earth, sv.Observer);
            LabelAssert.Equal(epoch, sv.Epoch);
            Assert.Equal(Frames.Frame.ICRF, sv.Frame);
            Assert.Equal(pos, sv.Position);
            Assert.Equal(vel, sv.Velocity);
        }

        [Fact]
        public void Inverse()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            Vector3 pos = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel = new Vector3(4.0, 5.0, 6.0);
            var epoch = new TimeSystem.Time(2021, 12, 12, TimeScale.TDB);
            StateVector sv = new StateVector(pos, vel, earth, epoch, Frames.Frame.ICRF);
            var res = sv.Inverse();
            LabelAssert.Equal(new StateVector(pos.Inverse(), vel.Inverse(), earth, epoch, Frames.Frame.ICRF), res);
        }

        [Fact]
        public void Add()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            Vector3 pos = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel = new Vector3(4.0, 5.0, 6.0);
            var epoch = new TimeSystem.Time(2021, 12, 12, TimeScale.TDB);
            StateVector sv = new StateVector(pos, vel, earth, epoch, Frames.Frame.ICRF);

            Vector3 pos2 = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel2 = new Vector3(4.0, 5.0, 6.0);
            StateVector sv2 = new StateVector(pos2, vel2, earth, epoch, Frames.Frame.ICRF);
            var sv3 = sv + sv2;
            LabelAssert.Equal(new StateVector(new Vector3(2.0, 4.0, 6.0), new Vector3(8.0, 10.0, 12.0), earth, epoch, Frames.Frame.ICRF), sv3);
        }

        [Fact]
        public void AddExcept()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            Vector3 pos = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel = new Vector3(4.0, 5.0, 6.0);
            var epoch = new TimeSystem.Time(2021, 12, 12, TimeScale.TDB);
            StateVector sv = new StateVector(pos, vel, earth, epoch, Frames.Frame.ICRF);

            Vector3 pos2 = new Vector3(1.0, 2.0, 3.0);
            Vector3 vel2 = new Vector3(4.0, 5.0, 6.0);
            StateVector sv2 = new StateVector(pos2, vel2, earth, epoch.Add(TimeSpan.FromSeconds(1.0)), Frames.Frame.ICRF);
            Assert.Throws<ArgumentException>(() => sv + sv2);
        }

        [Fact]
        public void Eccentricity()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(-6.116559469556896E+06, -1.546174698676721E+06, 2.521950157430313E+06),
                new Vector3(-8.078523150700097E+02, -5.477647950892673E+03, -5.297615757935174E+03), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Assert.Equal(1.3532176446914895E-03, sv.Eccentricity(), 6);
        }

        [Fact]
        public void EccentricityVector()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Vector3 ev = sv.EccentricityVector();
            Assert.Equal(0.091820181898252251, ev.Magnitude());
            Assert.Equal(0.091820181898252251, ev.X);
            Assert.Equal(0.0, ev.Y);
            Assert.Equal(0.0, ev.Z);
        }

        [Fact]
        public void SpecificAngularMomentum()
        {
            CelestialBody sun = new CelestialBody(Stars.Sun);

            StateVector sv = new StateVector(new Vector3(149600000.0, 0.0, 0.0), new Vector3(0.0, 29.8, 0.0), sun, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(4458080000.0, sv.SpecificAngularMomentum().Magnitude());
            Assert.Equal(0.0, sv.SpecificAngularMomentum().X);
            Assert.Equal(0.0, sv.SpecificAngularMomentum().Y);
            Assert.Equal(4458080000.0, sv.SpecificAngularMomentum().Z);
        }

        [Fact]
        public void SpecificOrbitalEnergyMomentum()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(-6.116559469556896E+06, -1.546174698676721E+06, 2.521950157430313E+06),
                new Vector3(-8.078523150700097E+02, -5.477647950892673E+03, -5.297615757935174E+03), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(-29305465.598506544, sv.SpecificOrbitalEnergy()); //ISS orbital energy in MJ
        }

        [Fact]
        public void Inclination()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 5000.0, 5000.0), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Assert.Equal(System.Math.PI / 4.0, sv.Inclination(), 6);
        }

        [Fact]
        public void SemiMajorAxis()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(8000000.0, 0.0, 0.0), new Vector3(0.0, 6000.0, 6000.0), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Assert.Equal(14415872.186388023, sv.SemiMajorAxis(), 6);
        }

        [Fact]
        public void AscendingNodeVector()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(8000000.0, 0.0, 0.0), new Vector3(0.0, 6000.0, 0.0), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            var v = sv.AscendingNodeVector().Normalize();
            Assert.Equal(1.0, v.X);
            Assert.Equal(0.0, v.Y);
            Assert.Equal(0.0, v.Z);
        }

        [Fact]
        public void AscendingNode()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(9208000.0, 3352000, 0.0), new Vector3(-1750, 4830, 5140), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Assert.Equal(20.00308830929978, sv.AscendingNode() * IO.Astrodynamics.Constants.Rad2Deg, 6);

            sv = new StateVector(new Vector3(7507000, -6299000, 0.0), new Vector3(3300, 3930, 5140), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);
            Assert.Equal(320.0005416342622, sv.AscendingNode() * IO.Astrodynamics.Constants.Rad2Deg, 6);
        }

        [Fact]
        public void ArgumentOfPeriapis()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(8237000.0, 17000.0, 5308000.0), new Vector3(-2000.0, 6000.0, 3000.0), earth,
                new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.ICRF);

            Assert.Equal(53.621820299859436, sv.ArgumentOfPeriapsis() * IO.Astrodynamics.Constants.Rad2Deg, 3);

            sv = new StateVector(new Vector3(3973000.0, -4881000.0, -931000.0), new Vector3(5400.0, 3360.0, 5890.0), earth,
                new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.ICRF);

            Assert.Equal(350.51061587951995, sv.ArgumentOfPeriapsis() * IO.Astrodynamics.Constants.Rad2Deg, 3);
        }

        [Fact]
        public void TrueAnomaly()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(5070000.0, -2387000.0, 1430000.0), new Vector3(2450.0, 6350.0, 6440.0), earth,
                new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.ICRF);

            Assert.Equal(30.57538215436613, sv.TrueAnomaly() * IO.Astrodynamics.Constants.Rad2Deg, 6);

            sv = new StateVector(new Vector3(1664000.0, -4862000.0, -2655000.0), new Vector3(7520.0, 890, 5520.0), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(329.477000818209, sv.TrueAnomaly() * IO.Astrodynamics.Constants.Rad2Deg, 6);
        }

        [Fact]
        public void EccentricAnomaly()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(6700000.0, 2494000.0, 0.0), new Vector3(-2150.0, 8850.0, 0.0), earth,
                new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC), Frames.Frame.ICRF);

            Assert.Equal(0.20776173316152752, sv.EccentricAnomaly(), 6);
        }

        [Fact]
        public void MeanAnomaly()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(-5775.068936894231E+03, -3372.353197848874E+03, 651.695854037289E+03),
                new Vector3(-0.661469579672604E+03, -7.147573777688288E+03, -2.915719736461653E+03), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(59.99823497591805, sv.MeanAnomaly() * IO.Astrodynamics.Constants.Rad2Deg, 3);
        }

        [Fact]
        public void Period()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(-5775.068936894231E+03, -3372.353197848874E+03, 651.695854037289E+03),
                new Vector3(-0.661469579672604E+03, -7.147573777688288E+03, -2.915719736461653E+03), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(1.5501796754722221, sv.Period().TotalHours, 6);
        }

        [Fact]
        public void MeanMotion()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            StateVector sv = new StateVector(new Vector3(-5775.068936894231E+03, -3372.353197848874E+03, 651.695854037289E+03),
                new Vector3(-0.661469579672604E+03, -7.147573777688288E+03, -2.915719736461653E+03), earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
                Frames.Frame.ICRF);

            Assert.Equal(0.0011258883596591215, sv.MeanMotion(), 3);
        }

        [Fact]
        public void ToFrame()
        {
            CelestialBody sun = new CelestialBody(Stars.Sun);

            //J2000->Ecliptic
            //Earth from sun at 0 TDB
            var sv = new StateVector(new Vector3(-26499033.67742509, 132757417.33833946, 57556718.47053819), new Vector3(-29.79426007, -5.01805231, -2.17539380), sun,
                new TimeSystem.Time(2000, 1, 1, 12, 0, 0, TimeScale.TDB), Frames.Frame.ICRF);

            double[] res = sv.ToFrame(Frames.Frame.ECLIPJ2000).ToStateVector().ToArray();
            Assert.Equal(-26499033.67742509, res[0]);
            Assert.Equal(144697296.7925432, res[1]);
            Assert.Equal(-611.1494260467589, res[2]);
            Assert.Equal(-29.79426007, res[3]);
            Assert.Equal(-5.46929493974574, res[4]);
            Assert.Equal(0.0001817867528557393, res[5]);
        }

        [Fact]
        public void ToNonInertialFrame()
        {
            CelestialBody earth = TestHelpers.EarthWithKernelGm;

            var epoch = new TimeSystem.Time(2000, 1, 1, 12, 0, 0, TimeScale.TDB);
            var earthFrame = new Frames.Frame("ITRF93");

            //J2000->IAU_EARTH
            //Earth from sun at 0 TDB
            var sv = new StateVector(new Vector3(-26499033.67742509, 132757417.33833946, 57556718.47053819), new Vector3(-29.79426007, -5.01805231, -2.17539380), earth,
                epoch.ToTdb(), Frames.Frame.ICRF);

            double[] res = sv.ToFrame(earthFrame).ToStateVector().ToArray();
            // SPICE state transformation matrix (sxform_c, tools/spice_reference/spice_ref.c).
            Assert.Equal(-135352868.83073342, res[0], 6);
            Assert.Equal(-2583535.7733796588, res[1], 6);
            Assert.Equal(57553737.736814931, res[2], 6);
            Assert.Equal(-188.72096169477405, res[3], 6);
            Assert.Equal(9839.8755381037336, res[4], 6);
            Assert.Equal(-2.1567010716200286, res[5], 6);
        }

        [Fact]
        public void PerigeeVelocity()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            var sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, earth.InitialOrbitalParameters.Epoch, Frames.Frame.ICRF);
            Assert.Equal(8000.0, sv.PerigeeVelocity(), 6);
        }

        [Fact]
        public void ApogeeVelocity()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            var sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, earth.InitialOrbitalParameters.Epoch, Frames.Frame.ICRF);
            Assert.Equal(6654.4277759934785, sv.ApogeeVelocity());
        }

        [Fact]
        public void Equality()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            var sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, earth.InitialOrbitalParameters.Epoch, Frames.Frame.ICRF);
            var sv2 = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, earth.InitialOrbitalParameters.Epoch, Frames.Frame.ICRF);
            var sv3 = new StateVector(new Vector3(6900000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, earth.InitialOrbitalParameters.Epoch, Frames.Frame.ICRF);
            LabelAssert.Equal(sv, sv2);
            Assert.Equal(sv, (object)sv2);
            Assert.False(sv.Equals((object)null));
            Assert.True(sv.Equals((object)sv2));
            Assert.True(sv.Equals((object)sv));
            Assert.False(sv.Equals(null));
            Assert.True(sv.Equals(sv2));
            Assert.True(sv.Equals(sv));
            Assert.NotEqual(sv3, sv2);
            Assert.True(sv == sv2);
            Assert.True(sv3 != sv2);
        }

        [Fact]
        public void ToKeplerian()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            var sv = earth.GetEphemeris(TimeSystem.Time.J2000Tdb, TestHelpers.Sun, Frames.Frame.ICRF, Aberration.None);
            LabelAssert.Equal(
                new StateVector(new Vector3(-26499033677.425095, 132757417338.33946, 57556718470.53819),
                    new Vector3(-29794.26007042197, -5018.052308786111, -2175.3938028266693), TestHelpers.Sun, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), sv);
            var ke = sv.ToKeplerianElements();

            // Against SPICE OSCELT: the node, 1.3e-5 rad, is where the former acos lost 5.8e-12 rad (#368)
            var expected = SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(sv);
            Assert.Equal(expected.SemiMajorAxis(), ke.SemiMajorAxis(), 1e-14 * expected.SemiMajorAxis());
            Assert.Equal(expected.Eccentricity(), ke.Eccentricity(), 1e-14);
            Assert.Equal(expected.Inclination(), ke.Inclination(), 1e-14);
            Assert.Equal(expected.AscendingNode(), ke.AscendingNode(), 1e-14 * expected.AscendingNode());
            Assert.Equal(expected.ArgumentOfPeriapsis(), ke.ArgumentOfPeriapsis(), 1e-14);
            Assert.Equal(expected.MeanAnomaly(), ke.MeanAnomaly(), 1e-14);
        }

        [Fact]
        public void ToKeplerianSingularity()
        {
            var svOrigin =
                new StateVector(new Vector3(0, 6700000, 0), new Vector3(7900, 0, 0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var keOrigin = svOrigin.ToKeplerianElements();
            LabelAssert.Equal(new KeplerianElements(7045497.0180164594, 0.0490379908093026, 3.141592653589793, 0.0,
                4.71238898038469, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), keOrigin);
            var svFinal = keOrigin.ToStateVector();
            Assert.Equal(svFinal, svOrigin, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void ToParabolicKeplerian()
        {
            KeplerianElements ke = KeplerianElements.Parabolic(6800000.0, 10.0 * IO.Astrodynamics.Constants.Deg2Rad,
                20.0 * IO.Astrodynamics.Constants.Deg2Rad,
                30.0 * IO.Astrodynamics.Constants.Deg2Rad, 0.0 * IO.Astrodynamics.Constants.Deg2Rad, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var sv = ke.ToStateVector();
            var svref = SpiceApi.Instance.ConvertConicElementsToStateVector(ke);
            var res = sv.ToKeplerianElements();
            Assert.Equal(ke, res, TestHelpers.KeplerComparer);
        }

        [Fact]
        public void ToEquatorial()
        {
            var moon = TestHelpers.MoonAtJ2000;
            var ra = moon.GetEphemeris(TimeSystem.Time.J2000Tdb, TestHelpers.EarthWithKernelGm, Frames.Frame.ICRF, Aberration.None).ToEquatorial();
            LabelAssert.Equal(Equatorial.FromRightAscensionDeclination(3.8824377884372114, -0.19024413568211912, 402448639.8873273, TimeSystem.Time.J2000Tdb), ra);
        }

        [Fact]
        public void RelativeTo()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var moonSv = originalSV.RelativeTo(TestHelpers.MoonAtJ2000, Aberration.None).ToStateVector();
            Assert.Equal(
                new StateVector(new Vector3(298408384.63343549, 266716833.39423338, 76102487.099902019), new Vector3(-643.53138771903275, 8666.0876840916299, 301.32570498227307),
                    TestHelpers.MoonAtJ2000, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF),
                moonSv,TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void RelativeToAndRevert()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var svSSB = originalSV.RelativeTo(Barycenters.SolarSystemBarycenter, Aberration.None).ToStateVector();
            var svEarth = svSSB.RelativeTo(TestHelpers.EarthWithKernelGm, Aberration.None).ToStateVector();
            var deltaP = svEarth.Position - originalSV.Position;
            var deltaV = svEarth.Velocity - originalSV.Velocity;
            Assert.Equal(Vector3.Zero, deltaP);
            Assert.Equal(Vector3.Zero, deltaV);
            Assert.Equal(TestHelpers.EarthWithKernelGm, svEarth.Observer);
            LabelAssert.Equal(TimeSystem.Time.J2000Tdb, svEarth.Epoch);
            Assert.Equal(Frames.Frame.ICRF, svEarth.Frame);
        }

        [Fact]
        public void EllipticToKeplerian()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(200.0, 8000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var ke = originalSV.ToKeplerianElements();
            var sv = ke.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void ParabolicToKeplerian()
        {
            var ke = KeplerianElements.Parabolic(6800000.0, 0.2, 0.3, 0.4, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var sv = ke.ToStateVector();
            var ke2 = sv.ToKeplerianElements();

            var sv2 = ke2.ToStateVector();
            Assert.Equal(sv, sv2, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void HyperbolicToKeplerian()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(4000.0, 10000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var ke = originalSV.ToKeplerianElements();
            var sv = ke.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void EllipticToEquinoctial()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(200.0, 8000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var eq = originalSV.ToEquinoctial();
            var sv = eq.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void ParabolicToEquinoctial()
        {
            var ke = KeplerianElements.Parabolic(6800000.0, 0.2, 0.3, 0.4, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var sv = ke.ToStateVector();
            var eq = sv.ToEquinoctial();

            var sv2 = eq.ToStateVector();
            Assert.Equal(sv, sv2, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void HyperbolicToEquinoctial()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(4000.0, 10000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var eq = originalSV.ToEquinoctial();
            var sv = eq.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void EllipticToKeplerianUpdatePV()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(200.0, 8000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var ke = originalSV.ToKeplerianElements();
            var sv = ke.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void ParabolicToKeplerianUpdatePV()
        {
            var ke = KeplerianElements.Parabolic(6800000.0, 0.2, 0.3, 0.4, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var sv = ke.ToStateVector();
            var ke2 = sv.ToKeplerianElements();

            var sv2 = ke2.ToStateVector();
            Assert.Equal(sv, sv2, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void HyperbolicToKeplerianUpdatePV()
        {
            var originalSV = new StateVector(new Vector3(6800000.0, 1000.0, -500.0), new Vector3(4000.0, 10000.0, -300.0), TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb,
                Frames.Frame.ICRF);
            var ke = originalSV.ToKeplerianElements();
            var sv = ke.ToStateVector();
            Assert.Equal(originalSV, sv, TestHelpers.StateVectorComparer);
        }

        [Fact]
        public void RelativeTo2()
        {
            var earthSv = TestHelpers.EarthWithKernelGm.GetEphemeris(Astrodynamics.TimeSystem.Time.J2000Tdb, TestHelpers.MoonAtJ2000, Frames.Frame.ICRF, Aberration.None);
            var earthSvFromSun = earthSv.RelativeTo(TestHelpers.Sun, Aberration.None).ToStateVector();
            LabelAssert.Equal(
                new StateVector(new Vector3(-26499033677.42509, 132757417338.33946, 57556718470.53819),
                    new Vector3(-29794.26007042197, -5018.052308786111, -2175.3938028266693), TestHelpers.Sun, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF), earthSvFromSun);
        }
        [Fact]
        public void CreateRtnRotation_CircularEquatorialOrbit()
        {
            // Circular equatorial orbit along +X, velocity along +Y
            var sv = new StateVector(
                new Vector3(7000000.0, 0.0, 0.0),
                new Vector3(0.0, 7546.0, 0.0),
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var rtn = sv.CreateRtnRotation();

            // R should be along +X
            Assert.Equal(1.0, rtn.Get(0, 0), 10);
            Assert.Equal(0.0, rtn.Get(0, 1), 10);
            Assert.Equal(0.0, rtn.Get(0, 2), 10);
            // T should be along +Y
            Assert.Equal(0.0, rtn.Get(1, 0), 10);
            Assert.Equal(1.0, rtn.Get(1, 1), 10);
            Assert.Equal(0.0, rtn.Get(1, 2), 10);
            // N should be along +Z
            Assert.Equal(0.0, rtn.Get(2, 0), 10);
            Assert.Equal(0.0, rtn.Get(2, 1), 10);
            Assert.Equal(1.0, rtn.Get(2, 2), 10);
        }

        [Fact]
        public void CreateRtnRotation_IsOrthogonal()
        {
            var sv = new StateVector(
                new Vector3(6800000.0, 1000000.0, -500000.0),
                new Vector3(-1000.0, 7000.0, 500.0),
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var rtn = sv.CreateRtnRotation();
            // R * R^T should be identity
            var product = rtn * rtn.Transpose();
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    Assert.Equal(i == j ? 1.0 : 0.0, product.Get(i, j), 10);
        }

        [Fact]
        public void ToRtn_RadialPosition_MapsToRComponent()
        {
            var sv = new StateVector(
                new Vector3(7000000.0, 0.0, 0.0),
                new Vector3(0.0, 7546.0, 0.0),
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var rtn = sv.ToRtn(sv.Position);
            Assert.Equal(7000000.0, rtn.X, 1); // R component
            Assert.Equal(0.0, rtn.Y, 1);       // T component
            Assert.Equal(0.0, rtn.Z, 1);       // N component
        }

        [Fact]
        public void FromRtn_RoundTrip()
        {
            var sv = new StateVector(
                new Vector3(6800000.0, 1000000.0, -500000.0),
                new Vector3(-1000.0, 7000.0, 500.0),
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var original = new Vector3(100.0, 200.0, 300.0);
            var rtn = sv.ToRtn(original);
            var recovered = sv.FromRtn(rtn);
            Assert.Equal(original.X, recovered.X, 6);
            Assert.Equal(original.Y, recovered.Y, 6);
            Assert.Equal(original.Z, recovered.Z, 6);
        }

        [Fact]
        public void RotateCovarianceToRtn_DiagonalCovariance()
        {
            // For aligned orbit, diagonal covariance stays diagonal
            var sv = new StateVector(
                new Vector3(7000000.0, 0.0, 0.0),
                new Vector3(0.0, 7546.0, 0.0),
                TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);

            var covTerms = new double[6, 6];
            covTerms[0, 0] = 100.0; // X variance → maps to R
            covTerms[1, 1] = 200.0; // Y variance → maps to T
            covTerms[2, 2] = 300.0; // Z variance → maps to N
            covTerms[3, 3] = 1.0;
            covTerms[4, 4] = 2.0;
            covTerms[5, 5] = 3.0;
            var cov = new Matrix(covTerms);

            var rtnCov = sv.RotateCovarianceToRtn(cov);
            Assert.Equal(100.0, rtnCov.Get(0, 0), 6); // R variance
            Assert.Equal(200.0, rtnCov.Get(1, 1), 6); // T variance
            Assert.Equal(300.0, rtnCov.Get(2, 2), 6); // N variance
        }

        /// <summary>
        /// A 6×6 covariance in m², m²/s, m²/s², with distinct terms in every block.
        /// </summary>
        internal static Matrix DistinctCovariance()
        {
            var c = new double[6, 6];
            c[0, 0] = 100.0;
            c[1, 1] = 400.0;
            c[2, 2] = 900.0;
            c[3, 3] = 1.0e-4;
            c[4, 4] = 4.0e-4;
            c[5, 5] = 9.0e-4;
            c[1, 0] = c[0, 1] = 50.0;
            c[2, 0] = c[0, 2] = -30.0;
            c[2, 1] = c[1, 2] = 20.0;
            c[3, 0] = c[0, 3] = 0.05;
            c[4, 1] = c[1, 4] = 0.1;
            c[5, 2] = c[2, 5] = -0.15;
            c[4, 3] = c[3, 4] = 1.0e-5;
            c[5, 4] = c[4, 5] = 2.0e-5;
            return new Matrix(c);
        }

        /// <summary>
        /// At its own epoch, tagged as it is, a state vector is itself, with its covariance (#551).
        /// </summary>
        [Fact]
        public void ToStateVectorAtItsOwnEpoch_IsTheStateWithItsCovariance()
        {
            var epoch = new TimeSystem.Time(new DateTime(2024, 1, 15, 12, 0, 0), TimeScale.UTC);
            var sv = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), TestHelpers.EarthWithKernelGm, epoch, Frames.Frame.ICRF,
                DistinctCovariance());

            Assert.Same(sv, sv.ToStateVector(epoch));
        }

        /// <summary>
        /// At the instant of its epoch tagged in another time frame, a state vector keeps its position, velocity and
        /// covariance, bit for bit, and takes the tag it is read at (#551).
        /// </summary>
        [Theory]
        [InlineData("TDB")]
        [InlineData("TAI")]
        [InlineData("TT")]
        [InlineData("GPS")]
        public void ToStateVectorAtTheSameInstantInAnotherTimeFrame_KeepsTheStateAndItsCovariance(string frame)
        {
            var epoch = new TimeSystem.Time(new DateTime(2024, 1, 15, 12, 0, 0), TimeScale.UTC);
            var covariance = DistinctCovariance();
            var sv = new StateVector(new Vector3(6778137.0, 1000.0, -2000.0), new Vector3(10.0, 7500.0, 300.0), TestHelpers.EarthWithKernelGm, epoch,
                Frames.Frame.ECLIPJ2000, covariance);
            var tag = frame switch
            {
                "TDB" => epoch.ToTdb(),
                "TAI" => epoch.ToTai(),
                "TT" => epoch.ToTT(),
                _ => epoch.ConvertTo(TimeScale.GPS)
            };
            Assert.NotEqual(epoch.Scale, tag.Scale);

            var read = sv.ToStateVector(tag);

            Assert.Equal(sv.Position, read.Position);
            Assert.Equal(sv.Velocity, read.Velocity);
            // The same instant (#512), labelled as the tag is
            LabelAssert.Equal(tag, read.Epoch);
            Assert.Equal(tag.Scale, read.Epoch.Scale);
            Assert.Equal(tag.DateTime, read.Epoch.DateTime);
            Assert.Equal(sv.Frame, read.Frame);
            Assert.Equal(sv.Observer, read.Observer);
            Assert.True(read.Covariance.HasValue);
            for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
                Assert.Equal(covariance.Get(i, j), read.Covariance.Value.Get(i, j));
        }

        /// <summary>
        /// At another instant, a state vector is its two-body motion, without a covariance: moving the covariance
        /// would take the state transition matrix (#551). The circular orbit is the closed form
        /// r (cos nΔt, sin nΔt, 0), Δt the TT seconds between the two UTC epochs, away from a leap second (#501, #508).
        /// </summary>
        [Fact]
        public void ToStateVectorAtAnotherEpoch_IsTheTwoBodyMotionWithoutCovariance()
        {
            var earth = TestHelpers.EarthWithKernelGm;
            const double r = 6778137.0;
            double v = System.Math.Sqrt(earth.GM / r);
            double n = System.Math.Sqrt(earth.GM / (r * r * r));
            var epoch = new TimeSystem.Time(new DateTime(2024, 1, 15, 12, 0, 0), TimeScale.UTC);
            var sv = new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, v, 0.0), earth, epoch, Frames.Frame.ICRF, DistinctCovariance());
            const double dt = 600.0;

            var later = sv.ToStateVector(epoch + TimeSpan.FromSeconds(dt));

            Assert.False(later.Covariance.HasValue);
            LabelAssert.Equal(epoch + TimeSpan.FromSeconds(dt), later.Epoch);
            var expectedPosition = new Vector3(r * System.Math.Cos(n * dt), r * System.Math.Sin(n * dt), 0.0);
            var expectedVelocity = new Vector3(-v * System.Math.Sin(n * dt), v * System.Math.Cos(n * dt), 0.0);
            // Measured 0 m and 0 m/s on Linux and Windows, 9.313e-10 m (one ulp of r) and 1.286e-12 m/s on macOS arm64 (run
            // 41571571334, 2026-11-03): the libm's cos and sin differ there by an ulp. Twice the worst, 1.9e-9 m and
            // 2.6e-12 m/s, is below the rounding floor that bounds it, 4 ulp of r (3.7e-9 m) and of v (3.6e-12 m/s), room
            // for an ulp of the libm's cos and sin on each component.
            double positionBound = 4.0 * (System.Math.BitIncrement(r) - r);
            double velocityBound = 4.0 * (System.Math.BitIncrement(v) - v);
            _output.WriteLine($"MEASURE #551 two-body motion at 600 s: {(later.Position - expectedPosition).Magnitude():E3} m, {(later.Velocity - expectedVelocity).Magnitude():E3} m/s");
            Assert.True((later.Position - expectedPosition).Magnitude() <= positionBound, $"{(later.Position - expectedPosition).Magnitude():E3} m");
            Assert.True((later.Velocity - expectedVelocity).Magnitude() <= velocityBound, $"{(later.Velocity - expectedVelocity).Magnitude():E3} m/s");
        }

        // #686: the worst |p̂ · ĥ| of the perigee of a near-circular state (the circular elements of the apsis tests,
        // |e| at the rounding level), MEASURE 2.776e-16 on each of Linux x64, Windows x64 and macOS arm64 (CI run
        // 43745883709, 2026-11-15); twice the worst, rounded up at the second significant digit. On main: 1.0
        private const double ApsisPlaneTolerance = 5.6e-16;

        // #686: the worst | |perigee vector| / (a (1 − e)) − 1 | and | |apogee vector| / (a (1 + e)) − 1 | of the same states,
        // MEASURE 4.441e-16 on each of the three platforms (CI run 43745883709, 2026-11-15); twice the worst, as above
        private const double ApsisRadiusTolerance = 8.9e-16;

        // #686: the perigee of a state is the direction of its eccentricity vector in its orbit plane, which for a
        // near-circular state, whose eccentricity vector is rounding noise of about 1e-16, is not that of the raw vector:
        // its out-of-plane part, about ε absolute, made p̂ leave the plane (|p̂ · ĥ| up to 1.0). Closed form: p̂ · ĥ = 0,
        // |r_p| = a(1 − e), |r_a| = a(1 + e)
        [Fact]
        public void PerigeeVector_NearCircularState_LiesInTheOrbitPlane()
        {
            var random = new Random(6861);
            double worstPlane = 0.0, worstRadius = 0.0;
            for (int k = 0; k < 10000; k++)
            {
                double i = random.NextDouble() * System.Math.PI;
                var ke = new KeplerianElements(KeplerianElementsTests.ApsisSemiMajorAxes[k % KeplerianElementsTests.ApsisSemiMajorAxes.Length], 0.0, i,
                    random.NextDouble() * IO.Astrodynamics.Constants.TwoPi, random.NextDouble() * IO.Astrodynamics.Constants.TwoPi,
                    random.NextDouble() * IO.Astrodynamics.Constants.TwoPi, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
                var state = ke.ToStateVector();
                var sv = new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame);
                var hHat = sv.SpecificAngularMomentum() / sv.SpecificAngularMomentum().Magnitude();
                var perigee = sv.PerigeeVector();
                var apogee = sv.ApogeeVector();

                worstPlane = System.Math.Max(worstPlane, System.Math.Max(System.Math.Abs((perigee / perigee.Magnitude()).Dot(hHat)),
                    System.Math.Abs((apogee / apogee.Magnitude()).Dot(hHat))));
                double a = sv.SemiMajorAxis(), e = sv.Eccentricity();
                worstRadius = System.Math.Max(worstRadius, System.Math.Max(System.Math.Abs(perigee.Magnitude() / (a * (1.0 - e)) - 1.0),
                    System.Math.Abs(apogee.Magnitude() / (a * (1.0 + e)) - 1.0)));
                Assert.True(double.IsFinite(sv.PerigeeVelocity()) && double.IsFinite(sv.ApogeeVelocity()));
            }

            _output.WriteLine($"MEASURE #686 near-circular states: worst |p.h| {worstPlane:E3}, worst apsis radius against a(1 -+ e) {worstRadius:E3}");
            Assert.True(worstPlane <= ApsisPlaneTolerance, $"{worstPlane:E3}");
            Assert.True(worstRadius <= ApsisRadiusTolerance, $"{worstRadius:E3}");
        }

        // #686: a state whose eccentricity vector is exactly zero has its perigee at the ascending node, (ẑ × h) / |ẑ × h|,
        // where the argument of periapsis (0) and the true anomaly count from; x̂ for an equatorial state. On main the
        // perigee was x̂ a whatever the plane. The states are searched along the radius for e = 0 exactly, the node on ŷ:
        // r = (0, r, 0), v = √(GM / r) (−cos i, 0, sin i), whose eccentricity vector is (0, v_y(h) / GM − 1, 0)
        [Theory]
        [InlineData(30.0)]
        [InlineData(97.0)]
        [InlineData(150.0)]
        public void PerigeeVector_ZeroEccentricityVector_IsTheAscendingNode(double inclinationDegrees)
        {
            double i = inclinationDegrees * IO.Astrodynamics.Constants.Deg2Rad;
            var earth = TestHelpers.EarthWithKernelGm;
            StateVector sv = null;
            for (double r = 7178e3; r < 7179e3; r += 1.0)
            {
                double v = System.Math.Sqrt(earth.GM / r);
                var candidate = new StateVector(new Vector3(0.0, r, 0.0), new Vector3(-v * System.Math.Cos(i), 0.0, v * System.Math.Sin(i)), earth,
                    TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
                if (candidate.EccentricityVector() == Vector3.Zero)
                {
                    sv = candidate;
                    break;
                }
            }

            Assert.NotNull(sv);
            var perigee = sv.PerigeeVector();
            Assert.Equal(0.0, perigee.X);
            Assert.Equal(0.0, perigee.Z);
            Assert.Equal(sv.SemiMajorAxis(), perigee.Y);
            Assert.Equal(-sv.SemiMajorAxis(), sv.ApogeeVector().Y);

            // The equatorial state: the node is undefined and x̂ stands for it, as before
            double ve = System.Math.Sqrt(earth.GM / 7178e3);
            for (double r = 7178e3; r < 7179e3; r += 1.0)
            {
                ve = System.Math.Sqrt(earth.GM / r);
                var equatorial = new StateVector(new Vector3(0.0, r, 0.0), new Vector3(-ve, 0.0, 0.0), earth, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
                if (equatorial.EccentricityVector() != Vector3.Zero) continue;
                Assert.Equal(new Vector3(equatorial.SemiMajorAxis(), 0.0, 0.0), equatorial.PerigeeVector());
                return;
            }

            Assert.Fail("No equatorial state with a zero eccentricity vector on the radii searched");
        }

        // #686: the perigee of an elliptic state against SPICE: oscelt of the state (ConvertStateVectorToConicOrbitalElement)
        // then conics at M = 0, the apogee against its opposite; the conditioning of the eccentricity vector, ε / e, is the same for SPICE and for the state.
        // Thresholds per eccentricity at twice the worst over 2000 states each, MEASURE 7.129e-10 rad at e = 1e-6, 6.848e-13 at 1e-3,
        // 6.857e-15 at 0.1 and 1.667e-15 at 0.95 on Linux x64 and Windows x64 (macOS arm64 6.295e-10, 6.847e-13, 6.857e-15
        // and 1.503e-15; CI run 43745883709, 2026-11-15; main 7.13e-10, 6.87e-13, 8.77e-15, 1.52e-14), rounded up at the
        // second significant digit
        [Theory]
        [InlineData(1e-6, 1.5e-9)]
        [InlineData(1e-3, 1.4e-12)]
        [InlineData(0.1, 1.4e-14)]
        [InlineData(0.95, 3.4e-15)]
        public void PerigeeVector_EllipticState_IsTheSpiceConicAtPeriapsis(double e, double tolerance)
        {
            double worst = 0.0;
            foreach (var ke in KeplerianElementsTests.RandomApsisElements(e, 6880 + (int)(-System.Math.Log10(e) * 10.0), 2000))
            {
                var sv = ke.ToStateVector();
                var osculating = SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(sv);
                var spicePerigee = KeplerianElementsTests.SpiceConicPosition(osculating.SemiMajorAxis(), osculating.Eccentricity(), osculating.Inclination(), osculating.AscendingNode(), osculating.ArgumentOfPeriapsis(), 0.0);
                worst = System.Math.Max(worst, KeplerianElementsTests.ApsisErrors(sv, spicePerigee, osculating.SemiMajorAxis(), osculating.Eccentricity()).Angle);
            }

            _output.WriteLine($"MEASURE #686 elliptic states e = {e:E1}: worst apsis angle against SPICE oscelt + conics {worst:E3} rad");
            Assert.True(worst <= tolerance, $"{worst:E3}");
        }

        // #687: the four rectilinear states of the issue, r × v = 0: a radial outward motion, an inclined line through
        // the centre, a zero velocity and the centre itself; a state moving through the centre; and a non-finite state
        public static TheoryData<double, double, double, double, double, double> RectilinearStates => new()
        {
            { 7000e3, 0.0, 0.0, 7.5e3, 0.0, 0.0 },
            { 4000e3, 3000e3, 5000e3, -4e3, -3e3, -5e3 },
            { 7000e3, 1000e3, -2000e3, 0.0, 0.0, 0.0 },
            { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
            { 0.0, 0.0, 0.0, 0.0, 7.5e3, 0.0 },
            { double.NaN, 0.0, 0.0, 0.0, 7.5e3, 0.0 }
        };

        // #687: a rectilinear state has no RTN frame (N = (r × v) / |r × v|, CCSDS 508.0-B-1 and Vallado 2013 §3.3) and no
        // orbit plane, so no inclination, node or argument of periapsis: CreateRtnRotation returned a matrix with zero rows
        // (FromRtn((0, 1, 0)) = 0) and the elements were equatorial (i = 0, Ω = 0, ω = π). Each member throws now, with
        // every public member that reads the plane (the node vectors, the longitudes, the two-body motion to another epoch:
        // x̂, −x̂, 0, a number or NaN before; second review of #687); the eccentricity 1 and the true anomaly π, the limits of
        // every nearby orbit, are kept
        [Theory]
        [MemberData(nameof(RectilinearStates))]
        public void RectilinearState_HasNoRtnFrameNorOrbitPlane_Throws(double x, double y, double z, double vx, double vy, double vz)
        {
            var epoch = TimeSystem.Time.J2000Tdb;
            var later = epoch.AddSeconds(10.0);
            StateVector New() => new(new Vector3(x, y, z), new Vector3(vx, vy, vz), TestHelpers.EarthWithKernelGm, epoch, Frames.Frame.ICRF);
            var covariance = Matrix.Identity6x6();

            // A fresh state for each member, so that no member reads a value an earlier one cached
            void Throws(Func<StateVector, object> member, string frameOrPlane)
            {
                var exception = Assert.Throws<InvalidOperationException>(() => member(New()));
                Assert.Contains($"is rectilinear (r × v = 0) or not finite, and has no {frameOrPlane}", exception.Message);
            }

            Throws(sv => sv.CreateRtnRotation(), "RTN frame");
            Throws(sv => sv.ToRtn(Vector3.VectorX), "RTN frame");
            Throws(sv => sv.FromRtn(Vector3.VectorY), "RTN frame");
            Throws(sv => sv.RotateCovarianceToRtn(covariance), "RTN frame");
            Throws(sv => sv.RotateCovarianceFromRtn(covariance), "RTN frame");
            Throws(sv => sv.Inclination(), "orbit plane");
            Throws(sv => sv.AscendingNode(), "orbit plane");
            Throws(sv => sv.ArgumentOfPeriapsis(), "orbit plane");
            Throws(sv => sv.ToKeplerianElements(), "orbit plane");
            Throws(sv => sv.ToEquinoctial(), "orbit plane");
            Throws(sv => sv.AscendingNodeVector(), "orbit plane");
            Throws(sv => sv.DescendingNodeVector(), "orbit plane");
            Throws(sv => sv.TrueLongitude(), "orbit plane");
            Throws(sv => sv.TrueLongitude(later), "orbit plane");
            Throws(sv => sv.MeanLongitude(), "orbit plane");
            Throws(sv => sv.AtEpoch(later), "orbit plane");
            Throws(sv => sv.ToKeplerianElements(later), "orbit plane");
            Throws(sv => sv.TrueAnomaly(later), "orbit plane");
            Throws(sv => sv.ToStateVector(later), "orbit plane");

            // A non-finite state has no conic: its mean anomaly threw the message of an empty Nullable
            if (!double.IsFinite(x))
            {
                Throws(sv => sv.MeanAnomaly(), "orbit plane");
            }

            // At the centre the eccentricity vector is zero, so the anomalies count from the node and the periapsis is
            // along it: they have no plane either (0, the epoch, the zero vector or NaN before)
            if (x == 0.0 && y == 0.0 && z == 0.0)
            {
                Throws(sv => sv.TrueAnomaly(), "orbit plane");
                Throws(sv => sv.MeanAnomaly(), "orbit plane");
                Throws(sv => sv.EccentricAnomaly(), "orbit plane");
                Throws(sv => sv.EpochAtMeanAnomaly(1.0), "orbit plane");
                Throws(sv => sv.ToStateVector(System.Math.PI), "orbit plane");
                Throws(sv => sv.PerigeeVector(), "orbit plane");
                Throws(sv => sv.ApogeeVector(), "orbit plane");
                Throws(sv => sv.PerigeeVelocity(), "orbit plane");
                Throws(sv => sv.ApogeeVelocity(), "orbit plane");
            }

            var sv = New();

            // A moving rectilinear state off the centre keeps the limits of its neighbours
            if (double.IsFinite(x) && (vx != 0.0 || vy != 0.0 || vz != 0.0) && (x != 0.0 || y != 0.0 || z != 0.0))
            {
                Assert.Equal(1.0, sv.Eccentricity(), 15);
                Assert.Equal(System.Math.PI, sv.TrueAnomaly(), 15);
            }
        }

        // #687: SPICE rejects the same states: oscltx (CSPICE N0067) signals SPICE(DEGENERATECASE), the independent
        // reference that they have no osculating elements (CspiceDirect, Linux, Validation)
        [Theory]
        [Trait("Category", "Validation")]
        [InlineData(7000e3, 0.0, 0.0, 7.5e3, 0.0, 0.0)]
        [InlineData(4000e3, 3000e3, 5000e3, -4e3, -3e3, -5e3)]
        [InlineData(7000e3, 1000e3, -2000e3, 0.0, 0.0, 0.0)]
        [InlineData(0.0, 0.0, 0.0, 0.0, 0.0, 0.0)]
        public void RectilinearState_SpiceRejectsTheSameStates(double x, double y, double z, double vx, double vy, double vz)
        {
            Assert.Equal("SPICE(DEGENERATECASE)", IO.Astrodynamics.Tests.Body.CspiceDirect.OscltxError([x, y, z, vx, vy, vz], 0.0, TestHelpers.EarthWithKernelGm.GM));

            // The near-rectilinear control has its elements
            Assert.Null(IO.Astrodynamics.Tests.Body.CspiceDirect.OscltxError([7000e3, 0.0, 0.0, 7.5e3, 1e-9, 0.0], 0.0, TestHelpers.EarthWithKernelGm.GM));
        }

        // #687: a nearly rectilinear state, |h| = 1e-3 m²/s, keeps its RTN rotation, bit for bit the closed form of the rows
        // R = r / |r|, N = (r × v) / |r × v|, T = N × R, a rotation (det 1)
        [Fact]
        public void NearRectilinearState_StillHasItsRtnRotation()
        {
            var r = new Vector3(7000e3, 0.0, 0.0);
            var v = new Vector3(7.5e3, 1e-3 / 7000e3, 0.0);
            var sv = new StateVector(r, v, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
            var rotation = sv.CreateRtnRotation();

            var h = r.Cross(v);
            Assert.True(h.Magnitude() > 0.0);
            var rHat = r / r.Magnitude();
            var nHat = h / h.Magnitude();
            var tHat = nHat.Cross(rHat);
            tHat /= tHat.Magnitude();
            var expected = Matrix.FromRowVectors(rHat, tHat, nHat);
            Assert.Equal(expected, rotation);
            double det = rotation.Get(0, 0) * (rotation.Get(1, 1) * rotation.Get(2, 2) - rotation.Get(1, 2) * rotation.Get(2, 1))
                         - rotation.Get(0, 1) * (rotation.Get(1, 0) * rotation.Get(2, 2) - rotation.Get(1, 2) * rotation.Get(2, 0))
                         + rotation.Get(0, 2) * (rotation.Get(1, 0) * rotation.Get(2, 1) - rotation.Get(1, 1) * rotation.Get(2, 0));
            Assert.Equal(1.0, det, 15);
        }
    }
}
