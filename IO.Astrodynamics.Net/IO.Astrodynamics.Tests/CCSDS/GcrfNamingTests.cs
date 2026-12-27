// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The name of the axes of the ICRF in an OPM and an OEM follows the centre (decided by S. Guillet, 2026-12-27): <c>GCRF</c> from
/// the centre of the Earth, <c>ICRF</c> from any other, whichever of <see cref="Frame.ICRF"/> and <see cref="Frame.GCRF"/> the
/// state carries, one name in the whole message; the caller can ask for one of the two; the values are the same.
/// </summary>
public class GcrfNamingTests
{
    private static readonly Time Start = Time.Parse("2024-06-01T00:00:00Z");
    private static readonly Window Window = new(Start, Start.AddHours(2.0));
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);

    // The obliquity of SPICE's ECLIPJ2000 (Frames Required Reading): the rotation about x between it and J2000
    private const double Obliquity = 84381.448 / 3600.0 * System.Math.PI / 180.0;

    public GcrfNamingTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialItem Centre(string name) => name switch
    {
        "EARTH" => new CelestialBody(PlanetsAndMoons.Earth),
        "MOON" => new CelestialBody(PlanetsAndMoons.Moon),
        "MARS" => new CelestialBody(PlanetsAndMoons.Mars),
        "SUN" => new CelestialBody(Stars.Sun),
        _ => new Barycenter(Barycenters.EarthBarycenter.NaifId)
    };

    private static Frame FrameOf(string name) => name switch
    {
        "ICRF" => Frame.ICRF,
        "GCRF" => Frame.GCRF,
        _ => Frame.ECLIPJ2000
    };

    private static StateVector Orbit(CelestialItem centre, Frame frame, bool covariance = false)
    {
        double radius = centre.NaifId switch { 399 => 6778e3, 301 => 2000e3, 499 => 3800e3, _ => 1.5e11 };
        var state = new KeplerianElements(radius, 0.01, 0.9, 0.3, 4.7, 0.2, centre, Start, frame).ToStateVector();
        return covariance
            ? new StateVector(state.Position, state.Velocity, centre, Start, frame, Matrix.Diagonal(100.0, 400.0, 900.0, 1e-4, 4e-4, 9e-4))
            : state;
    }

    // A satellite propagated over two hours, with one burn on inertial axes
    private static Spacecraft Propagated(IO.Astrodynamics.OrbitalParameters.OrbitalParameters initial, int naifId = -1300)
    {
        var spacecraft = new Spacecraft(naifId, "SAT", 500.0, initial, cosparId: "2024-001A");
        var tank = spacecraft.AddFuelTank(new FuelTank("Tank", 300.0, 200.0));
        spacecraft.AddEngine(new Engine("Engine", 300.0, 10.0, tank));
        spacecraft.SetManeuvers(new DeltaVManeuver(initial.Epoch.AddHours(1.0), new Vector3(1.0, 2.0, -3.0), DeltaVAxes.Icrf));
        spacecraft.Propagate(new Window(initial.Epoch, TimeSpan.FromHours(2.0)), new PropagationOptions());
        return spacecraft;
    }

    // Every REF_FRAME and MAN_REF_FRAME of a message
    private static string[] Names(Opm opm) => XDocument.Parse(opm.ToXml()).Descendants()
        .Where(e => e.Name.LocalName is "REF_FRAME" or "MAN_REF_FRAME" or "COV_REF_FRAME").Select(e => e.Value).ToArray();

    // The body of a message, its names of the axes replaced by one: the values alone
    private static string Values(Opm opm) => XDocument.Parse(opm.ToXml()).Descendants().First(e => e.Name.LocalName == "body").ToString()
        .Replace("GCRF", "AXES").Replace("ICRF", "AXES");

    [Theory]
    [InlineData("EARTH", "GCRF")]
    [InlineData("MOON", "ICRF")]
    [InlineData("MARS", "ICRF")]
    [InlineData("SUN", "ICRF")]
    [InlineData("EARTH BARYCENTER", "ICRF")]
    public void CreateFromStateVector_NamesTheAxesByTheCentre_WhateverTheFrameOfTheState(string centre, string expected)
    {
        var body = Centre(centre);
        var (position, velocity) = (new Vector3(7.1e6, -1234567.8, 2.5e6), new Vector3(1000.1, 7100.2, -30.3));
        foreach (var frame in new[] { Frame.ICRF, Frame.GCRF })
        {
            var written = Opm.CreateFromStateVector("SAT", "2024-001A", new StateVector(position, velocity, body, Start, frame));
            Assert.Equal((expected, centre), (written.Metadata.ReferenceFrame, written.Metadata.CenterName));

            var read = Opm.Parse(written.ToXml()).ToStateVector(body);
            Assert.Equal(Frame.ICRF.Name, read.Frame.Name);
            Assert.Equal(position, read.Position);
            Assert.Equal(velocity, read.Velocity);
        }
    }

    [Fact]
    public void TheDefaultMetadata_AreAboutTheEarth_InGcrf()
    {
        var metadata = OpmMetadata.CreateDefault("SAT", "2024-001A");
        Assert.Equal(("EARTH", "GCRF", "UTC"), (metadata.CenterName, metadata.ReferenceFrame, metadata.TimeSystem));
    }

    [Theory]
    [InlineData("EARTH", "ICRF", "GCRF")]
    [InlineData("EARTH", "GCRF", "GCRF")]
    [InlineData("MOON", "ICRF", "ICRF")]
    [InlineData("MOON", "GCRF", "ICRF")]
    [InlineData("MARS", "ICRF", "ICRF")]
    [InlineData("SUN", "ICRF", "ICRF")]
    public void ToOpm_HasOneNameInTheWholeMessage_ThatOfTheCentre(string centre, string frame, string expected)
    {
        var spacecraft = Propagated(Orbit(Centre(centre), FrameOf(frame)));
        var opm = spacecraft.ToOpm(epoch: Window.EndDate);
        Assert.Equal([expected, expected], Names(opm));
        Assert.Equal(expected, Assert.IsType<DeltaVManeuver>(Assert.Single(spacecraft.ExecutedManeuvers)).ToOpmManeuverParameters().ManRefFrame);
    }

    [Theory]
    [InlineData("ICRF")]
    [InlineData("GCRF")]
    public void ToOpm_UnderTheNameAsked_HasTheSameValues_AndIsReadBackTheSame(string frame)
    {
        var spacecraft = Propagated(Orbit(Centre("EARTH"), FrameOf(frame), covariance: true));
        foreach (var epoch in new[] { Start, Window.EndDate })
        {
            var byDefault = spacecraft.ToOpm(epoch: epoch);
            var icrf = spacecraft.ToOpm(epoch: epoch, options: new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.ICRF });
            var gcrf = spacecraft.ToOpm(epoch: epoch, options: new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.GCRF });
            Assert.All(Names(icrf), name => Assert.Equal("ICRF", name));
            Assert.All(Names(gcrf), name => Assert.Equal("GCRF", name));
            Assert.Equal(epoch == Start ? 1 : 2, Names(icrf).Length);
            Assert.Equal(epoch == Start, icrf.HasCovariance);
            Assert.Equal(Values(gcrf), Values(icrf));
            Assert.Equal(Values(gcrf), Values(byDefault));

            var (readIcrf, readGcrf) = (Opm.Parse(icrf.ToXml()), Opm.Parse(gcrf.ToXml()));
            var (one, other) = (readIcrf.ToStateVector(), readGcrf.ToStateVector());
            Assert.Equal(Frame.ICRF.Name, other.Frame.Name);
            Assert.Equal(one.Position, other.Position);
            Assert.Equal(one.Velocity, other.Velocity);
            Assert.Equal(one.Covariance, other.Covariance);
            Assert.Equal(readIcrf.GetManeuvers().Select(m => (m.Axes, m.DeltaV)), readGcrf.GetManeuvers().Select(m => (m.Axes, m.DeltaV)));
        }
    }

    [Fact]
    public void ToOpm_OfATle_IsInGcrf_OrInIcrfWhenAsked()
    {
        var tle = new Tle("ISS", "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var spacecraft = Propagated(tle);
        var end = tle.Epoch.AddHours(2.0);
        var gcrf = spacecraft.ToOpm(epoch: end);
        var icrf = spacecraft.ToOpm(epoch: end, options: new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.ICRF });
        Assert.Equal(["GCRF", "GCRF"], Names(gcrf));
        Assert.Equal(["ICRF", "ICRF"], Names(icrf));
        Assert.Equal(Values(gcrf), Values(icrf));
    }

    /// <summary>
    /// An orbit in ECLIPJ2000 keeps its frame by default, and is turned to the axes of the ICRF when one of their names is asked:
    /// its state, its covariance and its Keplerian elements by the obliquity of ECLIPJ2000, its maneuver left in the frame its
    /// components are in.
    /// </summary>
    [Theory]
    [InlineData("EARTH", CcsdsReferenceFrame.GCRF)]
    [InlineData("EARTH", CcsdsReferenceFrame.ICRF)]
    [InlineData("MOON", CcsdsReferenceFrame.ICRF)]
    public void ToOpm_OfAnOrbitInAnotherFrame_IsTurnedToTheAxesAsked(string centre, CcsdsReferenceFrame asked)
    {
        var initial = Orbit(Centre(centre), Frame.ECLIPJ2000, covariance: true);
        var spacecraft = Propagated(initial);
        var options = new OpmExportOptions { ReferenceFrame = asked };
        Assert.Equal(["ECLIPJ2000", "ECLIPJ2000"], Names(spacecraft.ToOpm(epoch: Window.EndDate)));

        // From the ecliptic to the equator: x kept, y and z turned by the obliquity
        var (c, s) = (System.Math.Cos(Obliquity), System.Math.Sin(Obliquity));
        double[,] r = { { 1.0, 0.0, 0.0 }, { 0.0, c, -s }, { 0.0, s, c } };
        Vector3 Turned(Vector3 v) => new(v.X, c * v.Y - s * v.Z, s * v.Y + c * v.Z);

        foreach (var epoch in new[] { Start, Window.EndDate })
        {
            var kept = spacecraft.ToOpm(epoch: epoch).Data;
            var opm = spacecraft.ToOpm(epoch: epoch, options: options);
            Assert.Equal(asked.ToString(), opm.Metadata.ReferenceFrame);
            var written = opm.Data;
            var position = Turned(new Vector3(kept.StateVector.X, kept.StateVector.Y, kept.StateVector.Z));
            var velocity = Turned(new Vector3(kept.StateVector.XDot, kept.StateVector.YDot, kept.StateVector.ZDot));
            // km and km/s: some ulp of a rotation, at 6 800 km and 8 km/s
            Assert.InRange((new Vector3(written.StateVector.X, written.StateVector.Y, written.StateVector.Z) - position).Magnitude(), 0.0, 1e-11);
            Assert.InRange((new Vector3(written.StateVector.XDot, written.StateVector.YDot, written.StateVector.ZDot) - velocity).Magnitude(), 0.0, 1e-14);

            var h = position.Cross(velocity);
            Assert.Equal(System.Math.Acos(h.Z / h.Magnitude()) * 180.0 / System.Math.PI, written.KeplerianElements!.Inclination, 1e-10);
            Assert.Equal(epoch == Start, opm.HasCovariance);
        }

        var covariance = spacecraft.ToOpm(options: options).Data.Covariance!.ToMatrixWithUnitConversion();
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                double expected = i / 3 != j / 3 ? 0.0 : Enumerable.Range(0, 3).Sum(k => r[i % 3, k] * initial.Covariance!.Value[3 * (i / 3) + k, 3 * (i / 3) + k] * r[j % 3, k]);
                Assert.Equal(expected, covariance[i, j], 1e-13 * (i < 3 && j < 3 ? 900.0 : i < 3 || j < 3 ? 1.0 : 9e-4));
            }
        }

        // The components of the burn are those of the ecliptic, named so
        var end = spacecraft.ToOpm(epoch: Window.EndDate, options: options);
        Assert.Equal([asked.ToString(), "ECLIPJ2000"], Names(end));
        Assert.Equal(spacecraft.ToOpm(epoch: Window.EndDate).Data.Maneuvers.Single().ManDv3, end.Data.Maneuvers.Single().ManDv3);
        // Read back, the burn asked on inertial axes: 1, 2 and -3 m/s
        Assert.InRange((Opm.Parse(end.ToXml()).GetManeuvers().Single().DeltaV - new Vector3(1.0, 2.0, -3.0)).Magnitude(), 0.0, 1e-12);
    }

    [Theory]
    [InlineData("EARTH", CcsdsReferenceFrame.EME2000)]
    [InlineData("EARTH", CcsdsReferenceFrame.TEME)]
    [InlineData("EARTH", CcsdsReferenceFrame.ITRF)]
    [InlineData("EARTH", CcsdsReferenceFrame.ECLIPJ2000)]
    [InlineData("EARTH", (CcsdsReferenceFrame)999)]
    [InlineData("MOON", CcsdsReferenceFrame.GCRF)]
    [InlineData("SUN", CcsdsReferenceFrame.GCRF)]
    public void ToOpm_UnderAnotherName_OrInGcrfAboutAnotherBody_IsRefused(string centre, CcsdsReferenceFrame asked)
    {
        var spacecraft = new Spacecraft(-1301, "SAT", 500.0, Orbit(Centre(centre), Frame.GCRF), cosparId: "2024-001A");
        var refusal = Assert.Throws<ArgumentException>(() => spacecraft.ToOpm(options: new OpmExportOptions { ReferenceFrame = asked }));
        Assert.Equal("options", refusal.ParamName);
    }

    [Theory]
    [InlineData("EARTH", "ICRF", "GCRF")]
    [InlineData("EARTH", "GCRF", "GCRF")]
    [InlineData("EARTH", "ECLIPJ2000", "GCRF")]
    [InlineData("MOON", "GCRF", "ICRF")]
    [InlineData("SUN", "ICRF", "ICRF")]
    public void ToOem_NamesTheAxesByTheCentre_TheStatesTheSameUnderBothNames(string centre, string frame, string expected)
    {
        var spacecraft = Propagated(Orbit(Centre(centre), FrameOf(frame), covariance: true));
        var byDefault = spacecraft.ToOem(Window, Step);
        Assert.Equal(2, byDefault.Segments.Count);
        Assert.All(byDefault.Segments, segment => Assert.Equal(expected, segment.Metadata.ReferenceFrame));

        // The text of the message, its names of the axes and its date of creation aside, and the states read back
        static IEnumerable<string> Lines(Oem oem) => oem.ToKvn().Split('\n').Where(line => !line.StartsWith("REF_FRAME") && !line.StartsWith("CREATION_DATE"));
        static StateVector[] Read(Oem oem) => Oem.Parse(oem.ToKvn()).Segments.SelectMany(segment => segment.ToStateVectors()).ToArray();
        var icrf = spacecraft.ToOem(Window, Step, new OemExportOptions { ReferenceFrame = CcsdsReferenceFrame.ICRF });
        Assert.All(icrf.Segments, segment => Assert.Equal("ICRF", segment.Metadata.ReferenceFrame));
        Assert.Equal(Lines(icrf), Lines(byDefault));
        foreach (var (one, other) in Read(icrf).Zip(Read(byDefault)))
        {
            Assert.Equal(Frame.ICRF.Name, other.Frame.Name);
            Assert.Equal(one.Position, other.Position);
            Assert.Equal(one.Velocity, other.Velocity);
            Assert.Equal(one.Covariance, other.Covariance);
        }
    }
}
