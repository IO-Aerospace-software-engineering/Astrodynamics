// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;
using Xunit;

namespace IO.Astrodynamics.Tests.Math;

/// <summary>
/// The shape checks of <see cref="Matrix.ToQuaternion"/>, <see cref="Matrix.Inverse"/> and <see cref="Matrix.SubMatrix"/>,
/// made before any element is read (#775): before, <c>ToQuaternion</c> of a matrix that is not 3×3 threw
/// <see cref="IndexOutOfRangeException"/> or returned the quaternion of its upper-left block, <c>Inverse</c> of a matrix that
/// is not square threw <see cref="IndexOutOfRangeException"/> or returned a matrix, and <c>SubMatrix</c> took negative
/// starts and sizes and passed its message as the parameter name.
/// </summary>
public class MatrixArgumentChecksTests
{
    private static Matrix Filled(int rows, int columns)
    {
        var data = new double[rows, columns];
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < columns; j++)
            {
                data[i, j] = i == j ? 2.0 + i : 0.1 * (i + 1) + 0.01 * (j + 1);
            }
        }

        return new Matrix(data);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 3)]
    [InlineData(2, 3)]
    [InlineData(0, 0)]
    public void ToQuaternion_OfAMatrixThatIsNot3By3_Throws(int rows, int columns)
    {
        // The instance is at fault, not an argument: InvalidOperationException, the library's rule for an instance
        // (Quaternion.RequireUnit, Matrix.Cholesky)
        var e = Assert.Throws<InvalidOperationException>(() => Filled(rows, columns).ToQuaternion());
        Assert.Contains($"{rows} × {columns}", e.Message);
    }

    [Fact]
    public void ToQuaternion_OfA3By3Matrix_IsUnchanged()
    {
        var q = new Quaternion(new Vector3(1.0, 2.0, 3.0).Normalize(), 0.7);
        var back = Matrix.FromQuaternion(q).ToQuaternion();
        Assert.True(System.Math.Abs(System.Math.Abs(back.W) - q.W) < 1e-15);
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(3, 2)]
    [InlineData(1, 6)]
    [InlineData(6, 1)]
    public void Inverse_OfAMatrixThatIsNotSquare_Throws(int rows, int columns)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Filled(rows, columns).Inverse());
        Assert.Contains($"{rows} × {columns}", e.Message);
    }

    [Fact]
    public void Inverse_OfASquareMatrix_IsItsInverse()
    {
        var m = Filled(4, 4);
        var product = m * m.Inverse();
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                Assert.True(System.Math.Abs(product[i, j] - (i == j ? 1.0 : 0.0)) < 1e-14, $"{product}");
            }
        }
    }

    [Theory]
    [InlineData(-1, 0, 1, 1, "startRow")]
    [InlineData(0, -1, 1, 1, "startColumn")]
    [InlineData(0, 0, -1, 1, "blockRows")]
    [InlineData(0, 0, 1, -1, "blockColumns")]
    [InlineData(5, 0, 0, 1, "startRow")]
    [InlineData(0, 6, 1, 0, "startColumn")]
    [InlineData(2, 0, 3, 1, "blockRows")]
    [InlineData(0, 3, 1, 3, "blockColumns")]
    [InlineData(int.MaxValue, 0, 1, 1, "startRow")]
    [InlineData(1, 0, int.MaxValue, 1, "blockRows")]
    [InlineData(-2, 0, 3, 1, "startRow")]
    [InlineData(0, 0, int.MinValue, 1, "blockRows")]
    public void SubMatrix_OutsideTheMatrix_ThrowsNamingTheParameter(int startRow, int startColumn, int blockRows, int blockColumns,
        string parameter)
    {
        // A 4 × 5 matrix; before #775 the message was the parameter name, and a negative start or size (-2 + 3 ≤ 4) read
        // an element outside the matrix
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Filled(4, 5).SubMatrix(startRow, startColumn, blockRows, blockColumns));
        Assert.Equal(parameter, e.ParamName);
    }

    [Theory]
    [InlineData(0, 0, 4, 5)]
    [InlineData(1, 2, 3, 3)]
    [InlineData(4, 5, 0, 0)]
    [InlineData(2, 1, 0, 4)]
    public void SubMatrix_InsideTheMatrix_IsTheBlock(int startRow, int startColumn, int blockRows, int blockColumns)
    {
        var m = Filled(4, 5);
        var block = m.SubMatrix(startRow, startColumn, blockRows, blockColumns);
        Assert.Equal(blockRows, block.Rows);
        Assert.Equal(blockColumns, block.Columns);
        for (int i = 0; i < blockRows; i++)
        {
            for (int j = 0; j < blockColumns; j++)
            {
                Assert.Equal(m[startRow + i, startColumn + j], block[i, j]);
            }
        }
    }
}
