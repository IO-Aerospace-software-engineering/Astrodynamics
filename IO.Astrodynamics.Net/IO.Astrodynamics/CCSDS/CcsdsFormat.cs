// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The two forms of a CCSDS message. A message is read in either without saying which; <see cref="CcsdsWriteOptions.Format"/>
/// chooses the one <c>Save</c> writes.
/// </summary>
public enum CcsdsFormat
{
    /// <summary>The NDM/XML form (CCSDS 505.0-B-3), of every message.</summary>
    Xml,

    /// <summary>The text form, <c>keyword = value</c> lines (KVN), of the CDM (CCSDS 508.0-B-1), the OPM and the
    /// OEM (CCSDS 502.0-B-3).</summary>
    Kvn
}
