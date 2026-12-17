using BenchmarkDotNet.Running;
using IersRotationCost;

// Measurements for the design of #993; see README.md.
//   dotnet run -c Release -- agreement [sofa_reference.csv]   the copies checked to the bit, then the agreement tables
//   dotnet run -c Release -- interpolation                     the error of interpolating X, Y, s (and dpsi, deps)
//   dotnet run -c Release -- bench [BenchmarkDotNet options]    the costs
string mode = args.Length > 0 ? args[0] : "agreement";
switch (mode)
{
    case "agreement":
    {
        var rows = SofaRow.Load(args.Length > 1 ? args[1] : "sofa_reference.csv");
        Agreement.Check(rows);
        Agreement.Run(rows);
        break;
    }
    case "interpolation":
        Interpolation.Run();
        break;
    case "bench":
        BenchmarkSwitcher.FromAssembly(typeof(Routes).Assembly).Run(args[1..]);
        break;
    default:
        Console.Error.WriteLine("modes: agreement [csv] | interpolation | bench [options]");
        return 1;
}
return 0;
