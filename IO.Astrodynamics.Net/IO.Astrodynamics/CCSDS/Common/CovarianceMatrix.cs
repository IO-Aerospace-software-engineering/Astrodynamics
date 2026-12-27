// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Text;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Represents a 6x6 position-velocity covariance matrix used in CCSDS Navigation Data Messages.
/// </summary>
/// <remarks>
/// <para>
/// As defined in CCSDS 502.0-B-3 (ODM Blue Book).
/// The covariance matrix is stored in lower-triangular form with 21 unique elements.
/// </para>
/// <para>
/// Matrix layout (lower triangular):
/// <code>
///     X       Y       Z       X_DOT   Y_DOT   Z_DOT
/// X   CX_X
/// Y   CY_X    CY_Y
/// Z   CZ_X    CZ_Y    CZ_Z
/// X'  CXD_X   CXD_Y   CXD_Z   CXD_XD
/// Y'  CYD_X   CYD_Y   CYD_Z   CYD_XD  CYD_YD
/// Z'  CZD_X   CZD_Y   CZD_Z   CZD_XD  CZD_YD  CZD_ZD
/// </code>
/// </para>
/// <para>
/// Units:
/// - Position-position covariance: km²
/// - Position-velocity covariance: km²/s
/// - Velocity-velocity covariance: km²/s²
/// </para>
/// </remarks>
public class CovarianceMatrix
{
    // The factor of the conversion of km², km²/s and km²/s² to m², m²/s and m²/s²
    private const double SquareKilometersToSquareMeters = 1e6;

    /// <summary>
    /// The 21 terms in the order of the constructor: the name of its parameter and the ODM keyword of the term
    /// (CCSDS 502.0-B-3), which the OPM and OMM readers read and name in their parse exception (#729).
    /// </summary>
    internal static readonly (string Parameter, string Keyword)[] TermKeywords =
    {
        ("cxX", "CX_X"),
        ("cyX", "CY_X"), ("cyY", "CY_Y"),
        ("czX", "CZ_X"), ("czY", "CZ_Y"), ("czZ", "CZ_Z"),
        ("cxDotX", "CX_DOT_X"), ("cxDotY", "CX_DOT_Y"), ("cxDotZ", "CX_DOT_Z"), ("cxDotXDot", "CX_DOT_X_DOT"),
        ("cyDotX", "CY_DOT_X"), ("cyDotY", "CY_DOT_Y"), ("cyDotZ", "CY_DOT_Z"), ("cyDotXDot", "CY_DOT_X_DOT"),
        ("cyDotYDot", "CY_DOT_Y_DOT"),
        ("czDotX", "CZ_DOT_X"), ("czDotY", "CZ_DOT_Y"), ("czDotZ", "CZ_DOT_Z"), ("czDotXDot", "CZ_DOT_X_DOT"),
        ("czDotYDot", "CZ_DOT_Y_DOT"), ("czDotZDot", "CZ_DOT_Z_DOT")
    };

    /// <summary>
    /// Builds a covariance from its 21 terms in the order of <see cref="TermKeywords"/>.
    /// </summary>
    internal static CovarianceMatrix FromTerms(double[] t, string referenceFrame, IReadOnlyList<string> comments)
    {
        return new CovarianceMatrix(
            t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[9], t[10],
            t[11], t[12], t[13], t[14], t[15], t[16], t[17], t[18], t[19], t[20],
            referenceFrame, comments);
    }

    /// <summary>
    /// Gets the comments associated with the covariance matrix.
    /// </summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>
    /// Gets the reference frame for the covariance matrix.
    /// </summary>
    /// <remarks>
    /// Optional. Common values: "RTN" (Radial-Transverse-Normal), "TNW", "RSW_ROTATING", "ICRF". "J2000" is EME2000, not
    /// the ICRF (<see cref="ToStateCovariance"/>).
    /// If not specified, the covariance is in the same frame as the state.
    /// </remarks>
    public string ReferenceFrame { get; }

    // Position covariance elements (km²)
    /// <summary>X-X position covariance in km².</summary>
    public double CxX { get; }
    /// <summary>Y-X position covariance in km².</summary>
    public double CyX { get; }
    /// <summary>Y-Y position covariance in km².</summary>
    public double CyY { get; }
    /// <summary>Z-X position covariance in km².</summary>
    public double CzX { get; }
    /// <summary>Z-Y position covariance in km².</summary>
    public double CzY { get; }
    /// <summary>Z-Z position covariance in km².</summary>
    public double CzZ { get; }

    // Position-velocity cross-covariance elements (km²/s)
    /// <summary>X_DOT-X position-velocity covariance in km²/s.</summary>
    public double CxDotX { get; }
    /// <summary>X_DOT-Y position-velocity covariance in km²/s.</summary>
    public double CxDotY { get; }
    /// <summary>X_DOT-Z position-velocity covariance in km²/s.</summary>
    public double CxDotZ { get; }
    /// <summary>Y_DOT-X position-velocity covariance in km²/s.</summary>
    public double CyDotX { get; }
    /// <summary>Y_DOT-Y position-velocity covariance in km²/s.</summary>
    public double CyDotY { get; }
    /// <summary>Y_DOT-Z position-velocity covariance in km²/s.</summary>
    public double CyDotZ { get; }
    /// <summary>Z_DOT-X position-velocity covariance in km²/s.</summary>
    public double CzDotX { get; }
    /// <summary>Z_DOT-Y position-velocity covariance in km²/s.</summary>
    public double CzDotY { get; }
    /// <summary>Z_DOT-Z position-velocity covariance in km²/s.</summary>
    public double CzDotZ { get; }

    // Velocity covariance elements (km²/s²)
    /// <summary>X_DOT-X_DOT velocity covariance in km²/s².</summary>
    public double CxDotXDot { get; }
    /// <summary>Y_DOT-X_DOT velocity covariance in km²/s².</summary>
    public double CyDotXDot { get; }
    /// <summary>Y_DOT-Y_DOT velocity covariance in km²/s².</summary>
    public double CyDotYDot { get; }
    /// <summary>Z_DOT-X_DOT velocity covariance in km²/s².</summary>
    public double CzDotXDot { get; }
    /// <summary>Z_DOT-Y_DOT velocity covariance in km²/s².</summary>
    public double CzDotYDot { get; }
    /// <summary>Z_DOT-Z_DOT velocity covariance in km²/s².</summary>
    public double CzDotZDot { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CovarianceMatrix"/> class.
    /// </summary>
    /// <param name="cxX">X-X position covariance in km².</param>
    /// <param name="cyX">Y-X position covariance in km².</param>
    /// <param name="cyY">Y-Y position covariance in km².</param>
    /// <param name="czX">Z-X position covariance in km².</param>
    /// <param name="czY">Z-Y position covariance in km².</param>
    /// <param name="czZ">Z-Z position covariance in km².</param>
    /// <param name="cxDotX">X_DOT-X position-velocity covariance in km²/s.</param>
    /// <param name="cxDotY">X_DOT-Y position-velocity covariance in km²/s.</param>
    /// <param name="cxDotZ">X_DOT-Z position-velocity covariance in km²/s.</param>
    /// <param name="cxDotXDot">X_DOT-X_DOT velocity covariance in km²/s².</param>
    /// <param name="cyDotX">Y_DOT-X position-velocity covariance in km²/s.</param>
    /// <param name="cyDotY">Y_DOT-Y position-velocity covariance in km²/s.</param>
    /// <param name="cyDotZ">Y_DOT-Z position-velocity covariance in km²/s.</param>
    /// <param name="cyDotXDot">Y_DOT-X_DOT velocity covariance in km²/s².</param>
    /// <param name="cyDotYDot">Y_DOT-Y_DOT velocity covariance in km²/s².</param>
    /// <param name="czDotX">Z_DOT-X position-velocity covariance in km²/s.</param>
    /// <param name="czDotY">Z_DOT-Y position-velocity covariance in km²/s.</param>
    /// <param name="czDotZ">Z_DOT-Z position-velocity covariance in km²/s.</param>
    /// <param name="czDotXDot">Z_DOT-X_DOT velocity covariance in km²/s².</param>
    /// <param name="czDotYDot">Z_DOT-Y_DOT velocity covariance in km²/s².</param>
    /// <param name="czDotZDot">Z_DOT-Z_DOT velocity covariance in km²/s².</param>
    /// <param name="referenceFrame">Reference frame for the covariance (optional).</param>
    /// <param name="comments">Comments associated with the covariance (optional).</param>
    /// <exception cref="ArgumentOutOfRangeException">A term is NaN or ±Infinity, which the OPM and OMM readers refuse
    /// (#708, #717), or its value in SI units, the term times 1e6, is beyond the range of a double (#729: above about
    /// 1.8e302 km², which <see cref="ToMatrixWithUnitConversion"/> converted to ±Infinity). The terms carry no other check:
    /// the validators report a negative variance.</exception>
    public CovarianceMatrix(
        double cxX, double cyX, double cyY,
        double czX, double czY, double czZ,
        double cxDotX, double cxDotY, double cxDotZ, double cxDotXDot,
        double cyDotX, double cyDotY, double cyDotZ, double cyDotXDot, double cyDotYDot,
        double czDotX, double czDotY, double czDotZ, double czDotXDot, double czDotYDot, double czDotZDot,
        string referenceFrame = null,
        IReadOnlyList<string> comments = null)
    {
        // Real numbers, as the readers read them (#717: NaN and ±Infinity built, and the writers wrote NaN, Infinity or
        // -Infinity, which the readers refuse), finite in SI units too (#729: ToMatrixWithUnitConversion gave ±Infinity)
        // Position covariance
        CxX = CcsdsValues.RequireFiniteInSiUnits(cxX, SquareKilometersToSquareMeters, "km²", nameof(cxX));
        CyX = CcsdsValues.RequireFiniteInSiUnits(cyX, SquareKilometersToSquareMeters, "km²", nameof(cyX));
        CyY = CcsdsValues.RequireFiniteInSiUnits(cyY, SquareKilometersToSquareMeters, "km²", nameof(cyY));
        CzX = CcsdsValues.RequireFiniteInSiUnits(czX, SquareKilometersToSquareMeters, "km²", nameof(czX));
        CzY = CcsdsValues.RequireFiniteInSiUnits(czY, SquareKilometersToSquareMeters, "km²", nameof(czY));
        CzZ = CcsdsValues.RequireFiniteInSiUnits(czZ, SquareKilometersToSquareMeters, "km²", nameof(czZ));

        // Position-velocity cross-covariance
        CxDotX = CcsdsValues.RequireFiniteInSiUnits(cxDotX, SquareKilometersToSquareMeters, "km²/s", nameof(cxDotX));
        CxDotY = CcsdsValues.RequireFiniteInSiUnits(cxDotY, SquareKilometersToSquareMeters, "km²/s", nameof(cxDotY));
        CxDotZ = CcsdsValues.RequireFiniteInSiUnits(cxDotZ, SquareKilometersToSquareMeters, "km²/s", nameof(cxDotZ));
        CyDotX = CcsdsValues.RequireFiniteInSiUnits(cyDotX, SquareKilometersToSquareMeters, "km²/s", nameof(cyDotX));
        CyDotY = CcsdsValues.RequireFiniteInSiUnits(cyDotY, SquareKilometersToSquareMeters, "km²/s", nameof(cyDotY));
        CyDotZ = CcsdsValues.RequireFiniteInSiUnits(cyDotZ, SquareKilometersToSquareMeters, "km²/s", nameof(cyDotZ));
        CzDotX = CcsdsValues.RequireFiniteInSiUnits(czDotX, SquareKilometersToSquareMeters, "km²/s", nameof(czDotX));
        CzDotY = CcsdsValues.RequireFiniteInSiUnits(czDotY, SquareKilometersToSquareMeters, "km²/s", nameof(czDotY));
        CzDotZ = CcsdsValues.RequireFiniteInSiUnits(czDotZ, SquareKilometersToSquareMeters, "km²/s", nameof(czDotZ));

        // Velocity covariance
        CxDotXDot = CcsdsValues.RequireFiniteInSiUnits(cxDotXDot, SquareKilometersToSquareMeters, "km²/s²", nameof(cxDotXDot));
        CyDotXDot = CcsdsValues.RequireFiniteInSiUnits(cyDotXDot, SquareKilometersToSquareMeters, "km²/s²", nameof(cyDotXDot));
        CyDotYDot = CcsdsValues.RequireFiniteInSiUnits(cyDotYDot, SquareKilometersToSquareMeters, "km²/s²", nameof(cyDotYDot));
        CzDotXDot = CcsdsValues.RequireFiniteInSiUnits(czDotXDot, SquareKilometersToSquareMeters, "km²/s²", nameof(czDotXDot));
        CzDotYDot = CcsdsValues.RequireFiniteInSiUnits(czDotYDot, SquareKilometersToSquareMeters, "km²/s²", nameof(czDotYDot));
        CzDotZDot = CcsdsValues.RequireFiniteInSiUnits(czDotZDot, SquareKilometersToSquareMeters, "km²/s²", nameof(czDotZDot));

        ReferenceFrame = referenceFrame;
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>
    /// Creates a covariance matrix from a full 6x6 array.
    /// </summary>
    /// <param name="matrix">A 6x6 covariance matrix (must be symmetric).</param>
    /// <param name="referenceFrame">Reference frame for the covariance (optional).</param>
    /// <param name="comments">Comments associated with the covariance (optional).</param>
    /// <returns>A new CovarianceMatrix instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when matrix is null.</exception>
    /// <exception cref="ArgumentException">Thrown when matrix is not 6x6.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A term of the lower triangle is NaN or ±Infinity (#717), or its product
    /// by 1e6 is not finite (#729), named as the constructor's parameter (<c>cxX</c> ... <c>czDotZDot</c>).</exception>
    public static CovarianceMatrix FromFullMatrix(double[,] matrix, string referenceFrame = null, IReadOnlyList<string> comments = null)
    {
        if (matrix == null)
            throw new ArgumentNullException(nameof(matrix));
        if (matrix.GetLength(0) != 6 || matrix.GetLength(1) != 6)
            throw new ArgumentException("Matrix must be 6x6.", nameof(matrix));

        return new CovarianceMatrix(
            cxX: matrix[0, 0],
            cyX: matrix[1, 0], cyY: matrix[1, 1],
            czX: matrix[2, 0], czY: matrix[2, 1], czZ: matrix[2, 2],
            cxDotX: matrix[3, 0], cxDotY: matrix[3, 1], cxDotZ: matrix[3, 2], cxDotXDot: matrix[3, 3],
            cyDotX: matrix[4, 0], cyDotY: matrix[4, 1], cyDotZ: matrix[4, 2], cyDotXDot: matrix[4, 3], cyDotYDot: matrix[4, 4],
            czDotX: matrix[5, 0], czDotY: matrix[5, 1], czDotZ: matrix[5, 2], czDotXDot: matrix[5, 3], czDotYDot: matrix[5, 4], czDotZDot: matrix[5, 5],
            referenceFrame: referenceFrame,
            comments: comments);
    }

    /// <summary>
    /// Converts the covariance to a Matrix object for mathematical operations.
    /// </summary>
    /// <returns>A 6x6 Matrix representing the covariance.</returns>
    public Matrix ToMatrix()
    {
        return Matrix.Wrap(ToFullMatrix());
    }

    /// <summary>
    /// Creates a CovarianceMatrix from a Matrix object.
    /// </summary>
    /// <param name="matrix">A 6x6 Matrix representing the covariance.</param>
    /// <param name="referenceFrame">Reference frame for the covariance (optional).</param>
    /// <param name="comments">Comments associated with the covariance (optional).</param>
    /// <returns>A new CovarianceMatrix instance.</returns>
    /// <exception cref="ArgumentException">Thrown when matrix is not 6x6.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A term of the lower triangle is NaN or ±Infinity (#717), or its product
    /// by 1e6 is not finite (#729), named as the constructor's parameter (<c>cxX</c> ... <c>czDotZDot</c>).</exception>
    public static CovarianceMatrix FromMatrix(Matrix matrix, string referenceFrame = null, IReadOnlyList<string> comments = null)
    {
        if (matrix.Rows != 6 || matrix.Columns != 6)
            throw new ArgumentException("Matrix must be 6x6.", nameof(matrix));

        return FromFullMatrix(matrix.ToArray(), referenceFrame, comments);
    }

    /// <summary>
    /// Creates a CovarianceMatrix from a framework Matrix with unit conversion (m² → km²).
    /// </summary>
    /// <param name="matrixInMeters">A 6x6 Matrix with covariance in framework units (m², m²/s, m²/s²).</param>
    /// <param name="referenceFrame">Reference frame for the covariance (optional).</param>
    /// <param name="comments">Comments associated with the covariance (optional).</param>
    /// <returns>A new CovarianceMatrix instance in CCSDS units (km², km²/s, km²/s²).</returns>
    /// <exception cref="ArgumentException">Thrown when the matrix is not 6x6.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A term of the lower triangle is NaN or ±Infinity (#717), or its product
    /// by 1e6 is not finite (#729), named as the constructor's parameter (<c>cxX</c> ... <c>czDotZDot</c>).</exception>
    /// <remarks>
    /// Converts from framework units (m², m²/s, m²/s²) to CCSDS units (km², km²/s, km²/s²).
    /// All elements are divided by 10⁶ (1000² for position, 1000² for velocity).
    /// </remarks>
    public static CovarianceMatrix FromMatrixWithUnitConversion(Matrix matrixInMeters, string referenceFrame = null, IReadOnlyList<string> comments = null)
    {
        if (matrixInMeters.Rows != 6 || matrixInMeters.Columns != 6)
            throw new ArgumentException("Matrix must be 6x6.", nameof(matrixInMeters));

        // Convert m² to km² (divide by 10⁶)
        const double conversionFactor = 1e-6;
        var scaled = new double[6, 6];
        var source = matrixInMeters.ToArray();
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                scaled[i, j] = source[i, j] * conversionFactor;
            }
        }

        return FromFullMatrix(scaled, referenceFrame, comments);
    }

    /// <summary>
    /// Converts this CovarianceMatrix to a framework Matrix with unit conversion (km² → m²).
    /// </summary>
    /// <returns>A 6x6 Matrix in framework units (m², m²/s, m²/s²).</returns>
    /// <remarks>
    /// Converts from CCSDS units (km², km²/s, km²/s²) to framework units (m², m²/s, m²/s²).
    /// All elements are multiplied by 10⁶, each product finite: the constructor refuses a term whose product is not (#729).
    /// </remarks>
    public Matrix ToMatrixWithUnitConversion()
    {
        // Convert km² to m² (multiply by 10⁶)
        const double conversionFactor = SquareKilometersToSquareMeters;
        var source = ToFullMatrix();
        var scaled = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                scaled[i, j] = source[i, j] * conversionFactor;
            }
        }

        return Matrix.Wrap(scaled);
    }

    /// <summary>
    /// The covariance of a state in SI units, turned from its <c>COV_REF_FRAME</c> into the frame of that state: the matrix
    /// to give to <see cref="StateVector"/>, for the covariance of an OPM (<see cref="Opm.ToStateVector"/> gives it) or of an
    /// OMM.
    /// </summary>
    /// <param name="state">The state the covariance describes, about the centre of its orbit; its own covariance, if any, is
    /// not read. In any frame when <see cref="ReferenceFrame"/> is given; in the <c>REF_FRAME</c> of the message without it,
    /// since the covariance is then in that frame, which this object does not know.</param>
    /// <returns>The 6×6 covariance (m², m²/s, m²/s²) in the frame of <paramref name="state"/>, at its epoch.</returns>
    /// <remarks>
    /// <para>
    /// <see cref="ReferenceFrame"/> is read trimmed and in any letter case:
    /// </para>
    /// <list type="bullet">
    /// <item>none, or the frame of the state: the terms as given, <see cref="ToMatrixWithUnitConversion"/> bit for bit. Without
    /// a frame nothing is checked: to have the covariance in another frame than <c>REF_FRAME</c>, give it to the state of the
    /// message and turn that state (<see cref="StateVector.ToFrame(Frame)"/>). <see cref="Opm.ToStateVector"/> does it for a
    /// TEME of another date;</item>
    /// <item><c>RTN</c>, <c>RSW</c> or <c>RSW_INERTIAL</c>: R = r/|r|, N = (r × v)/|r × v|, T = N × R; <c>TNW</c> or
    /// <c>TNW_INERTIAL</c>: T = v/|v|, W = (r × v)/|r × v|, N = W × T. The axes are those of the inertial position and velocity, and the velocity terms the
    /// inertial ones along them, without the rotation rate of the axes, as the covariance of a CDM
    /// (<see cref="StateVector.RotateCovarianceFromRtn"/>): the inertial version of these frames, CCSDS 502.0-B-3 (annex B5)
    /// not saying which version a bare name is (decided by S. Guillet, 2026-12-23). For a state in a rotating frame (ITRF), the axes are taken on the
    /// state in ICRF and the covariance is then carried into its frame;</item>
    /// <item><c>RSW_ROTATING</c> or <c>TNW_ROTATING</c>: the same axes, the velocity terms relative to the axes as they turn. A
    /// position error p and a velocity error u on them give the inertial velocity error u + ω × p, ω along r × v of
    /// magnitude |r × v|/|r|² (RSW) or GM |r × v|/(|r|³ |v|²) (TNW, the rate of the direction of the velocity), those of the
    /// two-body motion about the observer. ω is taken as exact, that of the state given: its own dependence on the
    /// errors of the state is left out;</item>
    /// <item>any other frame the library knows, inertial or rotating: the Jacobian of the change of frame at the epoch of the
    /// state, as <see cref="StateVector.ToFrame(Frame)"/>. The names are those of <c>REF_FRAME</c>: <c>ICRF</c>
    /// and <c>GCRF</c> are <see cref="Frame.ICRF"/>, <c>EME2000</c> is 23 mas from it (one frame with it before 13.4.0)
    /// and <c>J2000</c> is <c>EME2000</c>, not the ICRF that SPICE names so (it was before 13.5.0, #1104), an ITRF name the Earth's body-fixed frame of the process.</item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The library does not know the frame of <c>COV_REF_FRAME</c>, which the message names, or the frame of the state. Or
    /// the axes are local and the state, rectilinear (r × v = 0) or not finite, defines none. Or the frame is
    /// <c>TNW_ROTATING</c> and the GM of the observer of the state is not finite and above 0. Or the data do not give the
    /// orientation of a known frame at the epoch.
    /// </exception>
    public Matrix ToStateCovariance(StateVector state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var covariance = ToMatrixWithUnitConversion();
        if (string.IsNullOrWhiteSpace(ReferenceFrame))
        {
            return covariance;
        }

        if (CcsdsFrameNames.IsRtn(ReferenceFrame) || CcsdsFrameNames.IsTnw(ReferenceFrame))
        {
            RequireKnown(state.Frame, state, "the state");
            var inertial = state.OnInertialAxes();
            bool rtn = CcsdsFrameNames.IsRtn(ReferenceFrame);
            var axes = rtn ? inertial.CreateRtnRotation() : inertial.CreateTnwRotation();
            var toInertial = Matrix.CreateBlockDiagonal(axes, axes).Transpose();
            if (CcsdsFrameNames.IsRotating(ReferenceFrame))
            {
                // Position errors p and velocity errors u relative to the turning axes: inertial velocity errors u + ω × p, the
                // change of frame to axes that turn at −ω seen from these, ω along their third axis, the normal of the orbit
                double rate = rtn ? inertial.RtnRotationRate() : inertial.TnwRotationRate();
                toInertial = toInertial.Multiply(Matrix.CreateStateTransformationJacobian(Quaternion.Identity, new Vector3(0.0, 0.0, -rate)));
            }

            return Turn(Matrix.TransformCovarianceWithJacobian(covariance, toInertial), inertial.Frame, state);
        }

        var frame = CcsdsFrameNames.ToFrame(ReferenceFrame);
        if (frame != state.Frame)
        {
            RequireKnown(frame, state, "COV_REF_FRAME");
            RequireKnown(state.Frame, state, "the state");
        }

        return Turn(covariance, frame, state);
    }

    // The covariance carried from a frame into the frame of the state by the Jacobian of the change of frame, that of
    // OrbitalParameters.ToFrame, which does not depend on the state; as given in one frame
    private static Matrix Turn(Matrix covariance, Frame from, StateVector state)
    {
        if (from == state.Frame)
        {
            return covariance;
        }

        var orientation = from.ToFrame(state.Frame, state.Epoch);
        return Matrix.TransformCovarianceWithJacobian(covariance, Matrix.CreateStateTransformationJacobian(orientation.Rotation,
            orientation.AngularVelocity.Rotate(orientation.Rotation)));
    }

    // A frame name neither the library nor SPICE knows, the ArgumentException of the read of its orientation, is a fact of the
    // message here; a known frame outside its data keeps its exception
    private void RequireKnown(Frame frame, StateVector state, string source)
    {
        try
        {
            frame.GetStateOrientationToIcrf(state.Epoch);
        }
        catch (ArgumentException e)
        {
            throw new InvalidOperationException(
                $"The covariance, in COV_REF_FRAME '{ReferenceFrame.Trim()}', cannot be turned into the frame of the state, " +
                $"'{state.Frame.Name}': the library does not know the frame '{frame.Name}' of {source}.", e);
        }
    }

    /// <summary>
    /// Converts the covariance to a full symmetric 6x6 matrix.
    /// </summary>
    /// <returns>A 6x6 covariance matrix.</returns>
    public double[,] ToFullMatrix()
    {
        var matrix = new double[6, 6];

        // Row 0: X
        matrix[0, 0] = CxX;

        // Row 1: Y
        matrix[1, 0] = CyX; matrix[1, 1] = CyY;
        matrix[0, 1] = CyX; // Symmetric

        // Row 2: Z
        matrix[2, 0] = CzX; matrix[2, 1] = CzY; matrix[2, 2] = CzZ;
        matrix[0, 2] = CzX; matrix[1, 2] = CzY; // Symmetric

        // Row 3: X_DOT
        matrix[3, 0] = CxDotX; matrix[3, 1] = CxDotY; matrix[3, 2] = CxDotZ; matrix[3, 3] = CxDotXDot;
        matrix[0, 3] = CxDotX; matrix[1, 3] = CxDotY; matrix[2, 3] = CxDotZ; // Symmetric

        // Row 4: Y_DOT
        matrix[4, 0] = CyDotX; matrix[4, 1] = CyDotY; matrix[4, 2] = CyDotZ; matrix[4, 3] = CyDotXDot; matrix[4, 4] = CyDotYDot;
        matrix[0, 4] = CyDotX; matrix[1, 4] = CyDotY; matrix[2, 4] = CyDotZ; matrix[3, 4] = CyDotXDot; // Symmetric

        // Row 5: Z_DOT
        matrix[5, 0] = CzDotX; matrix[5, 1] = CzDotY; matrix[5, 2] = CzDotZ; matrix[5, 3] = CzDotXDot; matrix[5, 4] = CzDotYDot; matrix[5, 5] = CzDotZDot;
        matrix[0, 5] = CzDotX; matrix[1, 5] = CzDotY; matrix[2, 5] = CzDotZ; matrix[3, 5] = CzDotXDot; matrix[4, 5] = CzDotYDot; // Symmetric

        return matrix;
    }

    /// <summary>
    /// Returns the lower-triangular elements as an array in CCSDS order.
    /// </summary>
    /// <returns>Array of 21 elements in lower-triangular order.</returns>
    public double[] ToLowerTriangularArray()
    {
        return new[]
        {
            CxX,
            CyX, CyY,
            CzX, CzY, CzZ,
            CxDotX, CxDotY, CxDotZ, CxDotXDot,
            CyDotX, CyDotY, CyDotZ, CyDotXDot, CyDotYDot,
            CzDotX, CzDotY, CzDotZ, CzDotXDot, CzDotYDot, CzDotZDot
        };
    }

    /// <summary>
    /// Gets the position sigma (1-sigma standard deviation) in kilometers.
    /// </summary>
    public (double SigmaX, double SigmaY, double SigmaZ) PositionSigma =>
        (System.Math.Sqrt(CxX), System.Math.Sqrt(CyY), System.Math.Sqrt(CzZ));

    /// <summary>
    /// Gets the velocity sigma (1-sigma standard deviation) in kilometers per second.
    /// </summary>
    public (double SigmaXDot, double SigmaYDot, double SigmaZDot) VelocitySigma =>
        (System.Math.Sqrt(CxDotXDot), System.Math.Sqrt(CyDotYDot), System.Math.Sqrt(CzDotZDot));

    public override string ToString()
    {
        var pos = PositionSigma;
        var vel = VelocitySigma;
        return $"Covariance[PosσX={pos.SigmaX:E2} km, VelσX={vel.SigmaXDot:E2} km/s, Frame={ReferenceFrame ?? "N/A"}]";
    }

}
