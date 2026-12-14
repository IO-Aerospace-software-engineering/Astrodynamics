using System.Diagnostics;
using IO.Astrodynamics.Performance;

// Usage: Probe <class> <case|scenario> <mode> <reads> <warmup> <rounds>
var cls = args[0];
int warm = int.Parse(args[4]), rounds = int.Parse(args[5]);
Action setup, iter; Func<object> run;
if (cls == "cov")
{
    var b = new CovariancePropagationBenchmarks { Case = args[1], Mode = Enum.Parse<VariationalMode>(args[2]),
        Reads = Enum.Parse<CovariancePropagationBenchmarks.ReadLoad>(args[3]) };
    setup = b.GlobalSetup; iter = b.IterationSetup; run = b.Propagate;
}
else
{
    var b = new RK78Benchmarks { Reads = Enum.Parse<RK78Benchmarks.ReadLoad>(args[3]) };
    setup = b.GlobalSetup; iter = b.IterationSetup;
    var m = typeof(RK78Benchmarks).GetMethod(args[1])!;
    run = () => m.Invoke(b, null)!;
}
setup();
var times = new List<double>(); var allocs = new List<long>();
for (int i = 0; i < warm + rounds; i++)
{
    iter();
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long a0 = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    var r = run();
    sw.Stop();
    long a1 = GC.GetAllocatedBytesForCurrentThread();
    GC.KeepAlive(r);
    if (i >= warm) { times.Add(sw.Elapsed.TotalMilliseconds); allocs.Add(a1 - a0); }
}
times.Sort(); allocs.Sort();
Console.WriteLine($"{string.Join(' ', args[..4])} median {times[times.Count/2]:F3} ms  min {times[0]:F3}  alloc {allocs[allocs.Count/2]/1024.0:F2} KB (min {allocs[0]/1024.0:F2})");
