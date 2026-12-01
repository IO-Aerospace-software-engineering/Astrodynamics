// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The job of a benchmark that runs one propagation or one analysis per iteration, measured once tiered compilation has
/// reached its last tier.
/// </summary>
/// <remarks>
/// <para>
/// A method that such a benchmark calls once per iteration (the integration loop, the search of the conjunction
/// analysis) is promoted to tier 1 at its 30th call (<c>DOTNET_TC_CallCountThreshold</c>). With the default call-counting
/// delay (<c>DOTNET_TC_CallCountingDelayMs</c>, 100 ms, extended while new tier-0 code keeps being compiled), the
/// counting starts at an iteration that varies from one process to the next: measured on 2026-12-01 (AMD Ryzen 7 5800X,
/// Fedora 45, .NET 10.0.15), the Velocity-Verlet benchmark at a 2 s step stayed within 5 % of its steady level from
/// iteration 35 to 96 on, over eight launches, and one more launch was still 25 % above it after 70 iterations, so no
/// warm-up count is enough.
/// </para>
/// <para>
/// With the delay at 0, the counting starts at the first call and the promotion falls at the same iterations of a
/// benchmark in every launch: 31 and 32 for most of them, 36 and 37 at the latest (the Velocity-Verlet benchmark at a
/// 2 s step, nine launches). Every series is within 5 % of its steady level from iteration 42 on, isolated outliers
/// aside (the Velocity-Verlet benchmark at a 2 s step stayed up to 7 % above it for four iterations after its promotion
/// in one launch), so 41 warm-ups are the measured minimum, and <see cref="WarmupCount"/> keeps 4 more.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SteadyStateJobAttribute : JobConfigBaseAttribute
{
    /// <summary>The warm-up iterations of every launch: the 41 measured to reach the steady state, and 4 more.</summary>
    public const int WarmupCount = 45;

    /// <summary>Creates the job.</summary>
    /// <param name="strategy">The run strategy.</param>
    /// <param name="launchCount">The processes launched for each case.</param>
    /// <param name="iterationCount">The measured iterations of each launch.</param>
    public SteadyStateJobAttribute(RunStrategy strategy, int launchCount, int iterationCount)
        : base(Job.Default
            .WithStrategy(strategy)
            .WithLaunchCount(launchCount)
            .WithWarmupCount(WarmupCount)
            .WithIterationCount(iterationCount)
            .WithEnvironmentVariables(new EnvironmentVariable("DOTNET_TC_CallCountingDelayMs", "0"))
            .WithId("SteadyState"))
    {
    }
}
