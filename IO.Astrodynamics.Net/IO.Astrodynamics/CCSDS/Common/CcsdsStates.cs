// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The state of a message, an OPM or a line of an OEM, in a frame of the library, with its covariance in the frame of the state.
/// </summary>
internal static class CcsdsStates
{
    /// <summary>
    /// Turns a state read in the frame its message names: a state in TEME of another date than its own and a state in EME2000
    /// go to the ICRF, their covariance with them, any other stays in its frame.
    /// </summary>
    /// <param name="state">The state in the frame of the message (<see cref="CcsdsFrameNames.ToFrame(CcsdsReferenceFrame?, string)"/>),
    /// without a covariance.</param>
    /// <param name="referenceFrame">The frame the message names.</param>
    /// <param name="frameEpoch">Its <c>REF_FRAME_EPOCH</c>, or null.</param>
    /// <param name="covariance">The covariance of the state, or null.</param>
    internal static StateVector InLibraryFrame(StateVector state, CcsdsReferenceFrame? referenceFrame, Time? frameEpoch, CovarianceMatrix? covariance)
    {
        if (referenceFrame == CcsdsReferenceFrame.TEME && frameEpoch is { } date && date != state.Epoch)
        {
            return FromTemeOfDate(state, date, covariance);
        }

        if (covariance is not null)
        {
            state = new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, covariance.ToStateCovariance(state));
        }

        // No state of the library is in EME2000: turned to the ICRF, its covariance with it (choice E of the design of #1097)
        return state.Frame is Eme2000Frame ? state.ToFrame(Frame.ICRF) : state;
    }

    // A state on the TEME axes of another date than its epoch, in ICRF: the rotation of the TEME at that date, constant, since
    // the TEME is quasi-inertial (TemeFrame). A covariance on the axes of the state turns with it.
    private static StateVector FromTemeOfDate(StateVector state, Time frameEpoch, CovarianceMatrix? covariance)
    {
        bool onAxesOfState = covariance != null &&
                             (string.IsNullOrWhiteSpace(covariance.ReferenceFrame) || CcsdsFrameNames.ToFrame(covariance.ReferenceFrame) == state.Frame);
        var turned = new StateVector(state.Position, state.Velocity, state.Observer, frameEpoch, state.Frame,
            onAxesOfState ? covariance!.ToMatrixWithUnitConversion() : null).ToFrame(Frame.ICRF);
        var inIcrf = new StateVector(turned.Position, turned.Velocity, state.Observer, state.Epoch, Frame.ICRF, turned.Covariance);
        return covariance is null || onAxesOfState
            ? inIcrf
            : new StateVector(turned.Position, turned.Velocity, state.Observer, state.Epoch, Frame.ICRF, covariance.ToStateCovariance(inIcrf));
    }
}
