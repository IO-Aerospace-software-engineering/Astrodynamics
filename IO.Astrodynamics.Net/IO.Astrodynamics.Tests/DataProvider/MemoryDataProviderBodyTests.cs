// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.DataProvider;

/// <summary>
/// The library on a <see cref="IO.Astrodynamics.DataProvider.MemoryDataProvider"/> set as the global provider (#680), in
/// the child process <c>IO.Astrodynamics.Tests.ColdStart</c> (mode <c>memory-provider</c>): the test process never swaps
/// the global provider (#631), since an object another test class builds during the swap keeps that provider for its life,
/// and a static frame reads the provider set at each of its transforms (11.0.0, structuring choice 1 of #668).
/// </summary>
/// <remarks>
/// The child checks that the provider's missing data throw the type SPICE throws, which the library's handlers of missing
/// data catch: the Earth built with its info only, with its barycentre's, with the SSB's, without a state or a day before
/// its stored states, and the Moon with its own info only, have a null orbit and an infinite sphere of influence, as the
/// Earth built on SPICE at 1500-01-01, outside de440s (the reference, checked in the same child before the swap); within
/// the stored states the Earth has its orbit. The orientation cache of a propagation over a memory frame whose two entries
/// an hour apart do not reach its buffer points builds, and its orientation between two grid points is the closed form of
/// the rotation about the entries' axis. Before #680 the child threw <see cref="System.Collections.Generic.KeyNotFoundException"/>
/// ('3'), and the cache <see cref="ArgumentException"/>. An identifier the provider has no information on throws, through
/// each public path, the <see cref="ArgumentException"/> naming <c>naifId</c> of the SPICE provider (#680, decided by
/// S. Guillet, 2026-11-14), while the Earth and the Moon above, whose barycentre's information is missing, still build; a
/// Lagrange point, through <see cref="IO.Astrodynamics.Body.CelestialItem.Create"/>, which reads its state only, builds
/// without an orbit where its state at J2000 is missing, as SPICE's L3, whose state its kernels lack, and its read at an
/// epoch without its state throws <see cref="InvalidOperationException"/> (#862, decided by S. Guillet, 2026-12-05). The
/// class runs in the collection of <see cref="ColdStartTests"/>,
/// alone, for the handles a child inherits on Windows.
/// </remarks>
[Collection(nameof(ColdStartCollection))]
public class MemoryDataProviderBodyTests
{
    private readonly ITestOutputHelper _output;

    public MemoryDataProviderBodyTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // One child for the class: its checks cover every case of the theory below
    private static readonly Lazy<string> ChildOutput = new(() => ColdStartTests.RunChild("(memory-provider)", "memory-provider"));

    [Fact]
    public void BodyWithoutBarycentreData_BuildsWithoutOrbit_AndTheOrientationCacheKeepsThePointsUnavailable_AsOnSpice()
    {
        string output = ChildOutput.Value;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("MEASURE #680 orientation cache", output);
    }

    /// <summary>
    /// On a memory provider the grid of the ephemeris cache of a propagation is read epoch by epoch, each point the read of
    /// its epoch: only a body whose read is SPICE's alone is read in chunks through the native proxy (#956).
    /// </summary>
    [Fact]
    public void EphemerisCache_OnAMemoryProvider_ReadsEachEpoch()
    {
        string output = ChildOutput.Value;
        Assert.Contains("OK #956 memory, the Sun is not read through SPICE's chunks", output);
        Assert.Contains("OK #956 memory, every point of the ephemeris cache is the read of its epoch", output);
    }

    /// <summary>
    /// A natural body whose data provider gives a GM that is not finite and above 0 (NaN, ±Infinity, a negative value) keeps
    /// it, its mass GM / G, and every user of a GM refuses it (#935, decided by S. Guillet, 2026-12-07): the conversions and
    /// the two-body motion about it, the Lambert solver and Gauss's method with the <see cref="InvalidOperationException"/>
    /// of the conversions (#863, #913) naming the centre, its id and its <c>BODY399_GM</c>, before any state or observation
    /// is read; a propagation about it with the <see cref="ArgumentException"/> of its central body (<c>spacecraft</c>); an
    /// impulse given it as <c>maneuverCenter</c> with the <see cref="InvalidOperationException"/> of the maneuver checks
    /// (#863), naming <c>BODY301_GM</c>. Since #929 a body built from custom parameters can no longer have such a GM, its
    /// mass refused, so the provider's is the path that reaches these refusals. A third body of such a GM is refused too
    /// (#940, <see cref="ThirdBodies_OfAGmNotFiniteOrNegative_AreRefusedOnEveryPath_AndOfGmZeroAccepted"/>).
    /// </summary>
    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("-398600441800000")]
    public void UsersOfAGm_AboutACentreOfAGmNotAboveZero_RefuseIt(string gm)
    {
        string label = $"OK #935 memory, a centre of GM {gm}";
        foreach (string user in new[]
                 {
                     "a state's Keplerian elements", "a state's equinoctial elements", "the state of elements", "the two-body motion of a state",
                     "the two-body motion of elements", "the period", "the mean motion", "the Lambert solver", "Gauss's method"
                 })
        {
            Assert.Contains($"{label}, {user}, InvalidOperationException naming the centre, its BODY399_GM and its need", ChildOutput.Value);
        }

        Assert.Contains($"{label}, its GM kept", ChildOutput.Value);
        Assert.Contains($"{label}, its mass GM / G", ChildOutput.Value);
        Assert.Contains($"{label}, a propagation about it: ArgumentException (spacecraft) naming the centre and its GM", ChildOutput.Value);
        Assert.Contains($"{label}, the Moon of that GM", ChildOutput.Value);
        Assert.Contains($"{label}, an impulse given it as maneuverCenter: InvalidOperationException naming the centre and its BODY301_GM",
            ChildOutput.Value);
    }

    /// <summary>
    /// A third body whose GM is NaN, ±Infinity or negative (#940, decided by S. Guillet, 2026-12-07) is refused at the start
    /// of the run, before its re-arm, with an <see cref="ArgumentException"/> naming the parameter that carries the bodies
    /// (<c>options</c> for <c>PropagationOptions.ThirdBodies</c> and the bodies of a scenario, <c>config</c> for a Monte
    /// Carlo campaign, <c>integrator</c> for the third-body forces of an integrator) and, in its message, the body, its id,
    /// its GM and its <c>BODY301_GM</c>: on every path (the options constructor, <c>Spacecraft.Propagate</c>, a batch task,
    /// the integrator constructor, the run of a propagator whose integrator was given the force after it, a scenario of
    /// bodies or of <c>ThirdBodies</c>, a Monte Carlo campaign, SSB mode), under the adaptive and the fixed-step RK7(8), the spacecraft
    /// not re-armed, the scenario not simulated and its star not propagated; the message gives the GM. A third body of GM 0
    /// or −0 is accepted, a point-mass run with it bit for bit the run without it, about the Earth and in SSB mode, through
    /// the options, an integrator with its forces and a scenario.
    /// </summary>
    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("-4900000000000")]
    public void ThirdBodies_OfAGmNotFiniteOrNegative_AreRefusedOnEveryPath_AndOfGmZeroAccepted(string gm)
    {
        foreach (string integrator in new[] { "RK7(8)", "fixed-step RK7(8)" })
        {
            string label = $"OK #940 memory, a third body of GM {gm}, {integrator}";
            foreach (var (path, paramName) in new[]
                     {
                         ("CentralBodyPropagator of options", "options"), ("Spacecraft.Propagate", "options"),
                         ("PropagationTask in a batch", "options"), ("CentralBodyPropagator of an integrator", "integrator"),
                         ("PropagatorBase.Propagate", "integrator"), ("Scenario.Simulate of its bodies", "options"),
                         ("Scenario.Simulate of ThirdBodies", "options"), ("MonteCarloPropagator", "config"), ("SSB mode", "options")
                     })
            {
                Assert.Contains($"{label}, {path}: ArgumentException ({paramName}) naming the third body, its GM and its BODY301_GM ({paramName})",
                    ChildOutput.Value);
                if (path != "SSB mode")
                {
                    Assert.Contains($"{label}, {path}: the spacecraft not re-armed", ChildOutput.Value);
                }
            }

            Assert.Contains($"{label}, Scenario.Simulate of its bodies: not simulated, no star propagated", ChildOutput.Value);
            Assert.Contains($"{label}, Scenario.Simulate of ThirdBodies: not simulated, no star propagated", ChildOutput.Value);
            Assert.Contains($"{label}, SSB mode: the spacecraft not propagated", ChildOutput.Value);
            foreach (string zero in new[] { "0", "-0" })
            {
                foreach (string mode in new[] { "about the Earth", "SSB mode" })
                {
                    Assert.Contains($"OK #940 memory, a third body of GM {zero}, {integrator}, {mode}: the Moon of GM {zero} is a third body of the run",
                        ChildOutput.Value);
                    Assert.Contains($"OK #940 memory, a third body of GM {zero}, {integrator}, {mode}: accepted, bit for bit the run without it",
                        ChildOutput.Value);
                }

                Assert.Contains($"OK #940 memory, a third body of GM {zero}, {integrator}, an integrator with its forces: accepted, bit for bit the run without it",
                    ChildOutput.Value);
                Assert.Contains($"OK #940 memory, a third body of GM {zero}, {integrator}, a scenario: simulated (True), bit for bit the run without it (True)",
                    ChildOutput.Value);
            }
        }
    }

    /// <summary>
    /// A propagation about an Earth whose frame has no orientation in a <see cref="IO.Astrodynamics.DataProvider.MemoryDataProvider"/> (#595): a point
    /// mass reads no orientation and runs (before #595 its propagator read the orientation grid when it was built and threw
    /// the provider's <see cref="ArgumentException"/>), and drag, which reads it, still throws that exception when its
    /// propagator is built.
    /// </summary>
    [Fact]
    public void Propagation_AboutAFrameWithoutOrientations_RunsForAPointMass_AndThrowsForDragWhenBuilt()
    {
        Assert.Contains("OK #595 memory, a point mass about a frame without orientations runs, reading none", ChildOutput.Value);
        Assert.Contains("OK #595 memory, drag about a frame without orientations throws ArgumentException when its propagator is built",
            ChildOutput.Value);
    }

    /// <summary>
    /// An id neither provider has information on, through each public path that reads the global provider's body
    /// information: the memory provider throws the exception type and the parameter name of the SPICE provider, the
    /// reference, <see cref="ArgumentException"/> naming <c>naifId</c> (#680, decided by S. Guillet, 2026-11-14; #672 on
    /// SPICE). The child checks both and writes one line per id and path; it exits 1 on a difference.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnknownIdPaths))]
    public void UnknownId_ThrowsAsTheSpiceProvider(int id, string path)
    {
        Assert.Contains($"OK unknown id {id}, {path}: SPICE ArgumentException (naifId)", ChildOutput.Value);
        Assert.Contains($"OK unknown id {id}, {path}: memory ArgumentException (naifId), SPICE ArgumentException (naifId)",
            ChildOutput.Value);
    }

    /// <summary>
    /// The Lagrange points L1 to L5, which SPICE does not name: <c>GetCelestialBodyInfo</c> and <c>new CelestialBody(id)</c>
    /// throw the <see cref="ArgumentException"/> naming <c>naifId</c> of the SPICE provider, while
    /// <see cref="CelestialItem.Create"/> reads no information of a Lagrange point and builds it from its state at J2000 TDB:
    /// on both providers it builds the five points, with their orbit on SPICE where its kernels hold their state, without one
    /// for L3, which they do not hold, and for all five on the memory provider without their states, missing data, not a bad
    /// argument; a read of the point at an epoch without its state throws <see cref="InvalidOperationException"/> on both (a
    /// <see cref="IO.Astrodynamics.Exceptions.SpiceException"/> for SPICE's L3 since R03 of #668). Before #862 (decided by
    /// S. Guillet, 2026-12-05), <see cref="CelestialItem.Create"/> threw that exception for the missing state at J2000 (#680
    /// review, 2026-11-14).
    /// </summary>
    [Theory]
    [MemberData(nameof(LagrangeIdPaths))]
    public void LagrangeId_ThrowsAsTheSpiceProvider_CreateReadsTheState(int id, string path)
    {
        if (path == "CelestialItem.Create")
        {
            Assert.Contains($"OK Lagrange id {id}, {path}: SPICE no exception", ChildOutput.Value);
            Assert.Contains($"OK Lagrange id {id}, {path}: memory without its state no exception", ChildOutput.Value);
            Assert.Contains($"OK Lagrange id {id}, {path}: SPICE {(id == 393 ? "without" : "with")} an orbit", ChildOutput.Value);
            Assert.Contains($"OK Lagrange id {id}, {path}: memory without its state, without an orbit", ChildOutput.Value);
            Assert.Contains($"OK Lagrange id {id}, read at 2024-06-21T12:00:00.0000000 TDB: SPICE {(id == 393 ? "SpiceException" : "no exception")}",
                ChildOutput.Value);
            Assert.Contains($"OK Lagrange id {id}, read at 2024-06-21T12:00:00.0000000 TDB: memory without its state InvalidOperationException",
                ChildOutput.Value);
            return;
        }

        Assert.Contains($"OK Lagrange id {id}, {path}: SPICE ArgumentException (naifId)", ChildOutput.Value);
        Assert.Contains($"OK Lagrange id {id}, {path}: memory ArgumentException (naifId), SPICE ArgumentException (naifId)",
            ChildOutput.Value);
    }

    /// <summary>
    /// The static objects of <c>Barycenters</c>, <c>PlanetsAndMoons</c> and <c>Stars</c> on a memory provider set before any
    /// static class is read, holding the Earth's information only: <c>CelestialItem.Create(391)</c> builds L1 without an
    /// orbit (#862, decided by S. Guillet, 2026-12-05) and its read throws the provider's
    /// <see cref="InvalidOperationException"/> for the missing state of L1, a provider-backed member of a static object the
    /// provider's <see cref="ArgumentException"/> naming <c>naifId</c> at each read; once the data are added, the members
    /// are the data given, combined by exact subtractions. Before, the first read of <c>Barycenters</c> threw a
    /// <see cref="TypeInitializationException"/> that the runtime kept for the life of the process.
    /// </summary>
    [Fact]
    public void StaticBodies_OnAMemoryProvider_ResolveAtFirstRead_AndRetryOnFailure()
    {
        string output = ColdStartTests.RunChild("(static-bodies-memory)", "static-bodies-memory");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("OK CelestialItem.Create(391) without its state, without an orbit", output);
        Assert.Contains("OK L1's read without its state: InvalidOperationException", output);
        Assert.Contains("OK SolarSystemBarycenter.GM without its information, read 2: ArgumentException", output);
        Assert.Contains("OK L1's state is the stored state of 391 minus that of the Earth barycentre", output);
        Assert.Contains("OK SunBody's orbit is its state about the solar system barycentre", output);

        // #940: a provider GM that is not finite and above 0, +Infinity included, refused at each read with the
        // InvalidOperationException naming the missing variable, by the static objects and the deferred Earth of a TLE
        foreach (string gm in new[] { "Infinity", "NaN", "-Infinity", "-1", "0" })
        {
            foreach (var (name, variable) in new[]
                     {
                         ("EarthBody.GM", "BODY399_GM"), ("EARTH_BARYCENTER.GM", "BODY3_GM"), ("SolarSystemBarycenter.GM", "BODY1_GM to BODY10_GM"),
                         ("SunBody.GM", "BODY10_GM"), ("Tle.MeanSemiMajorAxis", "BODY399_GM")
                     })
            {
                Assert.Contains($"OK #940 {name} of a provider GM of {gm}, read 2: InvalidOperationException", output);
                Assert.Contains($"OK #940 {name} of a provider GM of {gm}, read 2: the message names {variable}", output);
            }
        }
    }

    /// <summary>
    /// The static objects on SPICE, the kernels loaded before any read, against SPICE through <c>SpiceApi</c> (the body
    /// information of <c>bodvrd</c>, the state of <c>spkezr</c>), exactly.
    /// </summary>
    [Fact]
    public void StaticBodies_OnSpice_AreTheKernelValues()
    {
        string output = ColdStartTests.RunChild("(static-bodies-spice)", "static-bodies-spice");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("OK EarthBody's orbit is spkezr's state of 399 about 3 in ECLIPJ2000 at J2000 TDB", output);
        Assert.Contains("OK SolarSystemBarycenter has no orbit", output);
    }

    /// <summary>
    /// The static objects first read on an empty memory provider, then on a SPICE provider set afterwards with the kernels
    /// loaded: each read retries on the provider set at that time, and the members are SPICE's (<c>bodvrd</c>, <c>spkezr</c>
    /// through <c>SpiceApi</c>), exactly; once read, an object keeps the provider it read its data from, for its data and its
    /// ephemeris. Before, the retry went back to the provider current when the class was initialized: the objects threw
    /// the memory provider's <see cref="ArgumentException"/> for the life of the process.
    /// </summary>
    [Fact]
    public void StaticBodies_ReadFirstOnAMemoryProvider_ResolveOnTheProviderSetAtTheirNextRead()
    {
        string output = ColdStartTests.RunChild("(static-bodies-switch)", "static-bodies-switch");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("OK SunBody.GM on the empty memory provider: ArgumentException", output);
        Assert.Contains("OK EarthBody's orbit after the switch is spkezr's state of 399 about 3 in ECLIPJ2000 at J2000 TDB", output);
        Assert.Contains("OK EARTH_BARYCENTER's ephemeris after the switch is spkezr's state of 3 about 0 in ICRF", output);
        Assert.Contains("OK EARTH_BARYCENTER's ephemeris, once its data are read, stays SPICE's under a later provider", output);
    }

    /// <summary>
    /// The static objects read on SPICE before any kernel is loaded, then after <c>LoadKernels</c>, in a fresh process: SPICE
    /// names the bodies without kernels but gives no <c>BODYnnn_GM</c> nor <c>BODYnnn_RADII</c>, and a read of a static
    /// object whose data need them throws <see cref="InvalidOperationException"/> naming the missing variable, at each read;
    /// once the kernels are loaded, the members are SPICE's (<c>bodvrd</c>, <c>spkezr</c> through <c>SpiceApi</c>), exactly.
    /// Before, the first read cached the zeros SPICE answered (GM 0, radii 0, J2 NaN, no orbit, the frame IAU_EARTH) for the
    /// life of the process. A first read after a partial load (the leap seconds, the GMs and the PCK) gives what SPICE gives
    /// then (J2 NaN, IAU_EARTH, IAU_MOON, no orbit), and the members follow each later change of the kernel pool: SPICE's
    /// once the kernels are loaded (before, the partial data were kept for the life of the process), the same instances
    /// after a load that changes none of them, an exception after <c>ClearKernels</c>.
    /// </summary>
    [Fact]
    public void StaticBodies_ReadBeforeTheKernels_ThrowAndCacheNothing_ThenAreTheKernelValues()
    {
        string output = ColdStartTests.RunChild("(static-bodies-before-kernels)", "static-bodies-before-kernels");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("OK EarthBody.GM before the kernels, read 2: InvalidOperationException", output);
        Assert.Contains("OK EarthBody's orbit after the kernels is spkezr's state of 399 about 3 in ECLIPJ2000 at J2000 TDB", output);
        Assert.Contains("OK EarthBody.Frame after the kernels ITRF93, SPICE ITRF93", output);
        Assert.Contains("OK EarthBody.Frame after a partial load IAU_EARTH, SPICE IAU_EARTH", output);
        Assert.Contains("OK EarthBody's frame and orbit after the reload of a kernel are the same instances", output);
        Assert.Contains("OK EarthBody.GM after ClearKernels, read 2: InvalidOperationException", output);
        Assert.Contains("OK EarthBody.J2 and Frame after the kernels are loaded again", output);
    }

    /// <summary>
    /// The provider a frame reads (structuring choice 1 and R25 of #668, decided by S. Guillet, 2026-11-19), in a fresh
    /// process that sets two memory providers holding rotations of closed-form angles: a static SPICE frame of
    /// <see cref="Frames.Frame"/> reads the provider set at each transform, a frame built by name the provider of its
    /// construction; a name the memory provider neither holds nor defines throws <see cref="ArgumentException"/>, pointing
    /// to <c>Frame.ICRF</c> for ICRF and EME2000. Before, a static frame kept the provider set when the type was first used.
    /// </summary>
    [Fact]
    public void StaticFrames_ReadTheProviderOfTheProcess_AndFramesByNameTheirOwn()
    {
        string output = ColdStartTests.RunChild("(static-frames-provider)", "static-frames-provider");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _output.WriteLine(line);
        }

        Assert.Contains("OK Frame.GALACTIC follows the provider set since, at the same epoch: 30°", output);
        Assert.Contains("OK Frame.ITRF93 follows it too: 30°", output);
        Assert.Contains("OK a frame built by name keeps the provider of its construction: 90°", output);
        Assert.Contains("OK the memory provider's EME2000: ArgumentException", output);
    }

    public static IEnumerable<object[]> LagrangeIdPaths() =>
        from id in MemoryDataProviderTests.LagrangeIdValues
        from path in new[] { "GetCelestialBodyInfo", "new CelestialBody", "CelestialItem.Create" }
        select new object[] { id, path };

    public static IEnumerable<object[]> UnknownIdPaths() =>
        from id in MemoryDataProviderTests.UnknownIdValues
        from path in new[] { "GetCelestialBodyInfo", "new CelestialBody", "CelestialItem.Create" }
        select new object[] { id, path };
}
