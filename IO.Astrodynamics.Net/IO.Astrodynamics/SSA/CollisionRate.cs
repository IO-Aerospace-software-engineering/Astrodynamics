// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The rate at which two objects known to some uncertainty run into each other at a date: the flow of their relative position
/// into the sphere of their two radii (D. T. Hall, "Expected Collision Rates for Tracked Satellites", 2021).
/// </summary>
/// <remarks>
/// <para>
/// The uncertainty of each object is Gaussian in its orbital elements (<see cref="OrbitUncertainty"/>). At a date, the most
/// probable pair of orbits that puts the two objects at one place is found by iterations, and both motions are linearised
/// there, not at the mean orbits: this is what follows an uncertainty that bends with the orbit. The relative position and
/// velocity are then Gaussian, of mean m and covariance A.
/// </para>
/// <para>
/// The rate is R² ∮ N(R r̂; m, A) ν(r̂) dr̂, N the density of the relative position and ν = E[max(0, −r̂ · v)] the mean speed
/// inwards, v the relative velocity when the position is R r̂. The sphere is read on the grid that the uncertainty asks for:
/// around the relative velocity when it is larger than the objects, along its own axes, where it is, when it is smaller.
/// </para>
/// <para>Written from the published papers; holds its work arrays, so an instance serves one thread.</para>
/// </remarks>
internal sealed class CollisionRate
{
    private const int N = OrbitUncertainty.Dimension;
    private const int MaximumIterations = 60;

    // The iterations end when the squared distance, in sigmas, moves by less than this, relative to 1 + itself
    private const double Settled = 1.0e-8;

    // Or by less than this when it no longer falls: what is left is the rounding of a long and narrow uncertainty
    private const double Rounded = 1.0e-6;

    // Two objects this far apart, as a squared distance in sigmas, do not meet: how far exactly does not matter
    private const double Impossible = 1.0e4;
    private const double SettledWhenImpossible = 1.0e-3;

    // The sigma added to the relative position, over the radius: an uncertainty of zero is then a small one (CARA's clip)
    private const double SmallestSigma = 1.0e-4;

    // The squared distance in sigmas beyond the nearest point of the sphere where a density is no longer read
    private const double Negligible = 36.0;

    private static readonly double LogNormalization = -1.5 * System.Math.Log(2.0 * System.Math.PI);

    private readonly OrbitUncertainty _first;
    private readonly OrbitUncertainty _second;
    private readonly double _radius;
    private readonly int _nodesPerPanel;

    // Where the iterations start: the elements where the last ones settled
    private readonly double[] _start1 = new double[N];
    private readonly double[] _start2 = new double[N];

    private readonly double[] _elements1 = new double[N];
    private readonly double[] _elements2 = new double[N];
    private readonly double[] _state1 = new double[N];
    private readonly double[] _state2 = new double[N];
    private readonly double[] _derivatives1 = new double[N * N];
    private readonly double[] _derivatives2 = new double[N * N];
    private readonly double[] _root1 = new double[N * N];
    private readonly double[] _root2 = new double[N * N];

    // What one sigma of the error that the two objects share moves of the state of each, and of the relative one; null without one
    private readonly double[] _shared1;
    private readonly double[] _shared2;
    private readonly double[] _shared;

    // The relative state at the date read last: mean, covariance, inverse and axes of the covariance of the position
    private readonly double[] _mean = new double[N];
    private readonly double[] _covariance = new double[N * N];
    private readonly double[] _inverse = new double[9];

    internal CollisionRate(OrbitUncertainty first, OrbitUncertainty second, double radius, bool survey = false)
    {
        _nodesPerPanel = survey ? NodesPerPanelOfASurvey : NodesPerPanel;
        _first = first;
        _second = second;
        _radius = radius;
        if (first.Common is not null && second.Common is not null)
        {
            (_shared1, _shared2, _shared) = (new double[N], new double[N], new double[N]);
        }

        Restart();
    }

    /// <summary>The number of dates read, which is the cost.</summary>
    internal int Dates { get; private set; }

    /// <summary>Whether the iterations settled at the date read last.</summary>
    internal bool IsSettled { get; private set; }

    /// <summary>The squared distance of the two objects at the date read last, in sigmas.</summary>
    internal double SquaredDistance { get; private set; }

    /// <summary>The logarithm of the determinant of the covariance of the relative position.</summary>
    internal double LogDeterminant { get; private set; }

    /// <summary>The relative position and velocity at the date read last, as linearised.</summary>
    internal ReadOnlySpan<double> Mean => _mean;

    /// <summary>The radius in sigmas along the narrowest axis of the uncertainty, an upper bound.</summary>
    internal double RadiusInSigmas => _radius * System.Math.Sqrt(_inverse[0] + _inverse[4] + _inverse[8]);

    /// <summary>The sum of the two radii.</summary>
    internal double Radius => _radius;

    /// <summary>
    /// The squared distance, in sigmas, of the relative position to the nearest point of the sphere at the date read last: a
    /// lower bound of it for a sphere smaller than the uncertainty.
    /// </summary>
    internal double SquaredDistanceToSphere
    {
        get
        {
            double radius = RadiusInSigmas;
            if (!(radius > 0.5) || !IsSettled)
            {
                double distance = System.Math.Max(System.Math.Sqrt(SquaredDistance) - radius, 0.0);
                return distance * distance;
            }

            var axes = PositionAxes(out var variances);
            Span<double> mean = stackalloc double[3];
            for (int k = 0; k < 3; k++)
            {
                mean[k] = axes[k] * _mean[0] + axes[3 + k] * _mean[1] + axes[6 + k] * _mean[2];
            }

            return NearestOnSphere(mean, variances);
        }
    }

    /// <summary>Starts the next iterations at the mean orbits.</summary>
    internal void Restart()
    {
        _first.Elements.CopyTo(_start1, 0);
        _second.Elements.CopyTo(_start2, 0);
    }

    /// <summary>
    /// The seconds from the closest approach to the most probable meeting of a straight motion between two uncertainties that
    /// do not change; 0 for two objects at rest from each other.
    /// </summary>
    internal double StraightMeeting()
    {
        _first.Elements.CopyTo(_elements1, 0);
        _second.Elements.CopyTo(_elements2, 0);
        Linearize(0.0);
        if (!Invert())
        {
            return 0.0;
        }

        double cross = 0.0, square = 0.0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                cross += _mean[i] * _inverse[3 * i + j] * _mean[j + 3];
                square += _mean[i + 3] * _inverse[3 * i + j] * _mean[j + 3];
            }
        }

        return square > 0.0 ? -cross / square : 0.0;
    }

    /// <summary>
    /// Finds the most probable meeting at a date, and the relative motion linearised there.
    /// </summary>
    /// <param name="seconds">The seconds since the closest approach.</param>
    /// <returns>Twice the opposite of the logarithm of the density of the two objects at one place, but a constant: the
    /// least where they most probably meet; +∞ when the iterations do not settle.</returns>
    internal double Read(double seconds)
    {
        Dates++;
        double density = Iterate(seconds);
        if (!IsSettled)
        {
            // From the mean orbits rather than from where the last date settled
            Restart();
            density = Iterate(seconds);
        }

        return density;
    }

    private double Iterate(double seconds)
    {
        _start1.CopyTo(_elements1, 0);
        _start2.CopyTo(_elements2, 0);
        double previous = double.NaN, lastChange = double.NaN, least = double.PositiveInfinity;
        double share = 1.0;
        Span<double> pull = stackalloc double[3];
        Span<double> along1 = stackalloc double[N];
        Span<double> along2 = stackalloc double[N];
        IsSettled = false;
        for (int iteration = 0; iteration < MaximumIterations; iteration++)
        {
            Linearize(seconds);
            if (!Invert())
            {
                SquaredDistance = double.PositiveInfinity;
                return double.PositiveInfinity;
            }

            double distance = 0.0;
            for (int i = 0; i < 3; i++)
            {
                pull[i] = _inverse[3 * i] * _mean[0] + _inverse[3 * i + 1] * _mean[1] + _inverse[3 * i + 2] * _mean[2];
                distance += pull[i] * _mean[i];
            }

            SquaredDistance = distance;
            double change = System.Math.Abs(distance - previous);
            least = System.Math.Min(least, distance);
            if (change <= (least > Impossible ? SettledWhenImpossible : Settled) * (1.0 + distance) || change <= Rounded * (1.0 + distance) && change >= lastChange)
            {
                IsSettled = true;
                break;
            }

            // A distance that comes and goes between two values: shorter steps
            if (iteration >= 8 && iteration % 4 == 0)
            {
                if (least > Impossible)
                {
                    break;
                }

                share *= 0.5;
            }

            previous = distance;
            lastChange = change;
            for (int j = 0; j < N; j++)
            {
                along1[j] = _root1[j] * pull[0] + _root1[N + j] * pull[1] + _root1[2 * N + j] * pull[2];
                along2[j] = _root2[j] * pull[0] + _root2[N + j] * pull[1] + _root2[2 * N + j] * pull[2];
            }

            // The error that the two share has one value for both
            double common = _shared is null ? 0.0 : -(_shared[0] * pull[0] + _shared[1] * pull[1] + _shared[2] * pull[2]);
            if (!Move(_first, _elements1, along1, common, share) || !Move(_second, _elements2, along2, common, -share))
            {
                break;
            }
        }

        if (IsSettled)
        {
            _elements1.CopyTo(_start1, 0);
            _elements2.CopyTo(_start2, 0);
        }
        else if (least > Impossible && double.IsFinite(least))
        {
            // No pair of orbits near these two meets at this date
            SquaredDistance = least;
            IsSettled = true;
        }
        else
        {
            return double.PositiveInfinity;
        }

        return SquaredDistance + LogDeterminant;
    }

    /// <summary>
    /// The encounter at the date read last taken as a straight one, for the searches of a maximum; null when the two do not
    /// move from each other.
    /// </summary>
    internal StraightEncounter? Straight()
    {
        // The velocity of the pair that meets, its direction, and two axes across it
        Span<double> v = [_state2[3] - _state1[3], _state2[4] - _state1[4], _state2[5] - _state1[5]];
        double speed = System.Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        if (!IsSettled || !(speed > 0.0))
        {
            return null;
        }

        double zx = v[0] / speed, zy = v[1] / speed, zz = v[2] / speed;
        Span<double> x = System.Math.Abs(zx) < 0.6 ? [0.0, -zz, zy] : [zz, 0.0, -zx];
        double length = System.Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);
        for (int i = 0; i < 3; i++)
        {
            x[i] /= length;
        }

        Span<double> y = [zy * x[2] - zz * x[1], zz * x[0] - zx * x[2], zx * x[1] - zy * x[0]];
        double missX = 0.0, missY = 0.0, a = 0.0, b = 0.0, c = 0.0, slope = 0.0, stiffness = 0.0;
        for (int i = 0; i < 3; i++)
        {
            missX += x[i] * _mean[i];
            missY += y[i] * _mean[i];
            for (int j = 0; j < 3; j++)
            {
                double covariance = _covariance[N * i + j];
                a += x[i] * covariance * x[j];
                b += x[i] * covariance * y[j];
                c += y[i] * covariance * y[j];
                slope += _mean[i] * _inverse[3 * i + j] * v[j];
                stiffness += v[i] * _inverse[3 * i + j] * v[j];
            }
        }

        double share1 = 0.0, share2 = 0.0;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                for (int k = 0; k < N; k++)
                {
                    share1 += _inverse[3 * i + j] * _root1[N * i + k] * _root1[N * j + k];
                    share2 += _inverse[3 * i + j] * _root2[N * i + k] * _root2[N * j + k];
                }

                if (_shared is not null)
                {
                    share1 += _inverse[3 * i + j] * _shared1[i] * _shared1[j];
                    share2 += _inverse[3 * i + j] * _shared2[i] * _shared2[j];
                }
            }
        }

        return new StraightEncounter(missX, missY, EncounterPlaneGaussian.FromCovariance(a, b, c), slope, stiffness, share1, share2);
    }

    /// <summary>
    /// The rate of collision at the date read last, per second.
    /// </summary>
    internal double Flow()
    {
        // The velocity given the position, v = v0 + G r, and what is left of its covariance
        Span<double> gain = stackalloc double[9];
        Span<double> spread = stackalloc double[9];
        Span<double> velocity = stackalloc double[3];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                for (int k = 0; k < 3; k++)
                {
                    gain[3 * i + j] += _covariance[N * (i + 3) + k] * _inverse[3 * k + j];
                }
            }
        }

        for (int i = 0; i < 3; i++)
        {
            velocity[i] = _mean[i + 3];
            for (int j = 0; j < 3; j++)
            {
                velocity[i] -= gain[3 * i + j] * _mean[j];
                spread[3 * i + j] = _covariance[N * (i + 3) + j + 3];
                for (int k = 0; k < 3; k++)
                {
                    spread[3 * i + j] -= gain[3 * i + k] * _covariance[N * k + j + 3];
                }
            }
        }

        // How much the logarithm of the density varies on the sphere: the grid follows
        double pull = 0.0;
        for (int i = 0; i < 3; i++)
        {
            double term = _inverse[3 * i] * _mean[0] + _inverse[3 * i + 1] * _mean[1] + _inverse[3 * i + 2] * _mean[2];
            pull += term * term;
        }

        double inSigmas = RadiusInSigmas;
        double variation = _radius * System.Math.Sqrt(pull) + 0.5 * inSigmas * inSigmas;

        // Around the equator of the relative velocity, the band where its uncertainty decides which way the two go, as the
        // sine of its half-width: 1 when they hardly move from each other, and there is then no direction to read the sphere from
        double turn = 0.0;
        foreach (double term in gain)
        {
            turn += term * term;
        }

        double speed = System.Math.Sqrt(velocity[0] * velocity[0] + velocity[1] * velocity[1] + velocity[2] * velocity[2]);
        double reach = BandInSigmas * System.Math.Sqrt(spread[0] + spread[4] + spread[8]) + _radius * System.Math.Sqrt(turn);
        double density = variation <= LargestVariation && reach < speed
            ? AroundVelocity(velocity, gain, spread, variation, reach / speed)
            : AlongAxes(velocity, gain, spread);
        return density * _radius * _radius;
    }

    // The elements where an object of the pair goes: its mean plus the pull through its uncertainty, or a share of the way
    private bool Move(OrbitUncertainty orbit, double[] elements, ReadOnlySpan<double> along, double common, double share)
    {
        double sign = System.Math.Sign(share);
        share = System.Math.Abs(share);
        for (int i = 0; i < N; i++)
        {
            double value = orbit.Elements[i];
            for (int j = 0; j < N; j++)
            {
                value += sign * orbit.Root[N * i + j] * along[j];
            }

            if (_shared is not null)
            {
                value += orbit.Common[i] * common;
            }

            elements[i] += share * (value - elements[i]);
        }

        return orbit.IsValid(elements);
    }

    // The relative state and its covariance, both motions linearised at the elements of the pair
    private void Linearize(double seconds)
    {
        _first.Evaluate(_elements1, seconds, _state1, _derivatives1);
        _second.Evaluate(_elements2, seconds, _state2, _derivatives2);
        for (int i = 0; i < N; i++)
        {
            double value = _state2[i] - _state1[i];
            for (int j = 0; j < N; j++)
            {
                value += _derivatives2[N * i + j] * (_second.Elements[j] - _elements2[j]) -
                         _derivatives1[N * i + j] * (_first.Elements[j] - _elements1[j]);
            }

            _mean[i] = value;
        }

        Multiply(_derivatives1, _first.Root, _root1);
        Multiply(_derivatives2, _second.Root, _root2);
        if (_shared is not null)
        {
            for (int i = 0; i < N; i++)
            {
                _shared1[i] = _shared2[i] = 0.0;
                for (int j = 0; j < N; j++)
                {
                    _shared1[i] += _derivatives1[N * i + j] * _first.Common[j];
                    _shared2[i] += _derivatives2[N * i + j] * _second.Common[j];
                }

                _shared[i] = _shared2[i] - _shared1[i];
            }
        }

        for (int i = 0; i < N; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                double value = 0.0;
                for (int k = 0; k < N; k++)
                {
                    value += _root1[N * i + k] * _root1[N * j + k] + _root2[N * i + k] * _root2[N * j + k];
                }

                if (_shared is not null)
                {
                    value += _shared[i] * _shared[j];
                }

                _covariance[N * i + j] = _covariance[N * j + i] = value;
            }
        }

        double floor = SmallestSigma * _radius * SmallestSigma * _radius;
        _covariance[0] += floor;
        _covariance[N + 1] += floor;
        _covariance[2 * N + 2] += floor;
    }

    // The inverse and the determinant of the covariance of the relative position, by its Cholesky root
    private bool Invert()
    {
        double l00 = System.Math.Sqrt(_covariance[0]);
        double l10 = _covariance[N] / l00, l20 = _covariance[2 * N] / l00;
        double l11 = System.Math.Sqrt(_covariance[N + 1] - l10 * l10);
        double l21 = (_covariance[2 * N + 1] - l20 * l10) / l11;
        double l22 = System.Math.Sqrt(_covariance[2 * N + 2] - l20 * l20 - l21 * l21);
        double i00 = 1.0 / l00, i11 = 1.0 / l11, i22 = 1.0 / l22;
        double i10 = -l10 * i00 * i11, i21 = -l21 * i11 * i22, i20 = -(l20 * i00 + l21 * i10) * i22;
        _inverse[0] = i00 * i00 + i10 * i10 + i20 * i20;
        _inverse[1] = _inverse[3] = i10 * i11 + i20 * i21;
        _inverse[2] = _inverse[6] = i20 * i22;
        _inverse[4] = i11 * i11 + i21 * i21;
        _inverse[5] = _inverse[7] = i21 * i22;
        _inverse[8] = i22 * i22;
        LogDeterminant = 2.0 * (System.Math.Log(l00) + System.Math.Log(l11) + System.Math.Log(l22));
        return double.IsFinite(LogDeterminant + _inverse[0]);
    }

    private static void Multiply(double[] left, double[] right, double[] product)
    {
        for (int i = 0; i < N; i++)
        {
            for (int j = 0; j < N; j++)
            {
                double value = 0.0;
                for (int k = 0; k < N; k++)
                {
                    value += left[N * i + k] * right[N * k + j];
                }

                product[N * i + j] = value;
            }
        }
    }

    // --- The sphere ---

    // Up to this variation the density is smooth on the sphere: a grid around the relative velocity, split at its equator,
    // where the speed inwards falls to zero with a corner
    private const double LargestVariation = 40.0;

    // The mean speed inwards at a direction, when the density there counts
    private static double Inwards(double ux, double uy, double uz, double radius, ReadOnlySpan<double> velocity, ReadOnlySpan<double> gain,
        ReadOnlySpan<double> spread)
    {
        double x = radius * ux, y = radius * uy, z = radius * uz;
        double outwards = ux * (velocity[0] + gain[0] * x + gain[1] * y + gain[2] * z) +
                          uy * (velocity[1] + gain[3] * x + gain[4] * y + gain[5] * z) +
                          uz * (velocity[2] + gain[6] * x + gain[7] * y + gain[8] * z);
        double variance = ux * (spread[0] * ux + (spread[1] + spread[3]) * uy + (spread[2] + spread[6]) * uz) +
                          uy * (spread[4] * uy + (spread[5] + spread[7]) * uz) + uz * spread[8] * uz;
        if (!(variance > 0.0))
        {
            return System.Math.Max(-outwards, 0.0);
        }

        double sigma = System.Math.Sqrt(variance), ratio = outwards / sigma;
        if (ratio < -9.0)
        {
            return -outwards;
        }

        if (ratio > 38.0)
        {
            return 0.0;
        }

        double tail = ratio >= 0.0
            ? 0.5 * EncounterPlaneProbability.Erfc(ratio / System.Math.Sqrt(2.0))
            : 0.5 + 0.5 * EncounterPlaneProbability.Erf(-ratio / System.Math.Sqrt(2.0));
        return sigma * (System.Math.Exp(-0.5 * ratio * ratio) / System.Math.Sqrt(2.0 * System.Math.PI) - ratio * tail);
    }

    // Beyond this many sigmas of the velocity, which way the two go is known
    private const double BandInSigmas = 5.5;

    private double AroundVelocity(ReadOnlySpan<double> velocity, ReadOnlySpan<double> gain, ReadOnlySpan<double> spread, double variation,
        double band)
    {
        var (nodes, azimuths) = variation switch
        {
            < 0.05 => (3, 6),
            < 0.5 => (4, 8),
            < 2.0 => (6, 12),
            < 8.0 => (8, 18),
            < 20.0 => (12, 24),
            _ => (16, 32)
        };
        double speed = System.Math.Sqrt(velocity[0] * velocity[0] + velocity[1] * velocity[1] + velocity[2] * velocity[2]);
        double zx = velocity[0] / speed, zy = velocity[1] / speed, zz = velocity[2] / speed;

        // Two axes across the velocity
        double xx, xy, xz;
        if (System.Math.Abs(zx) < 0.6)
        {
            (xx, xy, xz) = (0.0, -zz, zy);
        }
        else
        {
            (xx, xy, xz) = (zz, 0.0, -zx);
        }

        double length = System.Math.Sqrt(xx * xx + xy * xy + xz * xz);
        (xx, xy, xz) = (xx / length, xy / length, xz / length);
        double yx = zy * xz - zz * xy, yy = zz * xx - zx * xz, yz = zx * xy - zy * xx;
        double constant = LogNormalization - 0.5 * LogDeterminant, sum = 0.0;
        // The sphere by parts: what comes in, then the band, cut at the equator; beyond it all goes out
        for (int part = 0; part < 3; part++)
        {
            double from = part == 0 ? -1.0 : part == 1 ? -band : 0.0, to = part == 0 ? -band : part == 1 ? 0.0 : band;
            if (part > 0)
            {
                (nodes, int least) = band < 0.01 ? (4, 6) : band < 0.1 ? (6, 12) : (12, 32);
                azimuths = System.Math.Max(azimuths, least);
            }

            var (abscissas, weights) = GaussLegendre.Rule(nodes);
            for (int i = 0; i < nodes; i++)
            {
                double along = 0.5 * (to - from) * abscissas[i] + 0.5 * (to + from), across = System.Math.Sqrt(1.0 - along * along), ring = 0.0;
                for (int j = 0; j < azimuths; j++)
                {
                    var (sin, cos) = System.Math.SinCos(2.0 * System.Math.PI * (j + 0.5) / azimuths);
                    double cx = across * cos, cy = across * sin;
                    double ux = along * zx + cx * xx + cy * yx, uy = along * zy + cx * xy + cy * yy, uz = along * zz + cx * xz + cy * yz;
                    double dx = _radius * ux - _mean[0], dy = _radius * uy - _mean[1], dz = _radius * uz - _mean[2];
                    double exponent = constant - 0.5 * (dx * (_inverse[0] * dx + 2.0 * _inverse[1] * dy + 2.0 * _inverse[2] * dz) +
                                                        dy * (_inverse[4] * dy + 2.0 * _inverse[5] * dz) + dz * _inverse[8] * dz);
                    ring += System.Math.Exp(exponent) * Inwards(ux, uy, uz, _radius, velocity, gain, spread);
                }

                sum += 0.5 * (to - from) * weights[i] * ring * 2.0 * System.Math.PI / azimuths;
            }
        }

        return sum;
    }

    // --- An uncertainty narrower than the sphere: rings across its narrowest axis, arcs where the two others let them be ---

    private const int NodesPerPanel = 8;
    private const int NodesPerPanelOfASurvey = 4;

    // Where the panels of a Gaussian are cut, in sigmas from its center
    private static readonly double[] Cuts = [-3.5, -1.2, 0.0, 1.2, 3.5];

    private double AlongAxes(ReadOnlySpan<double> velocity, ReadOnlySpan<double> gain, ReadOnlySpan<double> spread)
    {
        var axes = PositionAxes(out var variances);
        Span<double> mean = stackalloc double[3];
        Span<double> sigma = stackalloc double[3];
        Span<double> speed = stackalloc double[3];
        for (int k = 0; k < 3; k++)
        {
            sigma[k] = System.Math.Sqrt(variances[k]);
            for (int i = 0; i < 3; i++)
            {
                mean[k] += axes[3 * i + k] * _mean[i];
                speed[k] += axes[3 * i + k] * velocity[i];
            }
        }

        double nearest = NearestOnSphere(mean, variances);
        double reach = System.Math.Sqrt(nearest + Negligible);
        double constant = LogNormalization - System.Math.Log(sigma[0]) - System.Math.Log(sigma[1]) - System.Math.Log(sigma[2]);
        if (constant - 0.5 * nearest < -745.0)
        {
            return 0.0;
        }

        // The colatitudes, from the narrowest axis
        double low = System.Math.Max(-_radius, mean[2] - reach * sigma[2]), high = System.Math.Min(_radius, mean[2] + reach * sigma[2]);
        if (!(low < high))
        {
            return 0.0;
        }

        double from = System.Math.Acos(System.Math.Clamp(high / _radius, -1.0, 1.0)), to = System.Math.Acos(System.Math.Clamp(low / _radius, -1.0, 1.0));
        Span<double> colatitudes = stackalloc double[16];
        int count = 0;
        colatitudes[count++] = from;
        colatitudes[count++] = to;
        foreach (double cut in Cuts)
        {
            Cut(colatitudes, ref count, (mean[2] + cut * sigma[2]) / _radius, from, to);
        }

        // Where a ring touches the equator of the relative velocity
        double plane = System.Math.Sqrt(speed[0] * speed[0] + speed[1] * speed[1]), size = System.Math.Sqrt(plane * plane + speed[2] * speed[2]);
        if (size > 0.0)
        {
            Cut(colatitudes, ref count, plane / size, from, to);
            Cut(colatitudes, ref count, -plane / size, from, to);
        }

        colatitudes[..count].Sort();
        var (abscissas, weights) = GaussLegendre.Rule(_nodesPerPanel);
        Span<double> arcs = stackalloc double[40];
        double sum = 0.0;
        double equator = System.Math.Atan2(speed[1], speed[0]);
        for (int panel = 0; panel + 1 < count; panel++)
        {
            double half = 0.5 * (colatitudes[panel + 1] - colatitudes[panel]), middle = 0.5 * (colatitudes[panel + 1] + colatitudes[panel]);
            if (half <= 0.0)
            {
                continue;
            }

            for (int i = 0; i < _nodesPerPanel; i++)
            {
                var (across, along) = System.Math.SinCos(middle + half * abscissas[i]);
                double dz = (_radius * along - mean[2]) / sigma[2];
                sum += weights[i] * half * across * Ring(along, across, constant - 0.5 * dz * dz, constant - 0.5 * (nearest + Negligible),
                    mean, sigma, axes, arcs, plane > 0.0 ? -speed[2] * along / (plane * across) : 2.0, equator, velocity, gain, spread);
            }
        }

        return sum;
    }

    // The integral over the ring at a colatitude, cut where the density or the speed inwards changes
    private double Ring(double along, double across, double exponent, double least, ReadOnlySpan<double> mean, ReadOnlySpan<double> sigma,
        double[] axes, Span<double> arcs, double corner, double equator, ReadOnlySpan<double> velocity, ReadOnlySpan<double> gain,
        ReadOnlySpan<double> spread)
    {
        if (exponent < least)
        {
            return 0.0;
        }

        const double pi = System.Math.PI;
        double ring = _radius * across, reach = System.Math.Sqrt(2.0 * (exponent - least));
        int count = 0;
        arcs[count++] = -pi;
        arcs[count++] = -0.5 * pi;
        arcs[count++] = 0.0;
        arcs[count++] = 0.5 * pi;
        arcs[count++] = pi;
        if (System.Math.Abs(corner) < 1.0)
        {
            double angle = System.Math.Acos(corner);
            arcs[count++] = System.Math.IEEERemainder(equator + angle, 2.0 * pi);
            arcs[count++] = System.Math.IEEERemainder(equator - angle, 2.0 * pi);
        }

        for (int axis = 0; axis < 2; axis++)
        {
            for (int k = -1; k <= Cuts.Length; k++)
            {
                double value = (mean[axis] + (k < 0 ? -reach : k == Cuts.Length ? reach : Cuts[k]) * sigma[axis]) / ring;
                if (System.Math.Abs(value) >= 1.0)
                {
                    continue;
                }

                double angle = axis == 0 ? System.Math.Acos(value) : System.Math.Asin(value);
                arcs[count++] = angle;
                arcs[count++] = axis == 0 ? -angle : angle > 0.0 ? pi - angle : -pi - angle;
            }
        }

        arcs[..count].Sort();
        var (abscissas, weights) = GaussLegendre.Rule(_nodesPerPanel);
        double sum = 0.0;
        for (int arc = 0; arc + 1 < count; arc++)
        {
            double half = 0.5 * (arcs[arc + 1] - arcs[arc]), middle = 0.5 * (arcs[arc + 1] + arcs[arc]);
            var (sinMiddle, cosMiddle) = System.Math.SinCos(middle);
            if (half <= 0.0 || System.Math.Abs(ring * cosMiddle - mean[0]) > reach * sigma[0] ||
                System.Math.Abs(ring * sinMiddle - mean[1]) > reach * sigma[1])
            {
                continue;
            }

            for (int i = 0; i < _nodesPerPanel; i++)
            {
                var (sin, cos) = System.Math.SinCos(middle + half * abscissas[i]);
                double x = across * cos, y = across * sin;
                double dx = (_radius * x - mean[0]) / sigma[0], dy = (_radius * y - mean[1]) / sigma[1];
                double value = exponent - 0.5 * (dx * dx + dy * dy);
                if (value < least)
                {
                    continue;
                }

                sum += weights[i] * half * System.Math.Exp(value) * Inwards(axes[0] * x + axes[1] * y + axes[2] * along,
                    axes[3] * x + axes[4] * y + axes[5] * along, axes[6] * x + axes[7] * y + axes[8] * along, _radius, velocity, gain, spread);
            }
        }

        return sum;
    }

    private static void Cut(Span<double> colatitudes, ref int count, double cosine, double from, double to)
    {
        if (System.Math.Abs(cosine) < 1.0 && System.Math.Acos(cosine) is var angle && angle > from && angle < to)
        {
            colatitudes[count++] = angle;
        }
    }

    // The axes of the covariance of the relative position in columns, the widest first, by Jacobi's rotations
    private double[] PositionAxes(out double[] variances)
    {
        double[] a =
        [
            _covariance[0], _covariance[1], _covariance[2], _covariance[N], _covariance[N + 1], _covariance[N + 2], _covariance[2 * N],
            _covariance[2 * N + 1], _covariance[2 * N + 2]
        ];
        double[] v = [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0];
        for (int sweep = 0; sweep < 30; sweep++)
        {
            bool rotated = false;
            for (int p = 0; p < 2; p++)
            {
                for (int q = p + 1; q < 3; q++)
                {
                    double off = a[3 * p + q];
                    if (System.Math.Abs(off) <= 1.0e-16 * System.Math.Sqrt(System.Math.Abs(a[4 * p] * a[4 * q])))
                    {
                        continue;
                    }

                    rotated = true;
                    double theta = (a[4 * q] - a[4 * p]) / (2.0 * off);
                    double t = (theta >= 0.0 ? 1.0 : -1.0) / (System.Math.Abs(theta) + System.Math.Sqrt(theta * theta + 1.0));
                    double c = 1.0 / System.Math.Sqrt(t * t + 1.0), s = t * c;
                    for (int k = 0; k < 3; k++)
                    {
                        (a[3 * k + p], a[3 * k + q]) = (c * a[3 * k + p] - s * a[3 * k + q], s * a[3 * k + p] + c * a[3 * k + q]);
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        (a[3 * p + k], a[3 * q + k]) = (c * a[3 * p + k] - s * a[3 * q + k], s * a[3 * p + k] + c * a[3 * q + k]);
                        (v[3 * k + p], v[3 * k + q]) = (c * v[3 * k + p] - s * v[3 * k + q], s * v[3 * k + p] + c * v[3 * k + q]);
                    }
                }
            }

            if (!rotated)
            {
                break;
            }
        }

        int[] order = [0, 1, 2];
        Array.Sort(order, (i, j) => a[4 * j].CompareTo(a[4 * i]));
        double floor = SmallestSigma * _radius * SmallestSigma * _radius;
        variances = [System.Math.Max(a[4 * order[0]], floor), System.Math.Max(a[4 * order[1]], floor), System.Math.Max(a[4 * order[2]], floor)];
        var axes = new double[9];
        for (int i = 0; i < 3; i++)
        {
            for (int k = 0; k < 3; k++)
            {
                axes[3 * i + k] = v[3 * i + order[k]];
            }
        }

        return axes;
    }

    // The squared distance, in sigmas, of the point of the sphere the nearest in sigmas: r = μ / (1 + κ λ) of norm R, λ the
    // variances over the widest, found by the logarithm of s = 1 + κ > 0
    private double NearestOnSphere(ReadOnlySpan<double> mean, double[] variances)
    {
        double target = _radius * _radius, low = -690.0, high = 690.0;
        Span<double> nearest = stackalloc double[3];
        double Norm(double logarithm, ReadOnlySpan<double> m, Span<double> point)
        {
            double s = System.Math.Exp(logarithm), sum = 0.0;
            for (int i = 0; i < 3; i++)
            {
                double share = variances[i] / variances[0];
                point[i] = m[i] / (1.0 - share + s * share);
                sum += point[i] * point[i];
            }

            return sum;
        }

        // The norm falls as s grows
        for (int i = 0; i < 64; i++)
        {
            double middle = 0.5 * (low + high);
            if (Norm(middle, mean, nearest) > target)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        // A mean on the plane across the widest axis: what is missing to reach the sphere is along that axis
        double rest = target - Norm(high, mean, nearest);
        nearest[0] = System.Math.CopySign(System.Math.Sqrt(nearest[0] * nearest[0] + System.Math.Max(rest, 0.0)), mean[0]);
        double distance = 0.0;
        for (int i = 0; i < 3; i++)
        {
            distance += (nearest[i] - mean[i]) * (nearest[i] - mean[i]) / variances[i];
        }

        return distance;
    }

    /// <summary>The nodes and weights of Gauss and Legendre on [−1, 1], computed once.</summary>
    internal static class GaussLegendre
    {
        private static readonly Lazy<(double[] Abscissas, double[] Weights)>[] Rules = Build();

        internal static (double[] Abscissas, double[] Weights) Rule(int nodes) => Rules[nodes].Value;

        private static Lazy<(double[], double[])>[] Build()
        {
            var rules = new Lazy<(double[], double[])>[17];
            for (int i = 1; i < rules.Length; i++)
            {
                int nodes = i;
                rules[i] = new Lazy<(double[], double[])>(() => Compute(nodes));
            }

            return rules;
        }

        private static (double[], double[]) Compute(int nodes)
        {
            var abscissas = new double[nodes];
            var weights = new double[nodes];
            for (int i = 0; i < nodes; i++)
            {
                double z = System.Math.Cos(System.Math.PI * (i + 0.75) / (nodes + 0.5)), slope = 1.0;
                for (int iteration = 0; iteration < 100; iteration++)
                {
                    double last = 1.0, before = 0.0;
                    for (int j = 0; j < nodes; j++)
                    {
                        (last, before) = (((2 * j + 1) * z * last - j * before) / (j + 1), last);
                    }

                    slope = nodes * (z * last - before) / (z * z - 1.0);
                    double step = last / slope;
                    z -= step;
                    if (System.Math.Abs(step) < 1.0e-15)
                    {
                        break;
                    }
                }

                abscissas[i] = z;
                weights[i] = 2.0 / ((1.0 - z * z) * slope * slope);
            }

            return (abscissas, weights);
        }
    }
}
