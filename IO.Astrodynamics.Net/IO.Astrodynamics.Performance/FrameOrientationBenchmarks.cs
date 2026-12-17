// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Exporters;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The cost of one orientation of the frames of the IAU chain (#993): <c>GetStateOrientationToIcrf</c> at an epoch the frame
/// has not read before (a frame keeps the orientation of its last epoch only, #541), without Earth orientation parameters
/// (IAU 2006/2000B, as before #993) and with the IERS parameters of the frozen excerpt of the tests (the IERS conventional
/// rotation: IAU 2006/2000A, dX/dY, the sub-daily terms), and SPICE's ITRF93 (<c>sxform_c</c> of the binary PCK) beside them.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
public class FrameOrientationBenchmarks
{
    private const int Epochs = 1000;
    private static readonly Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.UTC);

    /// <summary>The frame read.</summary>
    [Params("CIRS", "CIRS eop", "TIRS", "TIRS eop", "ITRS NullEop", "ITRS eop", "ITRF93")]
    public string FrameName { get; set; } = "TIRS";

    private Frame _frame = Frame.TIRS;
    private Time[] _epochs = [];

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));
        var eop = IersEarthOrientationParameters.Load("Data/Eop/finals2000A_2025-01_end.all");
        _frame = FrameName switch
        {
            "CIRS" => Frame.CIRS,
            "CIRS eop" => new CirsFrame(eop),
            "TIRS" => Frame.TIRS,
            "TIRS eop" => new TirsFrame(eop),
            "ITRS NullEop" => new ItrsFrame(NullEop.Instance),
            "ITRS eop" => new ItrsFrame(eop),
            _ => Frame.ITRF93
        };
        _epochs = new Time[Epochs];
        for (int i = 0; i < Epochs; i++)
        {
            _epochs[i] = Start.AddSeconds(60.0 * i);
        }
    }

    /// <summary>1000 orientations one minute apart, each at an epoch the frame has not read before.</summary>
    [Benchmark(Description = "1000 orientations", OperationsPerInvoke = Epochs)]
    public double Orientations()
    {
        double sum = 0.0;
        foreach (var epoch in _epochs)
        {
            sum += _frame.GetStateOrientationToIcrf(epoch).Rotation.W;
        }

        return sum;
    }
}
