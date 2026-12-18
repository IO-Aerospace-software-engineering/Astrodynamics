// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Text.Json;
using Xunit;

namespace IO.Astrodynamics.Tests.Surface;

/// <summary>
/// The kernel and the CSPICE <c>subpnt_c</c> values of <c>tools/subpoint_reference</c> (#996): <c>subpoint.bsp</c>, the
/// trajectories of five spacecraft about the Earth, loaded once for the classes of <see cref="SubPointReferenceCollection"/>
/// and unloaded after the last.
/// </summary>
public sealed class SubPointReferenceKernels : IDisposable
{
    internal static readonly FileInfo Kernel = new(Path.Combine("Data", "SubPointReference", "subpoint.bsp"));

    public SubPointReferenceKernels()
    {
        TestKernels.EnsureSolarSystem();
        SpiceApi.Instance.LoadKernels(Kernel);
        Root = JsonDocument.Parse(File.ReadAllText(Path.Combine("Data", "SubPointReference", "subpoint_reference.json"))).RootElement;
    }

    internal JsonElement Root { get; }

    public void Dispose()
    {
        SpiceApi.Instance.UnloadKernels(Kernel);
    }
}

/// <summary>
/// The classes that read <c>subpoint.bsp</c> (<see cref="SubPointReferenceKernels"/>): one load for them all, never two of
/// them at once, since one class's unload would pull the kernel from under the other (the sub-observer points, #996; the
/// centre-intercept rule of the light-time helper, #999).
/// </summary>
[CollectionDefinition(nameof(SubPointReferenceCollection))]
public sealed class SubPointReferenceCollection : ICollectionFixture<SubPointReferenceKernels>
{
}
