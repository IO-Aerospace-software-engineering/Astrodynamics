// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// States in a frame that rotates with the Earth, as <see cref="Cdm.ToStateVector"/> gives those of a CDM in ITRF (#1129):
/// their RTN frame, their covariance and their two-body motion are those of the inertial velocity. The references are the
/// figures NASA publishes for the encounter of ICON with a debris, CSPICE (<c>sxform_c</c>, <c>prop2b_c</c>) and closed
/// forms.
/// </summary>
public class RotatingFrameStateTests
{
    private const double HardBodyRadius = 4.5;

    // The message of ICON and a debris published by NASA, Spacecraft Conjunction Assessment and Collision Avoidance Best
    // Practices Handbook, NASA/SP-20205011318 Rev. 2, volume 2, appendix N, pages 87 to 89 (cleared for public release): its
    // values, without its comments
    private const string IconMessage = """
        CCSDS_CDM_VERS = 1.0
        CREATION_DATE = 2022-03-11T22:52:43.000
        ORIGINATOR = CARA
        MESSAGE_FOR = ICON
        MESSAGE_ID = 000044628_conj_000027127_20220313_181420_20220311_225243
        TCA = 2022-03-13T18:14:20.971
        MISS_DISTANCE = 1939 [m]
        RELATIVE_SPEED = 13335 [m/s]
        RELATIVE_POSITION_R = -57.3 [m]
        RELATIVE_POSITION_T = 917.5 [m]
        RELATIVE_POSITION_N = -1707.3 [m]
        RELATIVE_VELOCITY_R = -10.1 [m/s]
        RELATIVE_VELOCITY_T = -11736.0 [m/s]
        RELATIVE_VELOCITY_N = -6332.5 [m/s]
        COLLISION_PROBABILITY = 1.601e-04
        COLLISION_PROBABILITY_METHOD = FOSTER-1992
        OBJECT = OBJECT1
        OBJECT_DESIGNATOR = 000044628
        CATALOG_NAME = SATCAT
        OBJECT_NAME = ICON
        INTERNATIONAL_DESIGNATOR = 2019-068A
        EPHEMERIS_NAME = NONE
        COVARIANCE_METHOD = CALCULATED
        MANEUVERABLE = N/A
        REF_FRAME = ITRF
        GRAVITY_MODEL = EGM-96: 36D 36O
        ATMOSPHERIC_MODEL = JBH09
        N_BODY_PERTURBATIONS = MOON,SUN
        SOLAR_RAD_PRESSURE = YES
        EARTH_TIDES = YES
        INTRACK_THRUST = NO
        RECOMMENDED_OD_SPAN = 6.34 [d]
        ACTUAL_OD_SPAN = 6.34 [d]
        OBS_AVAILABLE = 140
        OBS_USED = 140
        TRACKS_AVAILABLE = 38
        TRACKS_USED = 38
        RESIDUALS_ACCEPTED = 99.2 [%]
        WEIGHTED_RMS = 1.115
        CD_AREA_OVER_MASS = 0.028466 [m**2/kg]
        CR_AREA_OVER_MASS = 0.006874 [m**2/kg]
        SEDR = 0.000568 [W/kg]
        X = -5.771809181165332120e+03 [km]
        Y = 3.716587497753967000e+03 [km]
        Z = 1.098406950424936895e+03 [km]
        X_DOT = -2.995090631353613642e+00 [km/s]
        Y_DOT = -5.615424864506517011e+00 [km/s]
        Z_DOT = 3.227036277207581794e+00 [km/s]
        CR_R = 2.536723712995373319e+02 [m**2]
        CT_R = -7.820021346272073060e+03 [m**2]
        CT_T = 8.060409152666834416e+05 [m**2]
        CN_R = -1.052519669690997972e+01 [m**2]
        CN_T = 3.820856351588464008e+02 [m**2]
        CN_N = 6.035679921552716110e+01 [m**2]
        CRDOT_R = 8.675863248707885944e+00 [m**2/s]
        CRDOT_T = -8.762210717913994813e+02 [m**2/s]
        CRDOT_N = -4.248532765564856928e-01 [m**2/s]
        CRDOT_RDOT = 9.527151535479747579e-01 [m**2/s**2]
        CTDOT_R = -2.343743211674224058e-01 [m**2/s]
        CTDOT_T = 4.491561324993874393e+00 [m**2/s]
        CTDOT_N = 9.204011711869856255e-03 [m**2/s]
        CTDOT_RDOT = -5.070741091757811556e-03 [m**2/s**2]
        CTDOT_TDOT = 2.299529516857000096e-04 [m**2/s**2]
        CNDOT_R = 9.066947510392180457e-03 [m**2/s]
        CNDOT_T = -5.152612790665972442e-01 [m**2/s]
        CNDOT_N = -2.690884470369837855e-02 [m**2/s]
        CNDOT_RDOT = 5.816996267946000299e-04 [m**2/s**2]
        CNDOT_TDOT = -6.987286540099999741e-06 [m**2/s**2]
        CNDOT_NDOT = 6.518335978740000280e-05 [m**2/s**2]
        OBJECT = OBJECT2
        OBJECT_DESIGNATOR = 000027127
        CATALOG_NAME = SATCAT
        OBJECT_NAME = PSLV DEB
        INTERNATIONAL_DESIGNATOR = 2001-049BX
        EPHEMERIS_NAME = NONE
        COVARIANCE_METHOD = CALCULATED
        MANEUVERABLE = N/A
        REF_FRAME = ITRF
        GRAVITY_MODEL = EGM-96: 36D 36O
        ATMOSPHERIC_MODEL = JBH09
        N_BODY_PERTURBATIONS = MOON,SUN
        SOLAR_RAD_PRESSURE = YES
        EARTH_TIDES = YES
        INTRACK_THRUST = NO
        RECOMMENDED_OD_SPAN = 2.68 [d]
        ACTUAL_OD_SPAN = 2.68 [d]
        OBS_AVAILABLE = 92
        OBS_USED = 92
        TRACKS_AVAILABLE = 31
        TRACKS_USED = 31
        RESIDUALS_ACCEPTED = 99.4 [%]
        WEIGHTED_RMS = 1.335
        CD_AREA_OVER_MASS = 0.064060 [m**2/kg]
        CR_AREA_OVER_MASS = 0.004320 [m**2/kg]
        SEDR = 0.001988 [W/kg]
        X = -5.772760285552115420e+03 [km]
        Y = 3.715340023984103027e+03 [km]
        Z = 1.097267173051542386e+03 [km]
        X_DOT = -1.623105746025805263e-01 [km/s]
        Y_DOT = 1.909435378341858058e+00 [km/s]
        Z_DOT = -7.411893064038498125e+00 [km/s]
        CR_R = 1.301605442775661004e+03 [m**2]
        CT_R = -1.016274964117690106e+05 [m**2]
        CT_T = 8.089918981945027597e+06 [m**2]
        CN_R = -2.429169841325214918e+01 [m**2]
        CN_T = 1.622404315843846007e+03 [m**2]
        CN_N = 5.295809561338548122e+01 [m**2]
        CRDOT_R = 1.107819221070270004e+02 [m**2/s]
        CRDOT_T = -8.818682020919026399e+03 [m**2/s]
        CRDOT_N = -1.774955774407904974e+00 [m**2/s]
        CRDOT_RDOT = 9.613108641163835344e+00 [m**2/s**2]
        CTDOT_R = -8.323103272534031483e-01 [m**2/s]
        CTDOT_T = 6.408717576511170932e+01 [m**2/s]
        CTDOT_N = 1.710008118112443104e-02 [m**2/s]
        CTDOT_RDOT = -6.985970698234267307e-02 [m**2/s**2]
        CTDOT_TDOT = 5.374822317214000313e-04 [m**2/s**2]
        CNDOT_R = -2.223716517953015087e-02 [m**2/s]
        CNDOT_T = 2.006038160752205091e+00 [m**2/s]
        CNDOT_N = -8.268733544575995742e-03 [m**2/s]
        CNDOT_RDOT = -2.190799544182556007e-03 [m**2/s**2]
        CNDOT_TDOT = 1.263112609890000012e-05 [m**2/s**2]
        CNDOT_NDOT = 4.640061346839999712e-05 [m**2/s**2]
        """;

    private readonly CelestialBody _earth;

    public RotatingFrameStateTests()
    {
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
    }

    private static Cdm Icon => Cdm.Parse(IconMessage);

    private static EncounterCase Analyze(StateVector object1, StateVector object2, Window window)
    {
        var protectedSpacecraft = new Spacecraft(-1001, "ICON", 288.0, object1, hardBodyRadius: 3.5);
        var secondary = TrackedObject.FromState(object2, "PSLV DEB", 1.0, -1002);
        return Assert.Single(ConjunctionAssessment.AnalyzeAll(protectedSpacecraft, secondary, window));
    }

    // The same object, its state an hour before, by CSPICE's prop2b_c from the inertial state; the RTN covariance of the
    // message on it, and the state given in ITRF93 when asked
    private static StateVector HourBefore(Cdm cdm, CdmObjectRole role, bool inItrf)
    {
        var tca = cdm.ToStateVector(role).ToFrame(Frames.Frame.ICRF);
        var before = SpiceApi.Instance.Propagate2Bodies(new StateVector(tca.Position, tca.Velocity, tca.Observer, tca.Epoch.ToTdb(), tca.Frame),
            TimeSpan.FromHours(-1.0));
        var rtn = cdm.Segments[(int)role].Data!.CovarianceMatrix!.StateCovarianceRtn;
        var inertial = new StateVector(before.Position, before.Velocity, before.Observer, before.Epoch, Frames.Frame.ICRF,
            before.RotateCovarianceFromRtn(rtn));
        return inItrf ? inertial.ToFrame(Frames.Frame.ITRF93) : inertial;
    }

    private static void AssertClose(Matrix expected, Matrix actual, double tolerance)
    {
        // Each term against √(P_ii P_jj), the scale of a covariance
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                double scale = System.Math.Sqrt(expected[i, i] * expected[j, j]);
                Assert.True(System.Math.Abs(expected[i, j] - actual[i, j]) <= tolerance * scale,
                    $"[{i},{j}]: {actual[i, j]:R} for {expected[i, j]:R}");
            }
        }
    }

    [Fact]
    public void AnalyzeAll_StatesOfACdmInItrf_GivesTheProbabilityPublishedByNasa()
    {
        // Arrange: the states as the message gives them, in the Earth-fixed frame
        var cdm = Icon;
        var object1 = cdm.ToStateVector(CdmObjectRole.Object1);
        var object2 = cdm.ToStateVector(CdmObjectRole.Object2);
        Assert.Equal("ITRF93", object1.Frame.Name);

        // Act
        var encounter = Analyze(object1, object2, new Window(object1.Epoch.AddSeconds(-60.0), object1.Epoch.AddSeconds(60.0)));

        // Assert: NASA publishes 1.601e-4 (1.3348e-4 before #1129), 1939 m and 13335 m/s
        Assert.Equal(1.601e-4, encounter.ProbabilityOfCollision!.Value, 0.0005e-4);
        Assert.Equal(1939.0, encounter.MissDistanceMeters, 0.5);
        Assert.Equal(13335.0, encounter.RelativeSpeedMetersPerSecond, 0.5);
        Assert.Equal(CovarianceSource.InitialStateHeldInRtn, encounter.EncounterState.ProtectedCovariance.Source);
    }

    [Fact]
    public void AnalyzeAll_ItrfStatesAnHourBeforeTheEncounter_IsTheAnalysisOfTheInertialStates()
    {
        // Arrange
        var cdm = Icon;
        var tca = cdm.ToStateVector(CdmObjectRole.Object1).Epoch.ToTdb();
        var window = new Window(tca.AddSeconds(-60.0), tca.AddSeconds(60.0));

        // Act: before #1129 the objects moved with the velocity relative to the Earth, and did not meet
        var inertial = Analyze(HourBefore(cdm, CdmObjectRole.Object1, false), HourBefore(cdm, CdmObjectRole.Object2, false), window);
        var itrf = Analyze(HourBefore(cdm, CdmObjectRole.Object1, true), HourBefore(cdm, CdmObjectRole.Object2, true), window);

        // Assert: the states of CSPICE back at the encounter, so NASA's figures again
        Assert.Equal(1939.0, itrf.MissDistanceMeters, 0.5);
        Assert.Equal(1.601e-4, itrf.ProbabilityOfCollision!.Value, 0.0005e-4);
        Assert.Equal(inertial.MissDistanceMeters, itrf.MissDistanceMeters, 1e-4);
        Assert.Equal(1.0, itrf.ProbabilityOfCollision!.Value / inertial.ProbabilityOfCollision!.Value, 1e-6);
        Assert.True((inertial.Tca - itrf.Tca).Duration() <= TimeSpan.FromMicroseconds(1.0));
    }

    [Theory]
    [InlineData(CdmObjectRole.Object1)]
    [InlineData(CdmObjectRole.Object2)]
    public void RotateCovarianceToRtn_OfAStateInItrf_GivesTheCovarianceOfTheMessage(CdmObjectRole role)
    {
        // Arrange
        var cdm = Icon;
        var state = cdm.ToStateVector(role);
        var message = cdm.Segments[(int)role].Data!.CovarianceMatrix!.StateCovarianceRtn;

        // Act and assert: the message back, and the covariance of the state from the message
        AssertClose(message, state.RotateCovarianceToRtn(state.Covariance!.Value), 1e-9);
        AssertClose(state.Covariance!.Value, state.RotateCovarianceFromRtn(message), 1e-9);
    }

    [Fact]
    public void ToRtn_OfAStateInItrf_GivesTheRelativePositionPublishedByNasa()
    {
        // Arrange
        var cdm = Icon;
        var object1 = cdm.ToStateVector(CdmObjectRole.Object1);
        var separation = cdm.ToStateVector(CdmObjectRole.Object2).Position - object1.Position;

        // Act
        var rtn = object1.ToRtn(separation);

        // Assert: RELATIVE_POSITION_R, _T and _N of the message, written to 0.1 m (865.4 and -1734.3 m before #1129)
        Assert.Equal(-57.3, rtn.X, 0.06);
        Assert.Equal(917.5, rtn.Y, 0.06);
        Assert.Equal(-1707.3, rtn.Z, 0.06);
        Assert.True((object1.FromRtn(rtn) - separation).Magnitude() < 1e-9);
    }

    [Theory]
    [Trait("Category", "Validation")] // sxform_c of CspiceDirect: the Linux build exports it
    [InlineData("ITRF93", 1e-9)]
    [InlineData("IAU_EARTH", 1e-9)]
    [InlineData("ECLIPJ2000", 1e-12)]
    public void RotateCovarianceToRtn_InAnyFrame_IsSpicesTransformationThenTheInertialRtnAxes(string frame, double tolerance)
    {
        // Arrange: the state and the covariance of object 1 in the frame
        var icrf = Icon.ToStateVector(CdmObjectRole.Object1).ToFrame(Frames.Frame.ICRF);
        var state = icrf.ToFrame(new Frames.Frame(frame));
        double et = state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds;

        // The reference: the state and the covariance to J2000 by sxform_c, and the RTN axes from r and v there
        var x = Body.CspiceDirect.Sxform(frame, "J2000", et);
        var transformation = new double[6, 6];
        double[] given = [state.Position.X, state.Position.Y, state.Position.Z, state.Velocity.X, state.Velocity.Y, state.Velocity.Z];
        var inertial = new double[6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                transformation[i, j] = x[6 * i + j];
                inertial[i] += x[6 * i + j] * given[j];
            }
        }

        var r = new Vector3(inertial[0], inertial[1], inertial[2]);
        var n = r.Cross(new Vector3(inertial[3], inertial[4], inertial[5]));
        r /= r.Magnitude();
        n /= n.Magnitude();
        var t = n.Cross(r);
        var axes = new double[6, 6];
        for (int block = 0; block < 6; block += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                var row = k == 0 ? r : k == 1 ? t : n;
                axes[block + k, block] = row.X;
                axes[block + k, block + 1] = row.Y;
                axes[block + k, block + 2] = row.Z;
            }
        }

        var toRtn = new Matrix(axes) * new Matrix(transformation);
        var expected = toRtn * state.Covariance!.Value * toRtn.Transpose();

        // Act and assert
        AssertClose(expected, state.RotateCovarianceToRtn(state.Covariance!.Value), tolerance);
    }

    [Fact]
    public void CreateRtnRotation_OfASatelliteAtRestInTheRotatingFrame_IsTheFrameOfItsOrbit()
    {
        // Arrange: a geostationary satellite, at rest above the equator in TIRS, whose z axis is the axis of rotation: it has
        // no velocity there, and had no RTN frame before #1129
        const double radius = 42_164_000.0;
        const double longitude = 0.4;
        var (sin, cos) = System.Math.SinCos(longitude);
        var epoch = new TimeSystem.Time(2026, 3, 1, 12, 0, 0, scale: TimeScale.UTC);
        var state = new StateVector(new Vector3(radius * cos, radius * sin, 0.0), Vector3.Zero, _earth, epoch, Frames.Frame.TIRS);

        // Act
        var rotation = state.CreateRtnRotation();

        // Assert: radial outwards, transverse to the east, normal along the axis of rotation
        double[,] expected = { { cos, sin, 0.0 }, { -sin, cos, 0.0 }, { 0.0, 0.0, 1.0 } };
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                Assert.Equal(expected[i, j], rotation[i, j], 1e-9);
            }
        }
    }

    [Theory]
    [InlineData(-3600.0)]
    [InlineData(600.0)]
    [InlineData(86400.0)]
    public void ToStateVector_OfAStateInItrf_IsTheMotionOfCspice(double seconds)
    {
        // Arrange: prop2b_c from the state in ICRF; the seconds of a TT epoch, those of the two-body motion about the Earth
        var message = Icon.ToStateVector(CdmObjectRole.Object1);
        var epoch = message.Epoch.ToTT();
        var state = new StateVector(message.Position, message.Velocity, _earth, epoch, message.Frame);
        var expected = SpiceApi.Instance.Propagate2Bodies(state.ToFrame(Frames.Frame.ICRF), TimeSpan.FromSeconds(seconds));

        // Act
        var moved = state.ToStateVector(epoch.AddSeconds(seconds));

        // Assert: in the frame of the state, without a covariance (187 km off after 600 s before #1129)
        Assert.Equal(state.Frame, moved.Frame);
        Assert.Null(moved.Covariance);
        var inertial = moved.ToFrame(Frames.Frame.ICRF);
        Assert.True((inertial.Position - expected.Position).Magnitude() < 1e-3, $"{(inertial.Position - expected.Position).Magnitude():E3} m");
        Assert.True((inertial.Velocity - expected.Velocity).Magnitude() < 1e-6, $"{(inertial.Velocity - expected.Velocity).Magnitude():E3} m/s");
    }

    [Theory]
    [InlineData(-1.003)]
    [InlineData(-1.0055)]
    public void WithRemediatedCovariance_OfAStateInItrf_TakesItsDepthInTheInertialRtnFrame(double correlation)
    {
        // Arrange: σ and a correlation of T with the radial velocity that rounding explains in RTN, deeper in the
        // Earth-fixed frame (#443), given on the inertial axes of the same state
        var inertial = Icon.ToStateVector(CdmObjectRole.Object1).ToFrame(Frames.Frame.ICRF).ToStateVector();
        double[] sigma = [50.0, 200.0, 30.0, 0.2, 0.05, 0.03];
        var terms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            terms[i, i] = sigma[i] * sigma[i];
        }

        terms[1, 3] = terms[3, 1] = correlation * sigma[1] * sigma[3];
        var state = new StateVector(inertial.Position, inertial.Velocity, inertial.Observer, inertial.Epoch, inertial.Frame,
            inertial.RotateCovarianceFromRtn(new Matrix(terms))).ToFrame(Frames.Frame.ITRF93).ToStateVector();

        // Act
        var remediation = state.WithRemediatedCovariance();

        // Assert: the negative eigenvalue of the pair, 1 − |ρ|, clipped in the inertial RTN frame, its correlation matrix then
        // (1 + |ρ|) / 2 times that of a correlation of −1, and nothing else moved
        double scale = (1.0 - correlation) / 2.0;
        terms[1, 1] *= scale;
        terms[3, 3] *= scale;
        terms[1, 3] = terms[3, 1] = -scale * sigma[1] * sigma[3];
        Assert.True(remediation.Remediated);
        Assert.Equal(state.Frame, remediation.State.Frame);
        var remediated = remediation.State.ToFrame(Frames.Frame.ICRF).ToStateVector();
        AssertClose(new Matrix(terms), inertial.RotateCovarianceToRtn(remediated.Covariance!.Value), 1e-6);
    }
}
