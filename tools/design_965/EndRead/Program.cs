using System.Reflection;
using IO.Astrodynamics.Performance;
using IO.Astrodynamics.Propagator;
var b = new RK78Benchmarks { Reads = RK78Benchmarks.ReadLoad.None };
b.GlobalSetup(); b.IterationSetup();
foreach (var f in new[]{"_leoPropagator","_geoPropagator","_leoDragSrpPropagator"}) {
var p = (CentralBodyPropagator)typeof(RK78Benchmarks).GetField(f, BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(b)!;
var sol = p.Propagate();
var seg = sol.Segments[^1];
var cnt = typeof(PropagationSegment).GetProperty("ExtendedStepCount", BindingFlags.NonPublic|BindingFlags.Instance)!;
var segAt = typeof(PropagationSolution).GetMethod("SegmentAt", BindingFlags.NonPublic|BindingFlags.Instance)!;
var a = new object[]{ p.Window.EndDate, 0.0 }; segAt.Invoke(sol, a);
Console.WriteLine($"{f}: window {p.Window}, segments {sol.Segments.Count}, duration {seg.DurationSeconds:R}, t(end) {(double)a[1]:R}, last step end {seg.Steps[^1].CumulativeTime + seg.Steps[^1].StepSizeSeconds:R}");
var sv = sol.GetStateVector(p.Window.EndDate);
var st = seg.Steps[^1];
Console.WriteLine($"  extended after end read: {cnt.GetValue(seg)}; |read - stored end| = {(sv.Position - st.EndPosition).Magnitude():E3} m, {(sv.Velocity - st.EndVelocity).Magnitude():E3} m/s; end scale {p.Window.EndDate.Scale}");
sol.GetStateVector(p.Window.StartDate);
}
