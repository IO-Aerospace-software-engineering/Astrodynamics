// Design probe of #961, removed before the merge.
// Usage: IO_ASTRODYNAMICS_DENSE=off|lazy|eager dotnet run -c Release -- <command>
//   accuracy [substeps]   the error of D and S against R on the cases of M2 of #957
//   bits                  the end state and the step count of each case, to compare the modes bit for bit
//   cost                  the cost of a read, of an extension, of a propagation, the memory per step
//   bench                 the benchmarks of the issue, median of 5 after 2 warm-ups

using System;
using System.IO;
using IO.Astrodynamics;

namespace Design961;

internal static class Program
{
    private static int Main(string[] args)
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        Console.WriteLine($"mode {IO.Astrodynamics.Propagator.Integrators.RK78ContinuousExtension.Mode}");
        switch (args.Length > 0 ? args[0] : "accuracy")
        {
            case "accuracy":
                int substeps = args.Length > 1 ? int.Parse(args[1]) : 32;
                string only = args.Length > 2 ? args[2] : null;
                foreach (var tolerance in new[] { 1e-9, 1e-11 })
                foreach (var name in only != null ? new[] { only } : Cases.Names)
                {
                    Accuracy.Run(name, tolerance, substeps);
                    if (name.EndsWith("fixed")) return 0;
                }

                break;
            case "bits":
                Cost.Bits();
                break;
            case "cost":
                Cost.Run();
                break;
            case "compare":
                Compare.Run();
                break;
            case "compare-benchmarks":
                Compare.Benchmarks();
                break;
            case "compare-conjunction":
                Compare.Conjunction();
                break;
            case "bench":
                Bench.Run(args.Length > 1 ? args[1] : null);
                break;
        }

        return 0;
    }
}
