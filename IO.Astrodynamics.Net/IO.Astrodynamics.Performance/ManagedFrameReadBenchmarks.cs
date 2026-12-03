// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The window read of <see cref="SpiceApi.ReadEphemeris(Window, int, int, Frame, Aberration, TimeSpan)"/> in a frame only
/// the library holds, against the same read in ICRF (#761): the Moon from the Earth over 1000 epochs, one minute apart.
/// </summary>
/// <remarks>
/// SPICE reads every state of the window in one native call, in J2000. In ICRF that is the whole read. In TIRS each state
/// is then rotated by the library's IAU 2006/2000B chain (<see cref="Frame.TIRS"/>), and with a light-time correction at
/// the epoch of the frame's centre, the Earth, seen from the observer (#739, as <c>spkezr_c</c> rotates a non-inertial
/// frame): for each epoch the observer and the centre are read from the solar system barycentre and the centre's light
/// time is iterated, each read a SPICE call under the shared lock. Here the observer is the Earth, the centre of TIRS, so
/// that rotation is at the epoch, without those reads, as <c>spkezr_c</c> does: the Earth from the Moon (observer 301,
/// target 399) takes them.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
public class ManagedFrameReadBenchmarks
{
    private const int Epochs = 1000;
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(1.0);
    private static readonly Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(Step.TotalSeconds * (Epochs - 1)));

    /// <summary>The frame of the read: ICRF, read by SPICE as it is, or TIRS, read in J2000 and rotated.</summary>
    [Params("ICRF", "TIRS")]
    public string FrameName { get; set; } = "ICRF";

    /// <summary>The correction of the read.</summary>
    [Params(Aberration.None, Aberration.LT)]
    public Aberration Aberration { get; set; }

    private Frame _frame = Frame.ICRF;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        _frame = FrameName == "TIRS" ? Frame.TIRS : Frame.ICRF;
        int count = SpiceApi.Instance.ReadEphemeris(Window, 301, 399, _frame, Aberration, Step).Count();
        if (count != Epochs)
        {
            throw new InvalidOperationException($"{count} epochs read, {Epochs} expected.");
        }
    }

    /// <summary>The Earth from the Moon, 1000 epochs one minute apart: the observer is not the centre of TIRS.</summary>
    [Benchmark(Description = "Earth from the Moon, 1000 epochs")]
    public int EarthFromTheMoon() => SpiceApi.Instance.ReadEphemeris(Window, 301, 399, _frame, Aberration, Step).Count();

    /// <summary>The Moon from the Earth, 1000 epochs one minute apart: the observer is the centre of TIRS.</summary>
    [Benchmark(Description = "Moon from the Earth, 1000 epochs")]
    public int MoonFromTheEarth() => SpiceApi.Instance.ReadEphemeris(Window, 399, 301, _frame, Aberration, Step).Count();
}
