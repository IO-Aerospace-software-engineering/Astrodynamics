// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A covariance of an OEM (CCSDS 502.0-B-3, 5.2.5): its date and its matrix, in the units of the message (km², km²/s, km²/s²).
/// </summary>
public sealed class OemCovariance
{
    /// <summary>Initializes a covariance.</summary>
    /// <param name="epoch">Its date, the clock reading in the <c>TIME_SYSTEM</c> of the block.</param>
    /// <param name="matrix">Its matrix; its <see cref="CovarianceMatrix.ReferenceFrame"/> is <c>COV_REF_FRAME</c>, null for the
    /// <c>REF_FRAME</c> of the block.</param>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    public OemCovariance(DateTime epoch, CovarianceMatrix matrix) : this(CcsdsDate.FromReading(epoch), matrix)
    {
    }

    internal OemCovariance(CcsdsDate epoch, CovarianceMatrix matrix)
    {
        EpochDate = epoch;
        Matrix = matrix ?? throw new ArgumentNullException(nameof(matrix));
    }

    /// <summary>The date, the clock reading in the <c>TIME_SYSTEM</c> of the block; inside a leap second, the second before.</summary>
    public DateTime Epoch => EpochDate.Reading;

    /// <summary>The date with its instant inside a leap second.</summary>
    internal CcsdsDate EpochDate { get; }

    /// <summary>
    /// The matrix as the message gives it. Its frame is <see cref="CovarianceMatrix.ReferenceFrame"/>, or the <c>REF_FRAME</c> of
    /// the block when it is null; <see cref="CovarianceMatrix.ToStateCovariance"/> turns it into the frame of a state.
    /// </summary>
    public CovarianceMatrix Matrix { get; }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"OemCovariance[Epoch={Epoch:O}, {Matrix}]");
}
