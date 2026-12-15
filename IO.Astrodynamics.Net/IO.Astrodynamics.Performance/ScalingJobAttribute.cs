// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The job of the scaling benchmarks (<see cref="ScalingBenchmarkBase"/>): a short run that shows how a fixed load of
/// requests scales with the threads that share it.
/// </summary>
/// <remarks>
/// An invocation runs 16 or 64 requests, so the methods a request calls reach their 30th call, and tier 1, within the
/// first warm-up iterations (<c>DOTNET_TC_CallCountingDelayMs</c> at 0, as <see cref="SteadyStateJobAttribute"/>), and
/// every worker has run two requests in the global setup. Five warm-ups and five measured iterations of one launch keep
/// the scaling classes within a few minutes. The collector is the server GC, that of a hosted service (ASP.NET Core),
/// which serves its requests on many threads.
/// </remarks>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ScalingJobAttribute : JobConfigBaseAttribute
{
    /// <summary>The warm-up iterations of the launch.</summary>
    public const int WarmupCount = 5;

    /// <summary>The measured iterations of the launch.</summary>
    public const int IterationCount = 5;

    /// <summary>Creates the job.</summary>
    public ScalingJobAttribute()
        : base(Job.Default
            .WithStrategy(RunStrategy.Monitoring)
            .WithLaunchCount(1)
            .WithWarmupCount(WarmupCount)
            .WithIterationCount(IterationCount)
            .WithGcServer(true)
            .WithEnvironmentVariables(new EnvironmentVariable("DOTNET_TC_CallCountingDelayMs", "0"))
            .WithId("Scaling"))
    {
    }
}
