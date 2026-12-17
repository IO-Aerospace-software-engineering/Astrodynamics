// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Text.Json;
using IO.Astrodynamics.Body;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The CSPICE references of the sub-observer points (#996), written by <c>tools/subpoint_reference/subpoint_tests.c</c>:
/// <c>subpoint_reference.json</c> (<c>subpnt_c</c>, <c>nearpt_c</c>, <c>surfpt_c</c>) and the kernel of its orbits and
/// of a point fixed on the Earth (<c>subpoint.bsp</c>), loaded by the class fixture and unloaded at its end.
/// </summary>
public sealed class SubPointReference : IDisposable
{
    internal static readonly DirectoryInfo Path = new("Data/SubPointReference");

    public SubPointReference()
    {
        TestKernels.EnsureSolarSystem();
        TestKernels.EnsureLro();
        SpiceApi.Instance.LoadKernels(new FileInfo(System.IO.Path.Combine(Path.FullName, "subpoint.bsp")));
        Root = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(Path.FullName, "subpoint_reference.json"))).RootElement;
    }

    internal JsonElement Root { get; }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(new FileInfo(System.IO.Path.Combine(Path.FullName, "subpoint.bsp")));
    }
}
