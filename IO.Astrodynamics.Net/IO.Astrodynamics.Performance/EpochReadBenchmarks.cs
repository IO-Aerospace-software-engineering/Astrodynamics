// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using BenchmarkDotNet.Attributes;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The read of one epoch by identifiers, <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/>, 1000
/// epochs one minute apart, one call each (#975): the Earth from the Moon and the Moon from the Earth, in ICRF without
/// correction and in TIRS with LT.
/// </summary>
/// <remarks>
/// Each call builds its observer from its identifier (<c>CelestialItem.Create</c>: its information, GM, radii, frame, orbit
/// about its barycentre and sphere of influence), and in TIRS with LT, observer not the frame's centre, the read of the
/// centre from the solar system barycentre builds that barycentre too; the window read of
/// <see cref="ManagedFrameReadBenchmarks"/> builds its observer once.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
public class EpochReadBenchmarks
{
    private const int Epochs = 1000;
    private static readonly Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.TDB);

    /// <summary>The frame of the read: ICRF, read by SPICE as it is, or TIRS, read in J2000 and rotated.</summary>
    [Params("ICRF", "TIRS")]
    public string FrameName { get; set; } = "ICRF";

    private Frame _frame = Frame.ICRF;
    private Aberration _aberration;
    private Time[] _epochs = [];

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _frame = FrameName == "TIRS" ? Frame.TIRS : Frame.ICRF;
        _aberration = FrameName == "TIRS" ? Aberration.LT : Aberration.None;
        _epochs = new Time[Epochs];
        for (int i = 0; i < Epochs; i++)
        {
            _epochs[i] = Start.AddSeconds(60.0 * i);
        }
    }

    /// <summary>The Earth from the Moon, 1000 reads of one epoch: the observer is not the centre of TIRS.</summary>
    [Benchmark(Description = "Earth from the Moon, 1000 reads of one epoch")]
    public double EarthFromTheMoon() => Read(301, 399);

    /// <summary>The Moon from the Earth, 1000 reads of one epoch: the observer is the centre of TIRS.</summary>
    [Benchmark(Description = "Moon from the Earth, 1000 reads of one epoch")]
    public double MoonFromTheEarth() => Read(399, 301);

    private double Read(int observerId, int targetId)
    {
        double sum = 0.0;
        foreach (var epoch in _epochs)
        {
            sum += SpiceApi.Instance.ReadEphemeris(epoch, observerId, targetId, _frame, _aberration).Position.X;
        }

        return sum;
    }
}
