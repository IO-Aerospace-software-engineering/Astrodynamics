// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// Probe of the design of #592 (draft PR, not an implementation): the attitude record between the outputs of a
/// propagation against the law it samples, and the cost of sampling the law adaptively between the outputs.
/// </summary>
/// <remarks>
/// <para>
/// The reference is the law itself, <see cref="Attitude.ComputeStateOrientation"/> on the state of the solution at the
/// epoch (RK7(8), the solution's own dense output, metres-level against nothing coarser than the attitude: 1 m on a LEO is
/// 1.5e-7 rad of nadir), and, for <see cref="NadirAttitude"/>, the closed form: the angle between the front axis of the
/// record and −r̂ of the solution. The CK the library writes is the record to 1.3e-9 rad (ManagedAgainstCk of
/// <see cref="AttitudeRecordTests"/>, <c>pxform</c>), which <see cref="IssueCase_TheCkCarriesTheResidual"/> checks once.
/// </para>
/// <para>
/// The emulation of option A: each interval between two samples of a law is split at its midpoint while the SLERP of its
/// ends is more than τ from the law there, down to a span of 1 ms; the residual of the emulated record is then read every
/// 0.25 s against the law.
/// </para>
/// </remarks>
[Trait("Category", "Validation")]
public class AttitudeBetweenOutputsProbeTests
{
    private readonly ITestOutputHelper _output;

    public AttitudeBetweenOutputsProbeTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private sealed record Case(string Name, double A, double E, double I, double Raan, double ArgP, double M, double Duration);

    private static readonly Case Issue = new("issue LEO i=0.5 u=60", 6878137.0, 0.0, 0.5, 0.0, 0.0, 60.0, 1200.0);
    private static readonly Case Iss = new("LEO e=0.001 i=51.6", 6778137.0, 0.001, 51.6, 30.0, 40.0, 10.0, 5600.0);
    private static readonly Case Ecc = new("e=0.05 a=7500km", 7500000.0, 0.05, 51.6, 30.0, 40.0, 10.0, 6500.0);
    private static readonly Case Molniya = new("Molniya", 26600000.0, 0.74, 63.4, 30.0, 270.0, 300.0, 43100.0);

    private static (Spacecraft Spacecraft, PropagationSolution Solution, Attitude Law, double Seconds) Run(int naifId, Case c, string law, double outputStep, string integrator = "RK78")
    {
        var earth = PlanetsAndMoons.EarthBody;
        var d = IO.Astrodynamics.Constants.Deg2Rad;
        var orbit = new KeplerianElements(c.A, c.E, c.I * d, c.Raan * d, c.ArgP * d, c.M * d, earth, Start, Frames.Frame.ICRF);
        var sc = new Spacecraft(naifId, "PROBE592" + (-naifId), 1000.0, orbit);
        Attitude attitude = law switch
        {
            "Nadir" => new NadirAttitude(Start, TimeSpan.Zero, earth),
            "Lvlh" => TriadAttitude.CreateLvlh(Start, TimeSpan.Zero, earth),
            "InstrumentTriad" => new TriadAttitude(
                sc.AddCircularInstrument("CAM", 0.1, Vector3.VectorZ, Vector3.VectorX, new Vector3(0.3, 0.5, 0.2)),
                new CelestialAttitudeTarget(earth), new CelestialAttitudeTarget(Stars.SunBody), Start, TimeSpan.Zero, earth),
            _ => throw new ArgumentException(law)
        };
        sc.SetManeuvers(attitude);
        var sw = Stopwatch.StartNew();
        var solution = sc.Propagate(new Window(Start, Start.AddSeconds(c.Duration)), new PropagationOptions
        {
            OutputStep = TimeSpan.FromSeconds(outputStep),
            Integrator = integrator == "VV" ? new IO.Astrodynamics.Propagator.Integrators.VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) } : IO.Astrodynamics.Propagator.Integrators.RK78IntegratorOptions.Default
        });
        return (sc, solution, attitude, sw.Elapsed.TotalSeconds);
    }

    private static double Angle(in Quaternion a, in Quaternion b)
    {
        var q = a.Conjugate() * b;
        return 2.0 * System.Math.Atan2(q.VectorPart.Magnitude(), System.Math.Abs(q.W));
    }

    private static Quaternion LawAt(PropagationSolution solution, Attitude law, in TimeSystem.Time t) =>
        law.ComputeStateOrientation(solution.GetStateVector(t)).Rotation;

    private static double Pointing(Spacecraft sc, PropagationSolution solution, in Quaternion q, in TimeSystem.Time t)
    {
        var r = solution.GetStateVector(t).Position;
        return Spacecraft.Front.Rotate(q).Angle(r.Inverse());
    }

    [Theory]
    [InlineData("issue", "Nadir", 60.0)]
    [InlineData("iss", "Nadir", 60.0)]
    [InlineData("iss", "Lvlh", 60.0)]
    [InlineData("iss", "InstrumentTriad", 60.0)]
    [InlineData("iss", "Nadir", 10.0)]
    [InlineData("iss", "InstrumentTriad", 10.0)]
    [InlineData("ecc", "Lvlh", 60.0)]
    [InlineData("molniya", "Lvlh", 60.0)]
    [InlineData("molniya", "Nadir", 60.0)]
    [InlineData("iss", "Nadir", 300.0)]
    [InlineData("iss", "Nadir", 600.0)]
    [InlineData("iss", "InstrumentTriad", 300.0)]
    [InlineData("iss", "Nadir", 60.0, "VV")]
    public void RecordAgainstLaw_AndAdaptiveSampling(string name, string law, double outputStep, string integrator = "RK78")
    {
        var c = name switch { "issue" => Issue, "iss" => Iss, "ecc" => Ecc, _ => Molniya };
        var (sc, solution, attitude, propagationSeconds) = Run(-5920 - System.Math.Abs((name + law + outputStep + integrator).GetHashCode() % 900) - 1000, c, law, outputStep, integrator);
        var earthBody = PlanetsAndMoons.EarthBody;
        Quaternion StoredLawAt(TimeSystem.Time t) => attitude.ComputeStateOrientation(sc.GetEphemeris(t, earthBody, Frames.Frame.ICRF, Aberration.None)).Rotation;
        var record = sc.Frame.GetStateOrientationsToIcrf().ToArray();

        // 1. The record against the law, every 0.25 s
        double worst = 0.0, worstAt = 0.0, worstPointing = 0.0;
        var probeEpochs = new List<TimeSystem.Time>();
        for (double s = 0.0; s <= c.Duration; s += 0.25) probeEpochs.Add(Start.AddSeconds(s));
        var sw = Stopwatch.StartNew();
        var laws = probeEpochs.Select(t => LawAt(solution, attitude, t)).ToArray();
        double perLawEvaluation = sw.Elapsed.TotalSeconds / probeEpochs.Count;
        for (int k = 0; k < probeEpochs.Count; k++)
        {
            var q = sc.Frame.GetStateOrientationToIcrf(probeEpochs[k]).Rotation;
            double a = Angle(q, laws[k]);
            if (a > worst) { worst = a; worstAt = (probeEpochs[k] - Start).TotalSeconds; }
            if (law == "Nadir") worstPointing = System.Math.Max(worstPointing, Pointing(sc, solution, q, probeEpochs[k]));
        }

        _output.WriteLine($"MEASURE #592 {c.Name} {law} {outputStep} s {integrator}: record {record.Length} entries, record vs law {worst:E2} rad at {worstAt} s" +
                          (law == "Nadir" ? $", front vs nadir {worstPointing:E2} rad ({worstPointing * IO.Astrodynamics.Constants.Rad2Deg:F3} deg)" : "") +
                          $"; propagation {propagationSeconds * 1e3:F0} ms, one law evaluation {perLawEvaluation * 1e6:F0} µs");

        // 2. Option A emulated: midpoint subdivision of each interval to tolerance τ, floor 1 ms; the extra samples on the
        // solution or on the stored states (the reads of GetEphemeris); the residual read against the law on the solution
        // every 0.25 s and at the quarter points of every final interval; the second of two identical passes timed (warm)
        foreach (var source in new[] { "solution", "stored" })
        foreach (var tau in new[] { 1e-4, 1e-5, 1e-6 })
        {
            Func<TimeSystem.Time, Quaternion> lawAt = source == "solution" ? t => LawAt(solution, attitude, t) : StoredLawAt;
            List<(TimeSystem.Time T, Quaternion Q)> samples = null;
            int evaluations = 0;
            double adaptiveSeconds = 0.0;
            for (int pass = 0; pass < 2; pass++)
            {
                samples = new List<(TimeSystem.Time T, Quaternion Q)> { (record[0].Epoch, record[0].Rotation) };
                evaluations = 0;
                void Split(TimeSystem.Time t0, Quaternion q0, TimeSystem.Time t1, Quaternion q1)
                {
                    double span = (t1 - t0).TotalSeconds;
                    var tm = t0.AddSeconds(span / 2.0);
                    var qm = lawAt(tm);
                    evaluations++;
                    if (span > 2e-3 && Angle(q0.Slerp(q1, 0.5), qm) > tau)
                    {
                        Split(t0, q0, tm, qm);
                        Split(tm, qm, t1, q1);
                    }
                    else
                    {
                        samples.Add((t1, q1));
                    }
                }

                sw.Restart();
                for (int i = 0; i + 1 < record.Length; i++) Split(record[i].Epoch, record[i].Rotation, record[i + 1].Epoch, record[i + 1].Rotation);
                adaptiveSeconds = sw.Elapsed.TotalSeconds;
            }

            double worstA = 0.0;
            int j = 0;
            for (int k = 0; k < probeEpochs.Count; k++)
            {
                var t = probeEpochs[k];
                while (j + 2 < samples.Count && samples[j + 1].T <= t) j++;
                double f = (t - samples[j].T).TotalSeconds / (samples[j + 1].T - samples[j].T).TotalSeconds;
                var q = samples[j].Q.Slerp(samples[j + 1].Q, System.Math.Clamp(f, 0.0, 1.0));
                worstA = System.Math.Max(worstA, Angle(q, laws[k]));
            }

            double worstFinal = 0.0;
            for (int m = 0; m + 1 < samples.Count; m++)
            {
                foreach (var f in new[] { 0.25, 0.5, 0.75 })
                {
                    var t = samples[m].T.AddSeconds((samples[m + 1].T - samples[m].T).TotalSeconds * f);
                    worstFinal = System.Math.Max(worstFinal, Angle(samples[m].Q.Slerp(samples[m + 1].Q, f), LawAt(solution, attitude, t)));
                }
            }

            _output.WriteLine($"MEASURE #592   adaptive {source} τ={tau:E0}: {samples.Count} samples ({(double)samples.Count / record.Length:F2} x the record), " +
                              $"{evaluations} law evaluations, {adaptiveSeconds * 1e3:F1} ms warm ({adaptiveSeconds / evaluations * 1e6:F1} µs each), " +
                              $"residual every 0.25 s {worstA:E2} rad, at the quarter points of the final intervals {worstFinal:E2} rad");
        }
    }

    /// <summary>
    /// The cost of one state of the solution (RK7(8)'s shortened step, the forces evaluated) under a heavy force model,
    /// against the stored states (the 8-point Lagrange of the outputs, the reads of <c>GetEphemeris</c>), and the angle
    /// between the radius directions of the two.
    /// </summary>
    [Theory]
    [InlineData(false, 60.0)]
    [InlineData(true, 60.0)]
    [InlineData(false, 300.0)]
    [InlineData(false, 600.0)]
    [InlineData(false, 1800.0)]
    public void StateSource_CostAndAgreement(bool heavy, double outputStep)
    {
        var earth = PlanetsAndMoons.EarthBody;
        var d = IO.Astrodynamics.Constants.Deg2Rad;
        var orbit = new KeplerianElements(Iss.A, Iss.E, Iss.I * d, Iss.Raan * d, Iss.ArgP * d, Iss.M * d, earth, Start, Frames.Frame.ICRF);
        var sc = new Spacecraft(-5900 - (heavy ? 1 : 0) - (int)outputStep / 60 * 2, "PROBE592S" + (heavy ? "H" : "L") + (int)outputStep, 1000.0, orbit);
        sc.SetManeuvers(new NadirAttitude(Start, TimeSpan.Zero, earth));
        var options = heavy
            ? new PropagationOptions { OutputStep = TimeSpan.FromSeconds(outputStep), Geopotential = GeopotentialModelParameters.Egm2008(10), AtmosphericDrag = true, SolarRadiationPressure = true, ThirdBodies = [PlanetsAndMoons.MoonBody, Stars.SunBody] }
            : new PropagationOptions { OutputStep = TimeSpan.FromSeconds(outputStep) };
        var window = new Window(Start, Start.AddSeconds(Iss.Duration));
        sc.Propagate(window, options); // JIT
        var sw = Stopwatch.StartNew();
        var solution = sc.Propagate(window, options);
        double propagation = sw.Elapsed.TotalSeconds;
        var epochs = Enumerable.Range(0, 2000).Select(k => Start.AddSeconds(0.5 + k * (Iss.Duration - 1.0) / 1999.0)).ToArray();
        StateVector[] fromSolution = null, fromStored = null;
        double perSolution = 0.0, perStored = 0.0;
        for (int pass = 0; pass < 2; pass++)
        {
            sw.Restart();
            fromSolution = epochs.Select(t => solution.GetStateVector(t)).ToArray();
            perSolution = sw.Elapsed.TotalSeconds / epochs.Length;
            sw.Restart();
            fromStored = epochs.Select(t => sc.GetEphemeris(t, earth, Frames.Frame.ICRF, Aberration.None)).ToArray();
            perStored = sw.Elapsed.TotalSeconds / epochs.Length;
        }

        double inner = 0.0, ends = 0.0, innerV = 0.0, endsV = 0.0;
        for (int k = 0; k < epochs.Length; k++)
        {
            double dr = (fromSolution[k].Position - fromStored[k].Position).Magnitude();
            double dv = (fromSolution[k].Velocity - fromStored[k].Velocity).Magnitude();
            double s = (epochs[k] - Start).TotalSeconds;
            bool end = s < outputStep || s > Iss.Duration - outputStep;
            if (end) { ends = System.Math.Max(ends, dr); endsV = System.Math.Max(endsV, dv); }
            else { inner = System.Math.Max(inner, dr); innerV = System.Math.Max(innerV, dv); }
        }

        double r = orbit.ToStateVector().Position.Magnitude();
        _output.WriteLine($"MEASURE #592 state source ({(heavy ? "EGM2008 10x10, drag, SRP, Moon, Sun" : "point mass")}, outputs {outputStep} s): propagation {propagation * 1e3:F1} ms (warm), " +
                          $"solution {perSolution * 1e6:F1} µs/state, stored states {perStored * 1e6:F1} µs/state (warm); stored - solution inside {inner:E2} m ({inner / r:E1} rad), {innerV:E2} m/s; " +
                          $"in the first and last output step {ends:E2} m ({ends / r:E1} rad), {endsV:E2} m/s");
    }

    /// <summary>The issue's case through SPICE: the CK the library writes carries the residual of the record.</summary>
    [Fact]
    public void IssueCase_TheCkCarriesTheResidual()
    {
        var (sc, solution, attitude, _) = Run(-5919, Issue, "Nadir", 60.0);
        var directory = new DirectoryInfo(Path.Combine("Data", "User", "Probe592"));
        if (directory.Exists) directory.Delete(true);
        using var kernels = sc.WriteKernels(directory);
        var t = Start.AddSeconds(450.0);
        var ck = SpiceApi.Instance.TransformFrame(t, new Frames.Frame(sc.Frame.Name), Frames.Frame.ICRF).Rotation;
        var managed = sc.Frame.GetStateOrientationToIcrf(t).Rotation;
        double ckPointing = Pointing(sc, solution, ck, t), managedPointing = Pointing(sc, solution, managed, t);
        double ckAgainstLaw = Angle(ck, LawAt(solution, attitude, t));
        _output.WriteLine($"MEASURE #592 issue case at 450 s: CK front vs nadir {ckPointing * IO.Astrodynamics.Constants.Rad2Deg:F4} deg, " +
                          $"record {managedPointing * IO.Astrodynamics.Constants.Rad2Deg:F4} deg, CK vs record {Angle(ck, managed):E2} rad, CK vs law {ckAgainstLaw:E2} rad");
        Assert.True(ckPointing > 1.0 * IO.Astrodynamics.Constants.Deg2Rad);
    }
}
