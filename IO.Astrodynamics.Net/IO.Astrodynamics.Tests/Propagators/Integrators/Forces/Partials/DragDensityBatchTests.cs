// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators.Integrators.Forces.Partials;

/// <summary>
/// The drag partials with NRLMSISE-00 take the density at the origin and the four altitudes of the derivative in altitude
/// in one call of the model (#956): the same doubles as one call per density, in every branch of the gradient.
/// </summary>
public class DragDensityBatchTests : IClassFixture<PartialsTestCases>
{
    private readonly PartialsTestCases _cases;

    public DragDensityBatchTests(PartialsTestCases cases)
    {
        _cases = cases;
    }

    public static TheoryData<string> Weathers => new() { "Ap 4", "Ap 15", "switch 9 at -1" };

    [Theory]
    [MemberData(nameof(Weathers))]
    public void Partials_WithTheBatchedDensities_AreThoseOfSingleDensities_BitForBit(string weather)
    {
        // Arrange: one drag on NRLMSISE-00, which takes several altitudes in one call, one on the same model seen
        // through its single density only
        var (batched, single) = Drags(weather);
        foreach (var state in States(batched))
        {
            var rotation = batched.BodyFixedRotation(state);
            var context = ForceEvaluationContext.FromSpacecraft(PartialsTestCases.Spacecraft(state));

            // Act
            Span<double> batchedGradient = stackalloc double[3];
            Span<double> singleGradient = stackalloc double[3];
            batched.DensityGradient(state.Position, rotation, state.Epoch, batchedGradient);
            single.DensityGradient(state.Position, rotation, state.Epoch, singleGradient);
            var batchedBlocks = new double[18];
            var singleBlocks = new double[18];
            batched.AccumulateStatePartials(state, context, batchedBlocks.AsSpan(0, 9), batchedBlocks.AsSpan(9, 9));
            single.AccumulateStatePartials(state, context, singleBlocks.AsSpan(0, 9), singleBlocks.AsSpan(9, 9));

            // Assert
            AssertSameBits(singleGradient, batchedGradient);
            AssertSameBits(singleBlocks, batchedBlocks);
            AssertSameBits(single.DensityAltitudeDerivative(state.Position, rotation, state.Epoch),
                batched.DensityAltitudeDerivative(state.Position, rotation, state.Epoch));
        }
    }

    private (AtmosphericDrag Batched, AtmosphericDrag Single) Drags(string weather)
    {
        var (flags, spaceWeather) = weather switch
        {
            "Ap 4" => (NrlmsiseFlags.CreateStandard(), SpaceWeather.Nominal),
            "Ap 15" => (NrlmsiseFlags.CreateStandard(), SpaceWeather.SolarMaximum),
            _ => (SwitchNine(), new SpaceWeather
            {
                F107 = 180.0, F107A = 160.0, Ap = 15.0,
                ApArray = new ApArray { A = new[] { 15.0, 7.0, 22.0, 39.0, 12.0, 9.0, 5.0 } }
            })
        };
        var spacecraft = PartialsTestCases.Spacecraft(PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth));
        var batched = new AtmosphericDrag(spacecraft, _cases.Earth, new Nrlmsise00Model(flags, spaceWeather));
        var copy = new NrlmsiseFlags();
        flags.Switches.CopyTo(copy.Switches, 0);
        var single = new AtmosphericDrag(spacecraft, _cases.Earth,
            new SingleDensity(new Nrlmsise00Model(copy, spaceWeather)));
        return (batched, single);
    }

    private static NrlmsiseFlags SwitchNine()
    {
        var flags = NrlmsiseFlags.CreateStandard();
        flags.Switches[9] = -1;
        return flags;
    }

    // States at geodetic altitudes across 72.5 km, za (123.435 km), the mixing cutoffs (the one-sided branches of #413,
    // whose stencils straddle them) and 300 km, at four latitudes, the equator with both signs of zero, and near the
    // polar axis (the Cartesian branch), at three epochs
    private IEnumerable<StateVector> States(AtmosphericDrag drag)
    {
        var leo = PartialsTestCases.State(PartialsTestCases.Leo400, _cases.Earth);
        foreach (double hours in new[] { 0.0, 7.3, 15.9 })
        {
            var epoch = leo.Epoch.AddHours(hours);
            var probe = new StateVector(leo.Position, leo.Velocity, _cases.Earth, epoch, Frames.Frame.ICRF);
            var toFrame = drag.BodyFixedRotation(probe)!.Value.Conjugate();
            foreach (double latitude in new[] { 0.0, -0.0, 0.6, -1.2 })
            {
                foreach (double altitude in new[]
                         { 60e3, 72.49e3, 72.5e3, 72.52e3, 100e3, 123.435e3, 159.99e3, 160.0e3, 200.01e3, 250e3,
                             300.01e3, 320e3, 400e3, 450e3, 800e3 })
                {
                    var bodyFixed = new IO.Astrodynamics.Coordinates.Planetodetic(1.1, latitude, altitude).ToCartesianCoordinates(_cases.Earth);
                    yield return new StateVector(bodyFixed.Rotate(toFrame), leo.Velocity, _cases.Earth, epoch,
                        Frames.Frame.ICRF);
                }
            }

            yield return new StateVector(new Vector3(30.0, 40.0, 6756752.0).Rotate(toFrame), leo.Velocity,
                _cases.Earth, epoch, Frames.Frame.ICRF);
        }
    }

    private static void AssertSameBits(ReadOnlySpan<double> expected, ReadOnlySpan<double> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertSameBits(expected[i], actual[i]);
        }
    }

    private static void AssertSameBits(double expected, double actual)
    {
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }

    /// <summary>NRLMSISE-00 seen through its single density and its discontinuities only.</summary>
    private sealed class SingleDensity : IAtmosphericModel, IGeodeticDensityModel, IDensityDiscontinuities
    {
        private readonly Nrlmsise00Model _model;

        public SingleDensity(Nrlmsise00Model model)
        {
            _model = model;
        }

        public IO.Astrodynamics.Atmosphere.Atmosphere GetAtmosphere(IAtmosphericContext context) =>
            _model.GetAtmosphere(context);

        public double GetTemperature(IAtmosphericContext context) => _model.GetTemperature(context);

        public double GetPressure(IAtmosphericContext context) => _model.GetPressure(context);

        public double GetDensity(IAtmosphericContext context) => _model.GetDensity(context);

        public double GetDensity(double altitude, double geodeticLatitude, double geodeticLongitude, in TimeSystem.Time epoch) =>
            ((IGeodeticDensityModel)_model).GetDensity(altitude, geodeticLatitude, geodeticLongitude, epoch);

        public ReadOnlySpan<double> DensityDiscontinuities => ((IDensityDiscontinuities)_model).DensityDiscontinuities;

        public int DensityInterval(double altitude) => ((IDensityDiscontinuities)_model).DensityInterval(altitude);
    }
}
