// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The sub-observer point (#996) against CSPICE's <c>subpnt_c</c> (<c>tools/subpoint_reference/subpoint_tests.c</c>,
/// <c>Data/SubPointReference</c>), every 3600 s over 2024-01-10 TDB, the nine corrections: five two-body Earth orbits
/// read from their SPK (LEO 700 km sun-synchronous, LEO 420 km, polar LEO 500 km, GEO, Molniya), LRO on the Moon, the
/// kernel site DSS-13 on the Moon and on the Earth, and a site built from geodetic coordinates on the Moon (its SPK the
/// position of those coordinates on the <c>pck00011</c> ellipsoid); the point, the target epoch, the vector from the
/// observer, the WGS84 coordinates of the point and the WGS84 altitude of the observer (<c>recgeo_c</c>).
/// </summary>
[Collection(nameof(SubPointReferenceCollection))]
public class SubObserverPointReferenceTests
{
    private readonly SubPointReferenceKernels _reference;
    private readonly ITestOutputHelper _output;

    public SubObserverPointReferenceTests(SubPointReferenceKernels reference, ITestOutputHelper output)
    {
        _reference = reference;
        TestKernels.EnsureLro();
        _output = output;
    }

    // Thresholds per kind of correction, twice the worst over the observers (Linux, 2026-12-17; the CI logs print the
    // figures of Linux, Windows and macOS arm64): the point and srfvec in m, the target epoch in s, the WGS84 longitude
    // and latitude in rad, the WGS84 altitude of the point and of the observer in m. Without correction the reads differ
    // by the rounding of the ephemerides; with LT and CN by CSPICE's own corrected epoch, et ∓ lt in double, which resolves
    // 1.2e-7 s in 2024 (3.6 mm at the 30 km/s of the Earth, the C model of tools/subpoint_reference with the epochs rounded
    // to the tick reproduces it), the library reading the exact epoch (ApparentPositionReader); with +S by the model of the
    // stellar aberration (M1 of the design)
    private static readonly Dictionary<string, double[]> Tolerances = new()
    {
        ["NONE"] = [3.3e-5, 2.4e-7, 4.3e-5, 8.3e-11, 2.6e-7, 3.7e-5],
        ["LT/CN"] = [6.0e-3, 2.4e-7, 7.3e-3, 2.2e-8, 2.5e-5, 6.4e-3],
        ["+S"] = [3.2e-2, 2.4e-7, 1.34e-1, 2.2e-8, 2.0e-5, 5.2e-2]
    };

    private static readonly string[] Quantities = ["point", "target epoch", "srfvec", "longitude/latitude", "altitude", "observer altitude"];

    private static readonly Dictionary<string, CelestialBody> Targets = new()
    {
        ["EARTH"] = new CelestialBody(PlanetsAndMoons.Earth),
        ["MOON"] = new CelestialBody(PlanetsAndMoons.Moon)
    };

    private ILocalizable Observer(string name, CelestialBody earth)
    {
        var start = TimeSystem.Time.CreateTdb(_reference.Root.GetProperty("start").GetDouble());
        switch (name)
        {
            case "LRO":
                return new Spacecraft(-85, "LRO", start, 1000.0, 3000.0, new Clock("LRO_CLK", 65536));
            case "DSS-13":
                return new Site(13, "DSS-13", earth);
            case "-990010":
            {
                var site = _reference.Root.GetProperty("site");
                var coordinates = new Planetodetic(site.GetProperty("longitude").GetDouble(), site.GetProperty("latitude").GetDouble(),
                    site.GetProperty("altitude").GetDouble(), ReferenceEllipsoid.Of(earth));
                return new Site(990, "SUBPOINT_SITE", earth, coordinates);
            }
            default:
                int id = int.Parse(name, System.Globalization.CultureInfo.InvariantCulture);
                return new Spacecraft(id, "SUBPOINT" + (-id), start, 1000.0, 3000.0, new Clock("SUBPOINT" + (-id) + "_CLK", 65536));
        }
    }

    private static Aberration ParseAberration(string text) => text switch
    {
        "NONE" => Aberration.None, "LT" => Aberration.LT, "LT+S" => Aberration.LtS, "CN" => Aberration.CN,
        "CN+S" => Aberration.CnS, "XLT" => Aberration.XLT, "XLT+S" => Aberration.XltS, "XCN" => Aberration.XCN,
        "XCN+S" => Aberration.XcnS, _ => throw new ArgumentException(text)
    };

    [Fact]
    public void NearPoint_IsSubpntNearPoint()
    {
        Measure("NEAR POINT/ELLIPSOID", SubPointMethod.NearPoint);
    }

    [Fact]
    public void Intercept_IsSubpntIntercept()
    {
        Measure("INTERCEPT/ELLIPSOID", SubPointMethod.Intercept);
    }

    private void Measure(string spiceMethod, SubPointMethod method)
    {
        var worst = new Dictionary<string, double[]>();
        var wgs84 = ReferenceEllipsoid.Wgs84;
        foreach (var c in _reference.Root.GetProperty("cases").EnumerateArray())
        {
            if (c.GetProperty("method").GetString() != spiceMethod)
            {
                continue;
            }

            var target = Targets[c.GetProperty("target").GetString()];
            var observer = Observer(c.GetProperty("observer").GetString(), Targets["EARTH"]);
            var abc = c.GetProperty("aberration").GetString();
            var aberration = ParseAberration(abc);
            string key = $"{c.GetProperty("observer").GetString()}/{c.GetProperty("target").GetString()} {(abc == "NONE" ? "NONE" : abc.Contains("+S") ? "+S" : "LT/CN")}";
            if (!worst.TryGetValue(key, out var w))
            {
                w = new double[6];
                worst[key] = w;
            }

            foreach (var row in c.GetProperty("points").EnumerateArray())
            {
                var v = row.EnumerateArray().Select(e => e.GetDouble()).ToArray();
                var epoch = TimeSystem.Time.CreateTdb(v[0]);
                var p = observer.SubObserverPoint(target, epoch, method, aberration, wgs84);
                var expectedPoint = new Vector3(v[1], v[2], v[3]);
                var expectedSrf = new Vector3(v[5], v[6], v[7]);
                w[0] = System.Math.Max(w[0], (p.Position - expectedPoint).Magnitude());
                w[1] = System.Math.Max(w[1], System.Math.Abs(p.TargetEpoch.ToTdb().TimeSpanFromJ2000().TotalSeconds - v[4]));
                w[2] = System.Math.Max(w[2], (p.ObserverToPoint - expectedSrf).Magnitude());
                w[3] = System.Math.Max(w[3], System.Math.Max(System.Math.Abs(p.Planetodetic.Latitude - v[9]),
                    System.Math.Abs(System.Math.IEEERemainder(p.Planetodetic.Longitude - v[8], 2.0 * System.Math.PI))));
                w[4] = System.Math.Max(w[4], System.Math.Abs(p.Planetodetic.Altitude - v[10]));
                // The observer's altitude is that of its geometric position (column 12); column 11, the point minus
                // srfvec, is the apparent position under +S
                w[5] = System.Math.Max(w[5], System.Math.Abs(p.ObserverAltitude - v[12]));
            }
        }

        foreach (var (key, w) in worst.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            _output.WriteLine($"{spiceMethod} {key}: point {w[0]:E3} m, trgepc {w[1]:E3} s, srfvec {w[2]:E3} m, lon/lat {w[3]:E3} rad, alt {w[4]:E3} m, observer alt {w[5]:E3} m");
        }

        var faults = new List<string>();
        foreach (var (key, w) in worst)
        {
            var tolerance = Tolerances[key[(key.IndexOf(' ') + 1)..]];
            for (int i = 0; i < w.Length; i++)
            {
                if (!(w[i] <= tolerance[i]))
                {
                    faults.Add($"{key} {Quantities[i]} {w[i]:E3} > {tolerance[i]:E3}");
                }
            }
        }

        Assert.True(faults.Count == 0, string.Join("; ", faults));
    }
}
