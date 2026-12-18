// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using BenchmarkDotNet.Attributes;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The sub-observer point and the ground track (#996): the near point of the Moon below DSS-13, one point and a day every
/// 60 s (1441 points), without correction and with CN+S, the light time converged on the surface point (CSPICE's
/// <c>zzsfxcor</c>: 2 to 4 reads of the target after its centre's). No threshold: the figures of the design PR #1004.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
public class SubObserverPointBenchmarks
{
    private static readonly Time Start = new(2024, 1, 10, 0, 0, 0, TimeScale.TDB);
    private static readonly Window Day = new(Start, Start.AddDays(1.0));

    /// <summary>The correction.</summary>
    [Params(Aberration.None, Aberration.CnS)]
    public Aberration Aberration { get; set; }

    private Site _site;
    private CelestialBody _moon;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        _site = new Site(13, "DSS-13", earth);
        _moon = new CelestialBody(PlanetsAndMoons.Moon);
    }

    /// <summary>One near point.</summary>
    [Benchmark(Description = "Near point of the Moon below DSS-13")]
    public SurfacePoint NearPoint() => _site.SubObserverPoint(_moon, Start, SubPointMethod.NearPoint, Aberration);

    /// <summary>A day of track every 60 s.</summary>
    [Benchmark(Description = "Ground track, a day every 60 s")]
    public int GroundTrack() => _site.GroundTrack(_moon, Day, TimeSpan.FromSeconds(60.0), aberration: Aberration).Count;
}
