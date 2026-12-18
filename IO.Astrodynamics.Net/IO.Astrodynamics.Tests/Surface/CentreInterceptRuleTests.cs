// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Occultation;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The rule <see cref="SurfacePointRule.CentreIntercept"/> of the light-time helper (#996, #999) against CSPICE's
/// <c>subpnt_c</c> with the method <c>INTERCEPT/ELLIPSOID</c>, on the values of <c>tools/subpoint_reference</c>: the
/// line from the observer to the centre taken again at each read. The "+S" corrections are the caller's (#996), not the
/// helper's, and are left out.
/// </summary>
[Collection(nameof(SubPointReferenceCollection))]
public class CentreInterceptRuleTests
{
    // The floor of a light-time corrected read, the double ET of the corrected epoch (1.2e-7 s, 3.6 mm of the Earth's
    // motion; SurfaceInterceptTests): 2.72e-3 m (XLT), the same on Linux, Windows and macOS arm64 (CI run 50153975694,
    // 2026-12-17), twice the worst rounded up at the second significant digit
    private const double PointLimit = 5.5e-3;

    private readonly SubPointReferenceKernels _kernels;
    private readonly ITestOutputHelper _output;

    public CentreInterceptRuleTests(SubPointReferenceKernels kernels, ITestOutputHelper output)
    {
        _kernels = kernels;
        _output = output;
    }

    [Theory]
    [InlineData("LT")]
    [InlineData("CN")]
    [InlineData("XLT")]
    [InlineData("XCN")]
    public void CentreInterceptAgreesWithSubpnt(string correction)
    {
        var aberration = correction switch { "LT" => Aberration.LT, "CN" => Aberration.CN, "XLT" => Aberration.XLT, _ => Aberration.XCN };
        var earth = PlanetsAndMoons.EarthBody;
        double worst = 0.0;
        foreach (var c in _kernels.Root.GetProperty("cases").EnumerateArray().Where(x =>
                     x.GetProperty("method").GetString() == "INTERCEPT/ELLIPSOID" && x.GetProperty("aberration").GetString() == correction &&
                     x.GetProperty("target").GetString() == "EARTH" && x.GetProperty("observer").GetString()!.StartsWith("-99")))
        {
            int observerId = int.Parse(c.GetProperty("observer").GetString()!);
            foreach (var row in c.GetProperty("points").EnumerateArray().Take(4))
            {
                var epoch = TimeSystem.Time.CreateTdb(row[0].GetDouble());
                var spacecraft = new Spacecraft(observerId, "IOA999SUBPOINT" + (-observerId), epoch, 1000.0, 3000.0);
                var reader = new ApparentPositionReader(spacecraft, aberration, false, true);
                var model = new OccultationBodyModel(earth, ShapeType.Ellipsoid, null, true);
                var observer = reader.Observer(epoch);
                StateVector reference = null;
                var body = model.ToBody(reader.Position(earth, epoch, observer, ref reference, out var orientationEpoch), orientationEpoch);
                var read = SurfaceLightTime.Converge(model, body, Vector3.Zero, reader.SurfaceIterations, SurfacePointRule.CentreIntercept,
                    lt => (reader.PositionAtLightTime(earth, epoch, observer, ref reference, lt, out var at), at), epoch, reader.LightTimeSign);
                var expected = new Vector3(row[1].GetDouble(), row[2].GetDouble(), row[3].GetDouble());
                worst = System.Math.Max(worst, (read.Point - expected).Magnitude());
                Assert.Equal(row[4].GetDouble(), read.TargetEpoch.TimeSpanFromJ2000().TotalSeconds, 2.4e-7);
            }
        }

        _output.WriteLine($"MEASURE #999 subpnt_c INTERCEPT/ELLIPSOID {correction}, rule CentreIntercept: {worst:E3} m");
        Assert.True(worst <= PointLimit, $"{worst} m");
    }
}
