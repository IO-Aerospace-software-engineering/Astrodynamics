// What an OPM gives in IO.Astrodynamics 13.0.0 when its covariance is in RTN and its state in an inertial frame, and what
// the epoch of a TEME changes. Arguments: the directory of the kernels, the OPM.
using IO.Astrodynamics;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

SpiceApi.Instance.LoadKernels(new DirectoryInfo(args[0]));
var opm = Opm.Load(args[1]);
var state = opm.ToStateVector();
var given = opm.Data.Covariance.ToMatrixWithUnitConversion();
Console.WriteLine($"REF_FRAME {opm.Metadata.ReferenceFrame}, COV_REF_FRAME {opm.Data.Covariance.ReferenceFrame}. Standard deviations in R T N (m), then R T N (m/s):");
Print("in the message", given);
Print("Opm.ToStateVector(), turned to RTN", state.RotateCovarianceToRtn(state.Covariance!.Value));

var turned = new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, state.RotateCovarianceFromRtn(given));
var window = new Window(state.Epoch, TimeSpan.FromDays(1));
After("Opm.ToSpacecraft(), after 1 day", opm.ToSpacecraft(-1001));
After("the covariance turned first, after 1 day", new Spacecraft(-1002, "TURNED", 500, turned));

// The same terms read as RSW_ROTATING, turned by hand: a velocity error u on the turning axes is u + w x p in inertial space
double rate = state.Position.Cross(state.Velocity).Magnitude() / Math.Pow(state.Position.Magnitude(), 2);
var toInertial = Matrix.Create(6, 6, (i, j) => i == j ? 1 : (i, j) == (3, 1) ? -rate : (i, j) == (4, 0) ? rate : 0);
var rotating = state.RotateCovarianceFromRtn(toInertial * given * toInertial.Transpose());
After("read as RSW_ROTATING, after 1 day", new Spacecraft(-1003, "ROTATING", 500,
    new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, rotating)));

Console.WriteLine();
Console.WriteLine("TEME of 2026-12-23T12:00:00 UTC against the TEME of another REF_FRAME_EPOCH, largest shift of a position at 6800 km:");
var ofDate = Frame.TEME.GetStateOrientationToIcrf(Time.Parse("2026-12-23T12:00:00Z")).Rotation;
foreach (var epoch in new[] { "2026-12-16T12:00:00Z", "2025-12-23T12:00:00Z", "2000-01-01T12:00:00Z" })
{
    var other = Frame.TEME.GetStateOrientationToIcrf(Time.Parse(epoch)).Rotation;
    var shift = new[] { new Vector3(6.8e6, 0, 0), new Vector3(0, 6.8e6, 0), new Vector3(0, 0, 6.8e6) }.Max(p => (p.Rotate(ofDate) - p.Rotate(other)).Magnitude());
    Console.WriteLine($"  {epoch}  {shift:F0} m");
}

void After(string what, Spacecraft spacecraft)
{
    var solution = spacecraft.Propagate(window, new PropagationOptions());
    Print(what, solution.GetStateVector(window.EndDate).RotateCovarianceToRtn(solution.GetCovariance(window.EndDate)));
}

static void Print(string what, Matrix rtn) =>
    Console.WriteLine($"  {what,-42} {string.Join(" ", Enumerable.Range(0, 6).Select(i => Math.Sqrt(rtn[i, i]).ToString(i < 3 ? "F1" : "F4").PadLeft(10)))}");
