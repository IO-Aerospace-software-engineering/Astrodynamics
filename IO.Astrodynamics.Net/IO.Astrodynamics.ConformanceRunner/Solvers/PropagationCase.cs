using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Tle = IO.Astrodynamics.OrbitalParameters.Tle;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// A propagation case of the conformance suite, built from the inputs shared by the <c>propagator</c> and <c>stm</c>
/// categories: the window, the spacecraft at its initial state, the bodies (the central body first), the
/// non-conservative forces and the step of the case (<c>step_size_s</c>).
/// </summary>
/// <remarks>
/// The model is that of spec.md section 12.1: the field of the table of <see cref="GeopotentialFieldCatalog"/> with the
/// model's constants on the whole field, at any degree of the file (degree 0 is the point mass of the model's GM), or no
/// field (<c>"none"</c>, degree 0); drag, about the Earth only, with NRLMSISE-00 at the constant space weather of the
/// case; SRP, about the Earth only, with the shadows of the case's <c>shadow_bodies</c>, which must be the bodies that
/// occult the Sun in the framework; the spacecraft of the case, required when drag or SRP is on. A case the framework
/// cannot compute as the suite specifies it is an <see cref="InvalidOperationException"/>, which the runner reports as
/// ERROR.
/// </remarks>
public sealed record PropagationCase(Window Window, Spacecraft Spacecraft, IReadOnlyList<CelestialItem> Bodies,
    bool Drag, bool SolarRadiationPressure, TimeSpan StepSize)
{
    /// <summary>
    /// Whether the case goes back in time: its <c>propagation_window</c> ends before it starts, at the epoch of its state
    /// (spec.md section 12.1). <see cref="Window"/> then runs from the end of the case to its start.
    /// </summary>
    public bool Backward { get; init; }

    /// <summary>
    /// The burn of the case, on the plan of <see cref="Spacecraft"/>: made between the start of the window and the date of
    /// the state, which is that of the object without it (spec.md section 12.1); null when the case has none.
    /// </summary>
    public DeltaVManeuver Burn { get; init; }

    /// <summary>The atmosphere model of the suite's drag (spec.md section 12.1).</summary>
    public const string DragModel = "NRLMSISE-00";

    /// <summary>The NAIF id of the spacecraft of a propagation case.</summary>
    public const int DefaultNaifId = -999;

    /// <summary>
    /// Builds the case of <paramref name="caseInput"/>, the geopotential model read from <paramref name="dataPath"/>.
    /// </summary>
    /// <param name="caseInput">The case.</param>
    /// <param name="dataPath">The directory of the field files.</param>
    /// <param name="naifId">The NAIF id of the spacecraft, so that the two objects of a conjunction are two spacecraft.</param>
    /// <param name="initialCovarianceRtn">The covariance of the initial state in its RTN (m, m/s), carried by the
    /// initial state in its frame (a pure rotation, <see cref="StateVector.RotateCovarianceFromRtn"/>); none when
    /// null.</param>
    /// <param name="hardBodyRadius">The hard-body radius of the spacecraft, m.</param>
    /// <param name="allowBackward">Whether a window that ends before it starts is a case (<see cref="Backward"/>), as in
    /// the <c>propagator</c> category; an <see cref="ArgumentException"/> otherwise.</param>
    /// <exception cref="InvalidOperationException">The case is not one the framework computes as spec.md section 12.1
    /// specifies it: an unknown field, the field of another body or a degree beyond its file, no field with a degree
    /// other than 0, drag or SRP about another body than the Earth, drag with another model, drag or SRP without the
    /// spacecraft, shadow bodies that are not the framework's occulters.</exception>
    /// <exception cref="ArgumentException">A force is neither <c>false</c> nor its definition (<c>true</c>, null), or
    /// a body is unknown.</exception>
    /// <exception cref="FormatException">An epoch is not a tagged epoch of spec.md section 3.</exception>
    public static PropagationCase Build(CaseInput caseInput, string dataPath, int naifId = DefaultNaifId,
        Matrix? initialCovarianceRtn = null, double hardBodyRadius = 0.0, bool allowBackward = false)
    {
        var inputs = InputParser.ParsePropagatorInputs(caseInput.Inputs);
        var frame = FrameMapper.Map(caseInput.Metadata.ReferenceFrame);
        var epoch = EpochParser.Parse(inputs.Epoch);
        var centralNaif = BodyResolver.ResolveNaif(inputs.CentralBody);

        // The field of the table of spec.md section 12.1, its GM and radius on the whole field, central term included,
        // as GMAT applies the header of a .cof, at every degree of the file, 0 included: the GM of the model is that of the
        // body; without a field ("none" and 0), the central body is a point mass with its kernel GM
        GeopotentialModelParameters geoParams = null;
        var gm = BodyResolver.KernelGm(centralNaif);
        if (string.Equals(inputs.GeopotentialModel, GeopotentialFieldCatalog.None, StringComparison.OrdinalIgnoreCase))
        {
            if (inputs.GeopotentialDegree != 0)
            {
                throw new InvalidOperationException(
                    $"The case has no field (geopotential_model \"{inputs.GeopotentialModel}\") and the degree {inputs.GeopotentialDegree}: spec.md section 12.1 takes \"none\" with degree 0 only.");
            }
        }
        else
        {
            var field = GeopotentialFieldCatalog.Resolve(inputs.GeopotentialModel, centralNaif.NaifId);
            geoParams = field.Parameters(dataPath, inputs.GeopotentialDegree);
            gm = field.GravitationalParameter;
        }

        var centralBody = new CelestialBody(centralNaif, frame, epoch, geoParams, DragAtmosphere(inputs.ForceModel.Drag, centralNaif),
            gravitationalParameter: gm);

        // Build initial state vector
        var sv = BuildStateVector(inputs.Orbit, centralBody, epoch, frame);
        if (initialCovarianceRtn is { } covarianceRtn)
        {
            sv = new StateVector(sv.Position, sv.Velocity, sv.Observer, sv.Epoch, sv.Frame, sv.RotateCovarianceFromRtn(covarianceRtn));
        }

        // Propagation window: its end may carry up to 7 decimals (spec.md section 3)
        var windowStart = EpochParser.Parse(inputs.PropagationWindow.Start);
        var windowEnd = EpochParser.ParseWindowEnd(inputs.PropagationWindow.End);
        var backward = allowBackward && windowEnd < windowStart;
        var propWindow = backward ? new Window(windowEnd, windowStart) : new Window(windowStart, windowEnd);

        // Build bodies list: central body + perturbation bodies
        var bodies = new List<CelestialItem> { centralBody };
        foreach (var bodyName in inputs.PerturbationBodies)
        {
            bodies.Add(BodyResolver.ResolveCelestialItem(bodyName));
        }

        if (inputs.ForceModel.Srp != null)
        {
            AboutTheEarthOnly("SRP", centralNaif);
            CheckShadowBodies(inputs.ForceModel.Srp.ShadowBodies, bodies);
        }

        var spacecraft = BuildSpacecraft(inputs, sv, naifId, hardBodyRadius);
        return new PropagationCase(propWindow, spacecraft, bodies, inputs.ForceModel.Drag != null, inputs.ForceModel.Srp != null,
            TimeSpan.FromSeconds(inputs.StepSizeS)) { Backward = backward, Burn = PlanBurn(inputs, spacecraft) };
    }

    // The burn of the case as the plan of the spacecraft (spec.md section 12.1). The mass of the suite does not change; the
    // framework's does, by the fuel of the burn, which nothing reads in a case without drag or SRP
    private static DeltaVManeuver PlanBurn(PropagatorInputs inputs, Spacecraft spacecraft)
    {
        if (inputs.Burn == null)
        {
            return null;
        }

        if (inputs.ForceModel.Drag != null || inputs.ForceModel.Srp != null)
        {
            throw new InvalidOperationException(
                "The case has a burn with drag or SRP: spec.md section 12.1 gives a burn no change of mass, which these forces read.");
        }

        var tank = new FuelTank("ConformanceTank", 10.0, 10.0);
        spacecraft.AddFuelTank(tank);
        spacecraft.AddEngine(new Engine("ConformanceEngine", 300.0, 1.0, tank));
        var deltaV = inputs.Burn.DeltaVKmS;
        var burn = new DeltaVManeuver(EpochParser.Parse(inputs.Burn.Epoch),
            new Vector3(UnitConversion.KmSToMS(deltaV[0]), UnitConversion.KmSToMS(deltaV[1]), UnitConversion.KmSToMS(deltaV[2])),
            DeltaVAxes.Icrf);
        spacecraft.SetManeuvers(burn);
        return burn;
    }

    /// <summary>
    /// The bodies that occult the Sun in the framework's solar radiation pressure: every <see cref="CelestialBody"/> of
    /// the bodies of the propagation but the Sun, by NAIF id (<c>CentralBodyPropagator</c> builds its
    /// <c>SolarRadiationPressure</c> with them; a barycentre is no <see cref="CelestialBody"/>).
    /// </summary>
    internal static IReadOnlySet<int> Occulters(IEnumerable<CelestialItem> bodies)
    {
        return bodies.OfType<CelestialBody>().Select(b => b.NaifId).Where(id => id != Stars.Sun.NaifId).ToHashSet();
    }

    // NRLMSISE-00 at the constant space weather of the case (spec.md section 12.1), with every switch on: switch 9 = 1
    // uses the daily Ap alone; about the Earth only
    private static IAtmosphericModel DragAtmosphere(DragInputs drag, NaifObject centralBody)
    {
        if (drag == null)
        {
            return null;
        }

        AboutTheEarthOnly("drag", centralBody);
        if (drag.Model != DragModel)
        {
            throw new InvalidOperationException(
                $"The drag model '{drag.Model}' is not the suite's: spec.md section 12.1 specifies {DragModel}.");
        }

        return new Nrlmsise00Model(NrlmsiseFlags.CreateStandard(),
            new SpaceWeather { F107 = drag.F107Sfu, F107A = drag.F107aSfu, Ap = drag.Ap });
    }

    // Drag and SRP are modelled about the Earth only (spec.md section 12.1)
    private static void AboutTheEarthOnly(string force, NaifObject centralBody)
    {
        if (centralBody.NaifId != PlanetsAndMoons.Earth.NaifId)
        {
            throw new InvalidOperationException(
                $"The case has {force} about {centralBody.Name}: spec.md section 12.1 models {force} about the Earth only.");
        }
    }

    // The case's shadow bodies must be the framework's occulters: the framework takes them from the bodies of the
    // propagation, and offers no other choice
    private static void CheckShadowBodies(IReadOnlyList<string> shadowBodies, IEnumerable<CelestialItem> bodies)
    {
        var shadows = shadowBodies.Select(name => BodyResolver.ResolveNaif(name).NaifId).ToHashSet();
        var occulters = Occulters(bodies);
        if (!shadows.SetEquals(occulters))
        {
            throw new InvalidOperationException(
                $"The case's shadow bodies ({string.Join(", ", shadowBodies)}) are not the bodies that occult the Sun in the framework, " +
                $"every celestial body of the propagation but the Sun (NAIF {string.Join(", ", occulters.Order())}).");
        }
    }

    // The spacecraft of the case, normative for drag and SRP (spec.md section 12.1); without either, a case may give
    // none, and the spacecraft does not matter
    private static Spacecraft BuildSpacecraft(PropagatorInputs inputs, StateVector sv, int naifId, double hardBodyRadius)
    {
        if (inputs.Spacecraft == null && (inputs.ForceModel.Drag != null || inputs.ForceModel.Srp != null))
        {
            throw new InvalidOperationException(
                "The case has drag or SRP and no spacecraft: its mass, area and coefficients are inputs of these forces (spec.md section 12.1).");
        }

        var clock = new Clock(naifId == DefaultNaifId ? "ConfClk" : $"ConfClk{-naifId}", 256);
        double mass = inputs.Spacecraft?.MassKg ?? 100.0;
        double maxMass = inputs.Spacecraft?.MaxMassKg ?? mass * 10.0;
        double area = inputs.Spacecraft?.SectionalAreaM2 ?? 1.0;
        double cd = inputs.Spacecraft?.DragCoefficient ?? 2.2;
        double cr = inputs.Spacecraft?.RadiationPressureCoefficient ?? 1.0;
        return new Spacecraft(naifId, naifId == DefaultNaifId ? "ConformanceTestSC" : $"ConformanceTestSC{-naifId}", mass, sv, maxMass, clock,
            sectionalArea: area, dragCoefficient: cd, solarRadiationCoefficient: cr, hardBodyRadius: hardBodyRadius);
    }

    /// <summary>The state of an orbit of the inputs (<see cref="InputParser.ParseOrbit"/>) at its epoch, about <paramref name="observer"/>.</summary>
    internal static StateVector BuildStateVector(object orbit, CelestialBody observer, Time epoch, Frame frame)
    {
        if (orbit is KeplerianOrbit kep)
        {
            var ke = new KeplerianElements(
                UnitConversion.KmToM(kep.AKm),
                kep.E,
                UnitConversion.DegToRad(kep.IDeg),
                UnitConversion.DegToRad(kep.RaanDeg),
                UnitConversion.DegToRad(kep.ArgpDeg),
                UnitConversion.DegToRad(kep.MaDeg),
                observer,
                epoch,
                frame);
            return ke.ToStateVector();
        }

        if (orbit is StateVectorOrbit svo)
        {
            return new StateVector(
                new Vector3(UnitConversion.KmToM(svo.PositionKm[0]), UnitConversion.KmToM(svo.PositionKm[1]), UnitConversion.KmToM(svo.PositionKm[2])),
                new Vector3(UnitConversion.KmSToMS(svo.VelocityKmS[0]), UnitConversion.KmSToMS(svo.VelocityKmS[1]), UnitConversion.KmSToMS(svo.VelocityKmS[2])),
                observer,
                epoch,
                frame);
        }

        if (orbit is TleOrbit tleOrbit)
        {
            var tle = new Tle(tleOrbit.Name, tleOrbit.Line1, tleOrbit.Line2);
            var osculatingIcrf = tle.ToStateVector().ToFrame(frame).ToStateVector();
            return new StateVector(osculatingIcrf.Position, osculatingIcrf.Velocity,
                observer, osculatingIcrf.Epoch, frame);
        }

        throw new ArgumentException("Unknown orbit type");
    }
}