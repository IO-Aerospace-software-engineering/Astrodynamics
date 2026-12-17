// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using Xunit;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The tests that set the Earth orientation parameters of the process (#994): the setting is process-wide, so they run
/// alone, no other test of the process running beside them, and each clears it before it ends (<see cref="EarthOrientation"/>).
/// </summary>
[CollectionDefinition(nameof(EarthOrientationCollection), DisableParallelization = true)]
public class EarthOrientationCollection;

/// <summary>
/// The Earth orientation parameters of a test of <see cref="EarthOrientationCollection"/>: the frozen IERS excerpts of
/// <c>Data/Eop</c> (never a download, contract 3.3 as amended by S. Guillet, 2026-12-17), and a scope that sets the
/// process setting and clears it when disposed.
/// </summary>
internal static class EarthOrientation
{
    /// <summary><c>finals2000A.all</c>, 2025-01-01 to the end of its predictions (2027-12-10), downloaded 2026-12-04.</summary>
    internal static readonly Lazy<IersEarthOrientationParameters> From2025 =
        new(() => IersEarthOrientationParameters.Load("Data/Eop/finals2000A_2025-01_end.all"));

    /// <summary><c>finals2000A.all</c>, 2016-12-01 to 2017-01-31, the leap second of 2016-12-31.</summary>
    internal static readonly Lazy<IersEarthOrientationParameters> Around2017 =
        new(() => IersEarthOrientationParameters.Load("Data/Eop/finals2000A_2016-12_2017-01.all"));

    /// <summary>Sets <paramref name="parameters"/> as the Earth orientation parameters of the process until disposed.</summary>
    internal static IDisposable Set(IEarthOrientationParameters parameters)
    {
        Configuration.Instance.SetEarthOrientationParameters(parameters);
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose() => Configuration.Instance.SetEarthOrientationParameters(null);
    }
}
