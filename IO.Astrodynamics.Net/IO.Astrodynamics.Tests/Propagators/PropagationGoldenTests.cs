// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Tests.Propagators.Variational;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Propagators;

/// Bit-for-bit golden of three RK7(8) propagations: every accepted step and the state at every epoch of the former output
/// states (<see cref="FormerOutputGrid"/>: since PR 3 of #955 a propagation computes no output, and the golden reads the
/// solution there, bit for bit the outputs it was captured from).
/// Bit-for-bit golden of three RK7(8) propagations: every accepted step and every output state.
/// </summary>
/// <remarks>
/// <para>
/// Captured on <c>main</c> before the force partial derivatives and the variational equations of phase 2, feature 1
/// (lots B and A), which must not move a single bit of the trajectory. Recaptured with the fix of #363: the output
/// states, and the event and restart of a maneuver, come from shortened RK7(8) steps instead of a cubic Hermite
/// interpolation. The accepted steps before the maneuver did not move; the output states moved by up to 13 m, 77 m and
/// 63 m, and the maneuver by 99 µs. Recaptured with the fix of #368: the initial state goes through the Keplerian
/// elements, whose angles now come from atan2 instead of acos, so it is closer to the given state (the GEO z velocity is
/// now exactly the 10 m/s given, against 10 + 3.3e-11 before); the GEO and maneuver cases moved by 1.4 µm at most, the
/// SRP case did not move, and the maneuver epoch is unchanged. Recaptured with the fix of #360: SRP reads geometric
/// positions instead of the light time from the observer, so the SRP case moved by 1.7 mm and 1.8e-6 m/s at most, with
/// the same 102 steps; the two other cases have no SRP and did not move. Recaptured with the fix of #398: a state vector
/// at the start of the window is taken as it is, instead of through the Keplerian elements, so each case starts from
/// exactly the state given (1.9e-9 m and 2.1e-12 m/s away before, at most); the SRP case moved by 6.0 mm and 6.1e-6 m/s
/// at most, with 99 steps instead of 102 (the step control took other steps from the start), the GEO case by 9.2e-7 m,
/// the maneuver case by 5.8e-7 m, with the maneuver epoch unchanged. Recaptured with the fixes of #411 and #409: drag
/// takes the exact geodetic altitude, which the relation of the surface used to put up to 1.7 km too high at 400 km and
/// mid-latitudes, and NRLMSISE-00 takes the epoch in UTC instead of the TDB calendar; the SRP case, the only one with
/// drag, moved by 118 m and 0.133 m/s at most over the 3 h (117 m from the altitude, 1.06 m from the time scale), with
/// 102 steps instead of 99; the two other cases did not move. Recaptured with the fix of #434: the shadow fraction is
/// the sum of two circular segments instead of the closed form of the two-circle area, which cancelled near the
/// contacts of the penumbra; the acceleration in the penumbra changed by the rounding of the former form (a few 1e-9 of
/// ν, up to 1e-5 within a millimetre of a contact), and the step control took other steps from the first step whose
/// acceleration changed (step 13, at 1 646 s): the SRP case moved by 0.41 mm and 4.6e-7 m/s at most over the 3 h, with
/// the same 102 steps, less than its own integration error (1.19 mm at 1e-11 against 1e-13 then, one draw: see #410 below); the two other cases have
/// no SRP and did not move. Recaptured with the fix of #410: the harmonics of EGM2008 take its own GM and reference
/// radius (3.986004415e14 m³/s², 6378136.3 m) instead of those of the kernels (3.98600435507e14 m³/s², 6378136.6 m),
/// 7.9e-8 of the harmonics; every case has a geopotential and moved. The GEO case by 1.6 mm and 1.2e-7 m/s at most,
/// with 46 steps instead of 45; the maneuver case by 24.6 mm and 2.4e-5 m/s, the same 22 and 72 steps, the maneuver
/// 0.36 µs later; the SRP case by 13.4 mm and 1.7e-5 m/s, 99 steps instead of 102. The change of the field alone moves
/// that case by 11.6 mm (the same propagation at 1e-13 with the old and the new constants); the rest is its integration
/// error at 1e-11 against 1e-13, which is not one figure: it depends on where the steps fall around the shadow passage,
/// 1.3 mm with the old field, 24.4 mm with the new one, and from 0.9 to 36 mm over the 3 h for radii of the field from
/// 6378136.2 to 6378136.7 m (98 to 103 steps), building up over 30 to 60 min in the middle of the arc (#445).
/// Recaptured with #501: about the Earth the propagation integrates over TT seconds, the forces at the TDB label of
/// TT₀ + t; the window ends at its end label. The GEO case moved by 20.8 mm at the end of its day (|v|·δ with δ, the
/// change of TDB − TT, 6.68e-6 s), the same 46 steps; the maneuver case by 8.3 mm at the end (|v|·δ, 7.7 mm), the same
/// 22 and 72 steps, the maneuver 2.4e-7 s later, at the perigee in TT seconds; the SRP case by 31.1 mm, with 103 steps
/// instead of 99. Traced (choice 14): the steps are bit for bit up to step 2; the TT labels of stages 1 and 4 of step 2
/// fall one tick after those of main (TDB − TT has changed by 1.6e-8 and 1.8e-8 s, which carried TDB₀ + t across a
/// tick), where the Earth has turned by 7.3e-12 rad: the geopotential acceleration moves by 2e-16 to 8e-16 of itself,
/// the error estimate of step 2 by 8.27e-5 (its z position, of a scale of 1.7e-5 m), and step 3 is 1.03e-5 shorter;
/// from there the steps differ. With the stage labels of main and the TT length (a counterfactual build), the 98 first
/// steps are bit for bit those of main. Of the 31.1 mm, 6.6 mm are the dynamics (the case at 1e-13 on main and on the
/// branch) and 24.4 mm the integration error of main's 99 steps at 1e-11, which the 103 steps do not have (0.07 mm).
/// Recaptured with #625: a number of seconds becomes the nearest tick of a <see cref="TimeSystem.Time"/> instead of its
/// truncation, so the TDB labels of the stages, of the outputs and of TDB − TT move by a tick at most. The first step
/// changes in its last bits (the end velocity of step 0 by 2.3e-13, 3.6e-15 and 5.7e-14 m/s), and the step control takes
/// other steps from there, the same 103, 46 and 22 + 72; the maneuver epoch is unchanged. 76, 61 and 94 of the 181, 145
/// and 241 output labels are a tick later (their nearest tick); the output states moved by 1.37 mm and 1.4e-6 m/s (SRP),
/// 0.31 mm and 2.2e-8 m/s (GEO), 0.82 mm and 9.0e-7 m/s (maneuver) at most, at the scale of |v| times a tick (0.77 mm in
/// LEO, 0.31 mm at GEO) and of the integration error at 1e-11 of other steps (see #410 above).
/// Recaptured with #561: the orientation cache of the Earth interpolates its 60 s points by the exact SLERP instead of the
/// normalised-Lerp fallback of <c>Quaternion.Slerp</c>, which was up to 3.4e-10 rad off (the exact SLERP 2.4e-12 rad from
/// <c>sxform</c>); every case has a geopotential and moved from its first step. The GEO case by 2.1e-6 m and 1.4e-10 m/s at
/// most, the same 46 steps; the maneuver case by 1.1e-6 m and 1.0e-9 m/s, the same 22 and 72 steps, the maneuver epoch
/// unchanged; the SRP case by 1.66 mm and 1.9e-6 m/s, 100 steps instead of 103, the integration error at 1e-11 of other
/// steps (see #410 above).
/// Recaptured with #445: the adaptive RK7(8) takes no step across a shadow contact, so the SRP case takes 89 steps
/// instead of 100, the step placement no longer drawing its integration error at 1e-11 (0.17 to 0.22 mm over 12 initial
/// steps against 1e-14, 0.26 to 40 mm before, <see cref="ShadowContactStepBoundaryTests"/>); its output states moved by
/// 1.70 mm and 1.9e-6 m/s at most. The GEO and maneuver cases have no SRP: bit for bit.
/// Recaptured with lot 2 of #956: the geopotential takes (Re/r)^n by a running product applied once per degree to its
/// m sums, and the third body (1 + q)^(3/2) as (1 + q)·√(1 + q), instead of Math.Pow; the steps of every case keep their
/// number (46, 89, 22 + 72) and the maneuver its epoch; the output states moved by 3.8e-7 m and 3.2e-10 m/s at most (SRP),
/// 4.7e-10 m (maneuver) and 0 (GEO, whose steps moved in their last bits), far below the integration error at 1e-11
/// (0.17 to 0.22 mm for the SRP case, see #445 above).
/// Recaptured with #980 (design PR #986, D1 (d), decided by S. Guillet, 2026-12-15): a read within a tick before the end
/// of an RK7(8) run is the instant from the stored end of the last step instead of the continuous extension of the step;
/// the last output of the maneuver case, whose read at the window end of its TDB window landed one ulp of its two
/// segments before the end of the run, moved by one ulp in one value (−476.35154252690756 to −476.3515425269075); the
/// other values and cases bit for bit.
/// A golden holds on one platform only (the mathematical library differs between
/// operating systems), so the test is in the <c>Validation</c> category, which the CI runs on Linux only.
/// </para>
/// <para>
/// The cases avoid two known defects, so that fixing them does not invalidate the golden: SRP is zero when the Sun is
/// among the bodies (#356), and the propagation must be in ICRF (#357). The SRP case therefore has the Moon as only
/// third body.
/// </para>
/// <para>
/// To recapture after an intended change of the trajectory, set the environment variable
/// <c>IO_ASTRODYNAMICS_GOLDEN_CAPTURE</c> to the <c>Data/Golden</c> directory of the test project and run the test: it
/// writes the files instead of comparing, then fails, so that a capture never passes unnoticed.
/// </para>
/// </remarks>
[Trait("Category", "Validation")]
public class PropagationGoldenTests
{
    private const string CaptureVariable = "IO_ASTRODYNAMICS_GOLDEN_CAPTURE";
    private const string GoldenDirectory = "Data/Golden";

    private static readonly TimeSystem.Time Start = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);

    public PropagationGoldenTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("rk78_leo_drag_srp")]
    [InlineData("rk78_geo_moon_sun")]
    [InlineData("rk78_leo_maneuver")]
    public void Rk78Propagation_IsBitIdenticalToGolden(string caseName)
    {
        // Arrange
        var fileName = caseName + ".json";

        // Act
        var actual = GoldenRecord.From(Propagate(caseName), OutputStep(caseName));

        // Assert
        var captureDirectory = Environment.GetEnvironmentVariable(CaptureVariable);
        if (!string.IsNullOrEmpty(captureDirectory))
        {
            File.WriteAllText(Path.Combine(captureDirectory, fileName), JsonSerializer.Serialize(actual));
            Assert.Fail($"Golden {fileName} captured in {captureDirectory}, not compared.");
        }

        var expected = JsonSerializer.Deserialize<GoldenRecord>(File.ReadAllText(Path.Combine(GoldenDirectory, fileName)));
        AssertBitIdentical(expected!, actual);
    }

    /// <summary>
    /// The same propagations with the variational equations (Φ, Ψ for Cd and Cr, and Q): the step control is on the
    /// state only and the variational stages never feed the state, so the trajectory is the same golden (A2).
    /// </summary>
    [Theory]
    [InlineData("rk78_leo_drag_srp")]
    [InlineData("rk78_geo_moon_sun")]
    [InlineData("rk78_leo_maneuver")]
    public void Rk78PropagationWithTheVariationalEquations_IsBitIdenticalToGolden(string caseName)
    {
        // Arrange
        var options = new VariationalOptions(ForceParameters.DragCoefficient | ForceParameters.ReflectivityCoefficient,
            new ConstantProcessNoise(new[] { 1e-12, 0.0, 0.0, 0.0, 1e-12, 0.0, 0.0, 0.0, 1e-12 }));

        // Act
        var solution = Propagate(caseName, options);

        // Assert
        Assert.All(solution.Segments, segment => Assert.NotNull(segment.Variational));
        var expected = JsonSerializer.Deserialize<GoldenRecord>(
            File.ReadAllText(Path.Combine(GoldenDirectory, caseName + ".json")));
        AssertBitIdentical(expected!, GoldenRecord.From(solution, OutputStep(caseName)));
    }

    // The output step the golden of a case was captured at, 11.x's (PropagationOptions.OutputStep, removed by PR 3 of
    // #955): its states are read at the epochs of the former outputs (FormerOutputGrid), so the golden keeps them
    private static TimeSpan OutputStep(string caseName) =>
        caseName == "rk78_geo_moon_sun" ? TimeSpan.FromSeconds(600.0) : TimeSpan.FromSeconds(60.0);

    private static PropagationSolution Propagate(string caseName, VariationalOptions options = null)
    {
        return caseName switch
        {
            "rk78_leo_drag_srp" => PropagateLeoWithDragAndSrp(options),
            "rk78_geo_moon_sun" => PropagateGeo(options),
            "rk78_leo_maneuver" => PropagateLeoWithManeuver(options),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName))
        };
    }

    private static PropagationSolution PropagateLeoWithDragAndSrp(VariationalOptions options)
    {
        // 400 km, 51.6 deg, EGM2008 10x10, NRLMSISE-00 (nominal space weather), Moon, drag and SRP, 3 h.
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            GeopotentialModelParameters.Egm2008(10).WithoutTides(),
            new Nrlmsise00Model(SpaceWeather.Nominal), gravitationalParameter: TestHelpers.EarthKernelGm);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var orbit = new StateVector(new Vector3(6778137.0, 0.0, 0.0), new Vector3(0.0, 4751.0, 5993.0), earth, Start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1951, "GOLDEN1", 100.0, orbit, 1000.0, new Clock("golden1", 65536), 10.0, 2.2,
            null, 1.5);

        return spacecraft.PropagateWithVariational(new Window(Start, Start.AddHours(3.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, ThirdBodies = new CelestialItem[] { earth, moon }, AtmosphericDrag = true, SolarRadiationPressure = true },
            options);
    }

    private static PropagationSolution PropagateGeo(VariationalOptions options)
    {
        // GEO, EGM2008 10x10, Moon and Sun, 1 day.
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var sun = new CelestialBody(Stars.Sun);
        var orbit = new StateVector(new Vector3(42164137.0, 0.0, 0.0), new Vector3(0.0, 3074.66, 10.0), earth, Start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1952, "GOLDEN2", 2000.0, orbit, 5000.0, new Clock("golden2", 65536));

        return spacecraft.PropagateWithVariational(new Window(Start, Start.AddDays(1.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, ThirdBodies = new CelestialItem[] { earth, moon, sun } },
            options);
    }

    private static PropagationSolution PropagateLeoWithManeuver(VariationalOptions options)
    {
        // 400 x 1000 km LEO starting at apogee, EGM2008 10x10, Moon and Sun, apogee raised to 2000 km at the first
        // perigee (about 50 min later), 4 h.
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start,
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start);
        var sun = new CelestialBody(Stars.Sun);
        var orbit = new StateVector(new Vector3(-7378137.0, 0.0, 0.0), new Vector3(0.0, -5509.9, -4623.4), earth, Start,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1953, "GOLDEN3", 1000.0, orbit, 3000.0, new Clock("golden3", 65536));
        var tank = new FuelTank("golden3tank", 1000.0, 1000.0, "model", "sn1");
        var engine = new Engine("golden3engine", 300.0, 10.0, tank, "model", "sn1");
        spacecraft.AddFuelTank(tank);
        spacecraft.AddEngine(engine);
        spacecraft.SetManeuvers(new ApogeeHeightManeuver(8378137.0, engine, Start, TimeSpan.Zero, earth));

        return spacecraft.PropagateWithVariational(new Window(Start, Start.AddHours(4.0)),
            new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }, ThirdBodies = new CelestialItem[] { earth, moon, sun } },
            options);
    }

    private static void AssertBitIdentical(GoldenRecord expected, GoldenRecord actual)
    {
        Assert.Equal(expected.Segments.Count, actual.Segments.Count);
        for (int s = 0; s < expected.Segments.Count; s++)
        {
            Assert.Equal(expected.Segments[s].Steps.Count, actual.Segments[s].Steps.Count);
            AssertSameBits(expected.Segments[s].BaseEpoch, actual.Segments[s].BaseEpoch, $"segment {s} base epoch");
            for (int i = 0; i < expected.Segments[s].Steps.Count; i++)
            {
                AssertSameBits(expected.Segments[s].Steps[i], actual.Segments[s].Steps[i], $"segment {s}, step {i}");
            }
        }

        Assert.Equal(expected.States.Count, actual.States.Count);
        for (int i = 0; i < expected.States.Count; i++)
        {
            AssertSameBits(expected.States[i], actual.States[i], $"output state {i}");
        }
    }

    private static void AssertSameBits(double[] expected, double[] actual, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int k = 0; k < expected.Length; k++)
        {
            AssertSameBits(expected[k], actual[k], $"{what}, value {k}");
        }
    }

    private static void AssertSameBits(double expected, double actual, string what)
    {
        Assert.True(BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual),
            $"{what}: expected {expected:R}, got {actual:R}");
    }

    /// <summary>
    /// Every accepted step (cumulative time, step size, start and end position, velocity and acceleration) and every
    /// state at the epochs of the former output states (TDB seconds from J2000, position, velocity; the output states of
    /// 11.x, bit for bit, read by <see cref="PropagationSolution.GetStateVector"/> at <see cref="FormerOutputGrid"/>) of a
    /// solution. The default JSON serialization of a double round-trips exactly.
    /// </summary>
    private sealed record GoldenRecord(List<GoldenSegment> Segments, List<double[]> States)
    {
        public static GoldenRecord From(PropagationSolution solution, TimeSpan outputStep)
        {
            var segments = solution.Segments.Select(segment => new GoldenSegment(
                segment.BaseEpoch.TimeSpanFromJ2000().TotalSeconds,
                segment.Steps.Select(step => new[]
                {
                    step.CumulativeTime, step.StepSizeSeconds,
                    step.StartPosition.X, step.StartPosition.Y, step.StartPosition.Z,
                    step.StartVelocity.X, step.StartVelocity.Y, step.StartVelocity.Z,
                    step.EndPosition.X, step.EndPosition.Y, step.EndPosition.Z,
                    step.EndVelocity.X, step.EndVelocity.Y, step.EndVelocity.Z,
                    step.StartAcceleration.X, step.StartAcceleration.Y, step.StartAcceleration.Z,
                    step.EndAcceleration.X, step.EndAcceleration.Y, step.EndAcceleration.Z
                }).ToList())).ToList();
            var states = FormerOutputGrid.States(solution, solution.Window, outputStep).Select(state => new[]
            {
                state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds,
                state.Position.X, state.Position.Y, state.Position.Z,
                state.Velocity.X, state.Velocity.Y, state.Velocity.Z
            }).ToList();
            return new GoldenRecord(segments, states);
        }
    }

    private sealed record GoldenSegment(double BaseEpoch, List<double[]> Steps);
}
