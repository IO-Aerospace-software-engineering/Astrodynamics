// TEMPORARY (#941 diagnosis, approved by S. Guillet, 2026-12-08): the CSPICE reads of Diag941Probe, removed before the
// merge.
using System.Collections.Generic;
using System.Text;

namespace IO.Astrodynamics.Tests.Body;

internal static partial class CspiceDirect
{
    /// <summary>TEMPORARY (#941): the files KEEPER holds, their types and handles.</summary>
    internal static List<(string File, string Type, int Handle)> ProbeKeeper() => LoadedKernels();

    /// <summary>TEMPORARY (#941): the state of a target from the Earth in J2000 at 1e8 s past J2000, or SPICE's error.</summary>
    internal static (double[] State, string Error) ProbeSpkezr(string target)
    {
        lock (SpiceApi.SyncRoot)
        {
            var state = new double[6];
            spkezr_c(target, 1e8, "J2000", "NONE", "399", state, out _);
            return (state, ProbeTakeError());
        }
    }

    /// <summary>TEMPORARY (#941): begins a forward search of a DAF handle and reads its first summary record (dafbfs_,
    /// daffna_), SPICE's error or null.</summary>
    internal static string ProbeFirstSummary(int handle)
    {
        lock (SpiceApi.SyncRoot)
        {
            dafbfs_(ref handle);
            var error = ProbeTakeError();
            if (error != null) return error;
            daffna_(out _);
            return ProbeTakeError();
        }
    }

    private static string ProbeTakeError()
    {
        if (failed_c() == 0) return null;
        var shortMessage = new StringBuilder(64);
        getmsg_c("SHORT", shortMessage.Capacity, shortMessage);
        var message = new StringBuilder(1841);
        getmsg_c("LONG", message.Capacity, message);
        reset_c();
        return $"{shortMessage} {message}";
    }
}
