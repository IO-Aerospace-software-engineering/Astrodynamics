// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// Probe of the design of #845, not a test of the implementation: what each member of mean elements of the
/// near-parabolic band |e − 1| &lt; 1e-6 does today, from a mean motion (<c>FromOMM</c>, <c>Omm.ToMeanElements</c>,
/// <c>Omm.ToTle</c>) and from a TLE. It prints and asserts nothing; the references are those of
/// <c>tools/near_parabolic_mean_elements/reference.py</c>. Removed by the implementation.
/// </summary>
public class NearParabolicMeanElementsProbe
{
    private readonly ITestOutputHelper _output;
    private static readonly DateTime Epoch = new(2026, 1, 20, 6, 0, 0, DateTimeKind.Utc);

    public NearParabolicMeanElementsProbe(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    private void Try(string label, Func<object> read)
    {
        try
        {
            var value = read();
            _output.WriteLine($"{label}: {(value is double d ? d.ToString("R") : value)}");
        }
        catch (Exception ex)
        {
            _output.WriteLine($"{label}: throws {ex.GetType().Name} ({(ex as ArgumentException)?.ParamName}): {ex.Message.Split('\n')[0]}");
        }
    }

    [Theory]
    [InlineData(15.5, 0.9999995)]
    [InlineData(15.5, 0.9999999)]
    [InlineData(0.0002, 0.9999995)]
    [InlineData(15.5, 0.999999)]
    public void FromMeanMotion(double n, double e)
    {
        var elements = MeanElements.CreateWithMeanMotion(Epoch, n, e, 51.64, 120.0, 80.0, 30.0);
        var tleParameters = new TleParameters(bStar: 1e-4, meanMotionDot: 0.0, meanMotionDDot: 0.0, noradCatalogId: 25544,
            elementSetNumber: 999, revolutionNumberAtEpoch: 10);
        var omm = new Omm(CcsdsHeader.CreateDefault(), new OmmMetadata("SAT", "2024-001A", "EARTH", "TEME", "UTC", "SGP4"),
            new OmmData(elements, tleParameters: tleParameters));
        var ke = omm.ToMeanElements();
        _output.WriteLine($"n = {n} rev/day, e = {e:R}, IsParabolic {ke.IsParabolic()}");
        Try("SemiMajorAxis", () => ke.SemiMajorAxis());
        Try("MeanMotion", () => ke.MeanMotion());
        Try("MeanAnomaly (deg)", () => ke.MeanAnomaly() * IO.Astrodynamics.Constants.Rad2Deg);
        Try("TrueAnomaly (deg)", () => ke.TrueAnomaly() * IO.Astrodynamics.Constants.Rad2Deg);
        Try("PerigeeRadius", () => ke.PerigeeRadius());
        Try("SemiLatusRectum", () => ke.SemiLatusRectum());
        Try("ToEquinoctial", () => ke.ToEquinoctial().P);
        Try("AtEpoch(+60 s)", () => ((KeplerianElements)ke.AtEpoch(ke.Epoch.AddSeconds(60.0))).MeanAnomaly());
        Try("ToKeplerianElements(+60 s)", () => ke.ToKeplerianElements(ke.Epoch.AddSeconds(60.0)).MeanAnomaly());
        Try("Equals(itself rebuilt)", () => ke.Equals(omm.ToMeanElements()));
        Try("GetHashCode", () => ke.GetHashCode());
        Try("ToString", () => ke.ToString());
        Try("Omm.ToTle", () => omm.ToTle().Line2);
        Try("Omm.ToTle().ToStateVector", () => omm.ToTle().ToStateVector().Position);
        Try("Omm.ToTle().ToMeanKeplerianElements", () => omm.ToTle().ToMeanKeplerianElements().PerigeeRadius());
        Try("Omm.ToTle().ToOmm", () => omm.ToTle().ToOmm().Data.MeanElements.Eccentricity);
        Try("Tle.Create(ToMeanElements)", () => Tle.Create(ke, "SAT", 25544, "24001A", 10).Line2);
        Try("ToTle (fit) of the elements", () => ke.ToTle("SAT", 25544, "24001A").Line2);

        var byAxis = MeanElements.CreateWithSemiMajorAxis(Epoch, ke.SemiMajorAxis() / 1000.0, e, 51.64, 120.0, 80.0, 30.0);
        var ommByAxis = new Omm(CcsdsHeader.CreateDefault(), new OmmMetadata("SAT", "2024-001A", "EARTH", "TEME", "UTC", "SGP4"), new OmmData(byAxis));
        Try("ToMeanElements of SEMI_MAJOR_AXIS", () => ommByAxis.ToMeanElements().PerigeeRadius());
    }
}
