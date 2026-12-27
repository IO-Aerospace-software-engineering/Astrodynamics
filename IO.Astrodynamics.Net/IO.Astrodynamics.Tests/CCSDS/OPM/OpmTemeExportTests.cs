using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS.OPM;

/// <summary>
/// CCSDS 502.0-B-3 keeps TEME for the OMM (3.2.3.3, 4.2.4.9): <see cref="Opm.CreateFromStateVector"/> and
/// <see cref="Spacecraft.ToOpm"/> write a state in TEME on the axes of the ICRF, named GCRF about the Earth, turned at its epoch, with its covariance and its Keplerian
/// elements (#1057). The reference is IAU SOFA (<c>tools/opm_axes_reference/teme_of_date_ref.c</c>): the ICRF state of
/// one TEME state at three dates.
/// </summary>
public class OpmTemeExportTests
{
    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth;

    public OpmTemeExportTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
    }

    // The tolerances of OpmAxesTests on the same reference: the managed TEME against SOFA's
    private const double Position = 2.7e-4, Velocity = 4.5e-7, Covariance = 1.4e-10;

    private static double[] Doubles(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();

    private static Vector3 Vector(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble());

    private (StateVector Teme, Vector3 Position, Vector3 Velocity, Matrix Covariance) Reference(string date, Frames.Frame frame)
    {
        using var document = JsonDocument.Parse(File.ReadAllText("Data/OpmAxesReference/teme_of_date_reference.json"));
        var root = document.RootElement;
        var variances = Doubles(root.GetProperty("variances"));
        var entry = root.GetProperty("dates").EnumerateArray().Single(e => e.GetProperty("utc").GetString() == date);
        var blocks = Doubles(entry.GetProperty("covariance"));
        var state = new StateVector(Vector(root.GetProperty("position")), Vector(root.GetProperty("velocity")), _earth, TimeSystem.Time.Parse(date + "Z"), frame,
            Matrix.Diagonal(variances));
        return (state, Vector(entry.GetProperty("position")), Vector(entry.GetProperty("velocity")),
            Matrix.Create(6, 6, (i, j) => i / 3 == j / 3 ? blocks[9 * (i / 3) + 3 * (i % 3) + j % 3] : 0.0));
    }

    // The message, written and read back, against the reference; its frame, and no COV_REF_FRAME: that of the state
    private StateVector AssertGcrf(Opm opm, Vector3 position, Vector3 velocity, Matrix? covariance, string what)
    {
        var xml = opm.ToXml();
        Assert.Contains("<REF_FRAME>GCRF</REF_FRAME>", xml);
        Assert.DoesNotContain("TEME", xml);
        Assert.DoesNotContain("COV_REF_FRAME", xml);
        Assert.Null(opm.Metadata.ReferenceFrameEpoch);
        Assert.Empty(opm.Validate().Issues);
        var read = Opm.Parse(xml).ToStateVector();
        Assert.Equal(Frames.Frame.ICRF, read.Frame);
        double dr = (read.Position - position).Magnitude(), dv = (read.Velocity - velocity).Magnitude(), dc = 0.0;
        if (covariance is { } expected)
        {
            var actual = read.Covariance!.Value;
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    dc = System.Math.Max(dc, System.Math.Abs(actual[i, j] - expected[i, j]) / System.Math.Sqrt(expected[i, i] * expected[j, j]));
                }
            }
        }

        _output.WriteLine($"MEASURE #1057 {what}: {dr:E2} m, {dv:E2} m/s, covariance {dc:E2}");
        Assert.True(dr < Position, dr.ToString("R"));
        Assert.True(dv < Velocity, dv.ToString("R"));
        Assert.True(dc < Covariance, dc.ToString("R"));
        return read;
    }

    [Theory]
    [InlineData("2026-03-01T12:00:00", "TEME")]
    [InlineData("2025-03-08T12:00:00", "TEME")]
    [InlineData("2000-01-01T12:00:00", "TEME")]
    [InlineData("2025-03-08T12:00:00", "by name")]
    public void CreateFromStateVector_AStateInTeme_IsWrittenInGcrf(string date, string how)
    {
        var frame = how == "TEME" ? Frames.Frame.TEME : new Frames.Frame("teme");
        var (state, position, velocity, covariance) = Reference(date, frame);
        AssertGcrf(Opm.CreateFromStateVector("SAT", "2020-001A", state), position, velocity, covariance, $"CreateFromStateVector {date} {how}");
        Assert.Null(Opm.CreateFromStateVector("SAT", "2020-001A", new StateVector(state.Position, state.Velocity, _earth, state.Epoch, frame)).Data.Covariance);
    }

    [Theory]
    [InlineData("2026-03-01T12:00:00", -76901)]
    [InlineData("2025-03-08T12:00:00", -76902)]
    [InlineData("2000-01-01T12:00:00", -76903)]
    public void ToOpm_AnInitialOrbitInTeme_IsWrittenInGcrf_ItsElementsAndCovarianceToo(string date, int naifId)
    {
        var (state, position, velocity, covariance) = Reference(date, Frames.Frame.TEME);
        var spacecraft = new Spacecraft(naifId, $"T{-naifId}", 1000.0, state, cosparId: "2020-001A");
        var opm = spacecraft.ToOpm();
        AssertGcrf(opm, position, velocity, covariance, $"ToOpm {date}");

        // The inclination and the node of the elements, from the angular momentum of the reference
        var h = position.Cross(velocity);
        var elements = opm.Data.KeplerianElements!;
        double inclination = System.Math.Acos(h.Z / h.Magnitude()) * IO.Astrodynamics.Constants.Rad2Deg;
        double node = System.Math.Atan2(h.X, -h.Y) * IO.Astrodynamics.Constants.Rad2Deg;
        double di = System.Math.Abs(elements.Inclination - inclination), dn = System.Math.Abs(System.Math.IEEERemainder(elements.RightAscensionOfAscendingNode - node, 360.0));
        _output.WriteLine($"MEASURE #1057 elements {date}: i {di:E2} deg, node {dn:E2} deg");
        // 2.7e-4 m at 7000 km is 2.2e-9 deg
        Assert.True(di < 1e-8 && dn < 1e-8, $"{di:R} {dn:R}");

        // At another epoch, the state the spacecraft gives there in ICRF, without a covariance
        var epoch = state.Epoch.AddHours(1.0);
        var later = spacecraft.ToOpm(epoch: epoch);
        var expected = state.ToStateVector(epoch).ToFrame(Frames.Frame.ICRF);
        Assert.Equal("GCRF", later.Metadata.ReferenceFrame);
        Assert.Null(later.Data.Covariance);
        Assert.Equal(expected.Position.X / 1000.0, later.Data.StateVector.X);
        Assert.Equal(expected.Velocity.Z / 1000.0, later.Data.StateVector.ZDot);
    }

    [Fact]
    public void ToOpm_APropagatedTemeSpacecraft_WritesTheStatesOfItsSolution_AndTheCovarianceOfItsStart()
    {
        var (state, position, velocity, covariance) = Reference("2025-03-08T12:00:00", Frames.Frame.TEME);
        var spacecraft = new Spacecraft(-76904, "T76904", 1000.0, state, cosparId: "2020-001A");
        var window = new Window(state.Epoch, TimeSpan.FromHours(1.0));
        var solution = spacecraft.Propagate(window, new PropagationOptions());
        AssertGcrf(spacecraft.ToOpm(), position, velocity, covariance, "ToOpm propagated, at its start");

        // The solution is in ICRF: its state is the one written, but for the km of the message
        var middle = window.StartDate.AddMinutes(33.0);
        var opm = spacecraft.ToOpm(epoch: middle);
        var expected = solution.GetStateVector(middle);
        Assert.Equal("GCRF", opm.Metadata.ReferenceFrame);
        Assert.Equal(expected.Position.X / 1000.0, opm.Data.StateVector.X);
        Assert.Equal(expected.Position.Z / 1000.0, opm.Data.StateVector.Z);
        Assert.Equal(expected.Velocity.Y / 1000.0, opm.Data.StateVector.YDot);
        Assert.Null(opm.Data.Covariance);
    }

    [Fact]
    public void AMessageInTeme_IsStillRead_AndWrittenBackAsGiven()
    {
        // The reader, and a message built with the caller's own label, keep TEME
        var (state, _, _, _) = Reference("2025-03-08T12:00:00", Frames.Frame.TEME);
        var opm = Opm.CreateMinimal("SAT", "2020-001A", "EARTH", "TEME", "UTC", OpmStateVector.FromStateVector(state));
        var read = Opm.Parse(opm.ToXml());
        Assert.Equal("TEME", read.Metadata.ReferenceFrame);
        var back = read.ToStateVector();
        Assert.Equal(Frames.Frame.TEME, back.Frame);
        Assert.Equal(state.Position, back.Position);
        Assert.Equal(state.Velocity, back.Velocity);
    }
}
