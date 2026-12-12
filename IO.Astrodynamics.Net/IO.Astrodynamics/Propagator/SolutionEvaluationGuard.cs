// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The re-entrance guard of the evaluations of a propagated trajectory (#955, C8, decided by S. Guillet, 2026-12-11): an
/// evaluation that runs the forces of a propagation (the continuous extension of a step of its RK7(8) solution, its
/// variational values, a step of its dynamics beyond its ends) marks its thread, and so does every read inside a step of
/// an RK7(8) solution, its step extended or not (#961), so that a force that reads a solution throws whatever the reads
/// before it, and an evaluation that starts on a marked thread throws
/// <see cref="InvalidOperationException"/> naming both. A spacecraft reads its solution since #955, so a force that reads
/// its own spacecraft would recurse without end (a <see cref="StackOverflowException"/>, which ends the process), and two
/// spacecraft whose forces read each other would deadlock on the locks of their propagators.
/// </summary>
/// <remarks>
/// A run is not an evaluation and is not guarded: during its run a spacecraft has no solution (the re-arm), so a force
/// that reads it reads the two-body orbit of its initial orbit and takes no lock.
/// </remarks>
internal static class SolutionEvaluationGuard
{
    [ThreadStatic] private static string _evaluating;

    /// <summary>
    /// Marks the thread as evaluating the trajectory of <paramref name="owner"/> until the scope is disposed.
    /// </summary>
    /// <param name="owner">What the evaluation evaluates, for the message: the spacecraft of the propagation.</param>
    /// <exception cref="InvalidOperationException">The thread is evaluating a trajectory already.</exception>
    internal static Scope Enter(string owner)
    {
        var outer = _evaluating;
        if (outer != null)
        {
            throw new InvalidOperationException(
                $"The evaluation of the propagated trajectory of {outer} reached, through its forces, the evaluation of the " +
                $"propagated trajectory of {owner}: a force evaluated with a propagated spacecraft's solution must not read " +
                "a propagated spacecraft, which would recurse without end (its own) or deadlock (another's). Read the other " +
                "spacecraft before the propagation, or give the force a model of its own (an ephemeris of its own, a body).");
        }

        _evaluating = owner;
        return new Scope();
    }

    /// <summary>The scope of an evaluation, which unmarks the thread when disposed.</summary>
    internal readonly struct Scope : IDisposable
    {
        public void Dispose() => _evaluating = null;
    }
}
