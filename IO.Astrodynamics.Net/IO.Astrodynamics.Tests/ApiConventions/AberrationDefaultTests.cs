// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace IO.Astrodynamics.Tests.ApiConventions;

/// <summary>
/// The default aberration of the public readers (#1012, design PR #1026, decided by S. Guillet, 2026-12-18): every
/// public parameter of type <see cref="Aberration"/> is optional with <see cref="Aberration.None"/> as its default
/// (choice A), but those of the closed list below, each with the decision that keeps it (B: <c>IsOcculted</c> and
/// <c>ShadowFraction</c> keep <see cref="Aberration.LT"/>; D: the planetocentric <c>SubObserverPoint</c> keeps its
/// aberration required; E: the raw <see cref="SpiceApi"/> members and <c>IDataProvider</c> stay out of the rule), and
/// every override or implementation declares the default of the member it overrides or implements (choice F), since C#
/// takes the default of the static type of the call. See <c>docs/reference/enumerations.md#the-default-aberration</c>.
/// </summary>
public class AberrationDefaultTests
{
    // The parameters outside the rule, keyed by PublicSurface.ParameterKey, with the default they keep (null: required)
    private static readonly Dictionary<string, Aberration?> Exceptions = new(StringComparer.Ordinal)
    {
        // B: the eclipse geometry is the light seen at the observer, LT kept (the Sun moves 6.5 km in its light time,
        // the Moon's shadow 38 km; tools/eclipse_light_time_reference)
        ["IO.Astrodynamics.Body.CelestialItem.IsOcculted(CelestialItem, OrbitalParameters, Aberration):aberration"] = Aberration.LT,
        ["IO.Astrodynamics.Body.CelestialItem.ShadowFraction(CelestialItem, OrbitalParameters, Aberration):aberration"] = Aberration.LT,
        // D: a default would make SubObserverPoint(target, epoch) the planetocentric point and hide the extension of #996,
        // whose method is required
        ["IO.Astrodynamics.Body.CelestialItem.SubObserverPoint(CelestialBody, in Time, Aberration):aberration"] = null,
        ["IO.Astrodynamics.Body.CelestialItem.SubObserverPoint(in Vector3, in Time, Aberration):aberration"] = null,
        ["IO.Astrodynamics.Surface.Site.SubObserverPoint(CelestialBody, in Time, Aberration):aberration"] = null,
        // E: the raw SPICE calls and the provider seam say every argument
        ["IO.Astrodynamics.DataProvider.IDataProvider.GetEphemeris(in Time, ILocalizable, ILocalizable, Frame, Aberration):aberration"] = null,
        ["IO.Astrodynamics.DataProvider.MemoryDataProvider.GetEphemeris(in Time, ILocalizable, ILocalizable, Frame, Aberration):aberration"] = null,
        ["IO.Astrodynamics.DataProvider.SpiceDataProvider.GetEphemeris(in Time, ILocalizable, ILocalizable, Frame, Aberration):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsOnDistanceConstraint(Window, int, int, RelationalOperator, double, Aberration, TimeSpan):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsOnOccultationConstraint(Window, int, int, ShapeType, int, ShapeType, OccultationType, Aberration, TimeSpan):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsOnOccultationConstraint(Window, int, int, ShapeType, int, ShapeType, OccultationType, Aberration, TimeSpan, Frame, Frame):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsOnCoordinateConstraint(Window, int, int, Frame, CoordinateSystem, Coordinate, RelationalOperator, double, double, Aberration, TimeSpan):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsOnIlluminationConstraint(Window, int, int, Frame, Planetodetic, IlluminationAngle, RelationalOperator, double, double, Aberration, TimeSpan, int, string):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.FindWindowsInFieldOfViewConstraint(Window, int, int, int, Frame, ShapeType, Aberration, TimeSpan):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.ReadEphemeris(Window, int, int, Frame, Aberration, TimeSpan):aberration"] = null,
        ["IO.Astrodynamics.SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration):aberration"] = null,
    };

    private static IEnumerable<(MethodBase Method, ParameterInfo Parameter)> AberrationParameters() =>
        PublicSurface.Types.SelectMany(PublicSurface.MethodsAndConstructors)
            .SelectMany(m => m.GetParameters().Where(p => p.ParameterType == typeof(Aberration)).Select(p => (m, p)));

    private static Aberration? DefaultOf(ParameterInfo parameter) =>
        parameter.HasDefaultValue ? (Aberration)Convert.ToInt32(parameter.DefaultValue) : null;

    [Fact]
    public void EveryAberrationIsNoneByDefaultButTheDecidedExceptions()
    {
        var violations = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (method, parameter) in AberrationParameters())
        {
            var key = PublicSurface.ParameterKey(method, parameter);
            seen.Add(key);
            var actual = DefaultOf(parameter);
            var expected = Exceptions.TryGetValue(key, out var kept) ? kept : Aberration.None;
            if (actual != expected)
            {
                violations.Add($"{key}: {(actual?.ToString() ?? "required")}, expected {(expected?.ToString() ?? "required")}");
            }
        }

        // An exception no longer on the surface is stale
        violations.AddRange(Exceptions.Keys.Where(k => !seen.Contains(k)).Select(k => $"{k}: stale exception"));
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void EveryOverrideAndImplementationDeclaresTheDefaultOfItsBase()
    {
        var violations = new List<string>();
        foreach (var type in PublicSurface.Types)
        {
            foreach (var method in type.GetMethods(PublicSurface.Declared).Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(Aberration))))
            {
                foreach (var baseMethod in BaseMembers(method))
                {
                    var parameters = method.GetParameters();
                    var baseParameters = baseMethod.GetParameters();
                    for (int i = 0; i < parameters.Length; i++)
                    {
                        if (parameters[i].ParameterType == typeof(Aberration) && DefaultOf(parameters[i]) != DefaultOf(baseParameters[i]))
                        {
                            violations.Add($"{PublicSurface.ParameterKey(method, parameters[i])}: {DefaultOf(parameters[i])?.ToString() ?? "required"}, " +
                                           $"{PublicSurface.Signature(baseMethod)} declares {DefaultOf(baseParameters[i])?.ToString() ?? "required"}");
                        }
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    // The virtual member a method overrides, and the interface members it implements
    private static IEnumerable<MethodInfo> BaseMembers(MethodInfo method)
    {
        var baseDefinition = method.GetBaseDefinition();
        if (baseDefinition != method)
        {
            yield return baseDefinition;
        }

        var type = method.DeclaringType!;
        if (type.IsInterface)
        {
            yield break;
        }

        foreach (var contract in type.GetInterfaces())
        {
            var map = type.GetInterfaceMap(contract);
            for (int i = 0; i < map.TargetMethods.Length; i++)
            {
                if (map.TargetMethods[i] == method)
                {
                    yield return map.InterfaceMethods[i];
                }
            }
        }
    }
}
