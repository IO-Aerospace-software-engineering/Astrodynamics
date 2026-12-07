// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.DataProvider;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// #928: the native record of a Lagrange point that a loaded kernel names (<c>NAIF_BODY_NAME</c>, <c>NAIF_BODY_CODE</c>),
/// read by <see cref="SpiceApi.GetCelestialBodyInfo"/> and <see cref="SpiceDataProvider"/>, carries the centre and the
/// barycentre of motion of the identifier rules of every <see cref="CelestialItem"/> (<c>FindCenterOfMotionId</c>,
/// <c>FindBarycenterOfMotionId</c>), those of the <see cref="LagrangePoint"/> of <see cref="CelestialItem.Create"/> since
/// #914: L1 (391) and L2 (392) about the Earth barycentre, 3 and 3; L3 (393), L4 (394) and L5 (395) about the Sun, 10, and
/// the solar system barycentre, 0. Before the fix the native layer classed every point as a moon of the Earth, 399 and 3
/// (its <c>IsMoon</c> did not leave the points out, and its <c>IsLagrangePoint</c> left 395 out).
/// </summary>
/// <remarks>
/// <c>Data/SolarSystem</c> names no Lagrange point (checked first: the record of each throws, SPICE naming none), so the
/// test writes a text kernel of names of its own, which names the point and nothing else (<see cref="KernelShadowing"/>
/// finds only the code of a point whose SPK <c>Data/SolarSystem</c> holds, a code without a name), loads it and unloads
/// it in <c>finally</c>; its class runs alone
/// (<see cref="LagrangePointNamesCollection"/>), so that no class running in parallel reads the names of the points while
/// they are loaded.
/// </remarks>
[Collection(nameof(LagrangePointNamesCollection))]
public sealed class LagrangePointRecordTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lagrange-point-names-");

    public LagrangePointRecordTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose() => _root.Delete(true);

    /// <summary>Every point, with the centre and the barycentre of the identifier rules.</summary>
    public static TheoryData<int, int, int> Points => new()
    {
        { 391, 3, 3 },
        { 392, 3, 3 },
        { 393, 10, 0 },
        { 394, 10, 0 },
        { 395, 10, 0 }
    };

    private static string Name(int naifId) => $"IOA_928_L{naifId - 390}";

    // A text kernel that names the point
    private FileInfo WriteNames(int naifId)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, $"ioa_928_{naifId}.tk"));
        File.WriteAllText(file.FullName,
            $"KPL/FK\n\\begindata\n   NAIF_BODY_NAME += ( '{Name(naifId)}' )\n   NAIF_BODY_CODE += ( {naifId} )\n\\begintext\n");
        return file;
    }

    [Theory]
    [MemberData(nameof(Points))]
    public void RecordOfANamedPoint_GivesTheIdsOfTheIdentifierRules(int naifId, int centre, int barycentre)
    {
        // Arrange: SPICE names no point without the kernel, which names the point and nothing else: KernelShadowing finds only
        // the code of the point where Data/SolarSystem holds its SPK (L1, L2, L4, L5), since it counts the SPK targets among
        // the codes a name could shadow, and that code has no name to shadow
        IDataProvider provider = new SpiceDataProvider();
        Assert.Equal("naifId", Assert.Throws<ArgumentException>(() => SpiceApi.Instance.GetCelestialBodyInfo(naifId)).ParamName);
        var kernel = WriteNames(naifId);
        var conflicts = KernelShadowing.Find([kernel], KernelShadowing.SolarSystem);
        Assert.Equal(KernelShadowing.SolarSystem.SpkTargets.Contains(naifId) ? 1 : 0, conflicts.Count);
        Assert.All(conflicts, c => Assert.EndsWith($": names the body code {naifId}, a code of Data/SolarSystem", c));
        var point = Assert.IsType<LagrangePoint>(CelestialItem.Create(naifId));

        SpiceApi.Instance.LoadKernels(kernel);
        CelestialBodyInfo fromApi;
        CelestialBodyInfo fromProvider;
        try
        {
            // Act
            fromApi = SpiceApi.Instance.GetCelestialBodyInfo(naifId);
            fromProvider = provider.GetCelestialBodyInfo(naifId);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(kernel);
        }

        // Assert: the record of the name the kernel gives, about the centre and the barycentre of the identifier rules, those
        // of the LagrangePoint of CelestialItem.Create (#914)
        foreach (var info in new[] { fromApi, fromProvider })
        {
            Assert.Equal(naifId, info.NaifId);
            Assert.Equal(Name(naifId), info.Name);
            Assert.Equal(centre, info.CenterOfMotionId);
            Assert.Equal(barycentre, info.BarycenterOfMotionId);
            Assert.Equal(CelestialItem.FindCenterOfMotionId(point), info.CenterOfMotionId);
            Assert.Equal(CelestialItem.FindBarycenterOfMotionId(point), info.BarycenterOfMotionId);
            Assert.Equal(point.CenterOfMotionId, info.CenterOfMotionId);
            Assert.Equal(point.BarycenterOfMotionId, info.BarycenterOfMotionId);
        }

        // The names are gone with the kernel
        Assert.Throws<ArgumentException>(() => SpiceApi.Instance.GetCelestialBodyInfo(naifId));
    }
}

/// <summary>
/// The collection of <see cref="LagrangePointRecordTests"/>, run alone after the test classes that run in parallel: no
/// other class reads the names of the Lagrange points while its kernel names them (#928).
/// </summary>
[CollectionDefinition(nameof(LagrangePointNamesCollection), DisableParallelization = true)]
public class LagrangePointNamesCollection;
