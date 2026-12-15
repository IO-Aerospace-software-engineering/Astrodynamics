// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Runtime.InteropServices;

namespace IO.Astrodynamics.DTO;

/// <summary>
/// The blittable layout of <see cref="StateVector"/>, the native <c>StateVectorDTO</c>, for the calls through a function
/// pointer of a read replica of CSPICE (#966): the same fields in the same order, the frame name as 32 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct StateVectorData
{
    public double Epoch;
    public Vector3D Position;
    public Vector3D Velocity;
    public int CenterOfMotionId;
    public fixed byte Frame[32];
}
