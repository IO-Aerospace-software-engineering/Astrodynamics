using System.Collections.Generic;
using System.Linq;
using Cocona;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.CLI.Cli;
using IO.Astrodynamics.CLI.Commands.Parameters;

namespace IO.Astrodynamics.CLI.Commands;

[CliHelp.HideCatchAllArgument]
public class EphemerisCommand
{
    internal const string ObjectDescription = "a NAIF identifier (399, -1000) or a name SPICE knows, built in or given by the loaded kernels (EARTH, DSS-13)";

    [Command("ephemeris", Description = "The states of a target relative to an observer over a window, as state vectors, Keplerian or equinoctial elements")]
    public int Ephemeris(
        [Argument("target", Description = "Target: " + ObjectDescription)]
        string target,
        [Argument("observer", Description = "Observer: " + ObjectDescription)]
        string observer,
        KernelOptions kernels,
        WindowOptions window,
        RowLimitOptions rows,
        AberrationOptions aberration,
        TimeScaleOptions timeScale,
        OutputOptions output,
        [Option("frame", ValueName = "frame", Description = "Frame of the states: ICRF (written J2000) or a frame of the library or of the loaded kernels")]
        string frame = "ICRF",
        [Option("as", ValueName = "state|keplerian|equinoctial", Description = "Kind of the states written: state, keplerian or equinoctial")]
        string @as = "state",
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(output.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var format = CliOutput.Format(output.Format, tabular: true);
            var kind = CliValues.Choice(@as, "--as", "state", "keplerian", "equinoctial");
            var searchWindow = CliValues.Window(window.Begin, window.End);
            var step = CliValues.Step(window.Step, "--step");
            var maximumRows = CliRows.Maximum(rows.MaxRows);
            var correction = CliValues.Enumeration<Aberration>(aberration.Aberration, "--aberration");
            var scale = CliValues.TimeScale(timeScale.TimeScale, searchWindow.StartDate.Scale);

            // The rows counted before any kernel is read (#1043)
            CliRows.Require(searchWindow, step, maximumRows);

            CliKernels.Load(kernels.Kernels);
            var targetId = CliValues.Object(target, "target");
            var targetObject = Helpers.CreateLocalizable(targetId, target, "target", searchWindow.StartDate);
            var observerId = CliValues.Object(observer, "observer");
            var observerObject = Helpers.CreateLocalizable(observerId, observer, "observer", searchWindow.StartDate);
            CliContext.ReadsEphemerides(searchWindow.StartDate, targetId, observerId);
            var outputFrame = CliValues.Frame(frame, "--frame");

            // Elements are those of the two-body motion about the observer, which needs its GM; a state does not (#863)
            if (kind != "state")
            {
                Helpers.RequireGravitationalParameter(observerObject, observer,
                    $"the conversion of the states to {(kind == "keplerian" ? "Keplerian" : "equinoctial")} elements about the observer", $"--as {kind}",
                    "Read the elements relative to a body with a GM, or write the states with --as state.");
            }

            // The rows written as they are read, in batches (#1043): the epochs of the library's window read, the points of
            // Window.Sample, each read as that read reads it, so every row is bit for bit the one of the whole window read
            // before, the memory stays bounded, and a reader that closes the output (head) ends the run
            IEnumerable<OrbitalParameters.OrbitalParameters> orbits = CliRows.InBatches(searchWindow.Sample(step)
                .Select(epoch => targetObject.GetEphemeris(epoch, observerObject, outputFrame, correction))
                .Select(x => CliTime.Relabel(x, scale))
                .Select(x => kind switch
                {
                    "keplerian" => x.ToKeplerianElements(),
                    "equinoctial" => x.ToEquinoctial(),
                    _ => x
                }));

            if (format == OutputFormat.Csv)
            {
                CliOutput.WriteCsv(CliContext.Out, kind switch
                {
                    "keplerian" => CliOutput.KeplerianHeader,
                    "equinoctial" => CliOutput.EquinoctialHeader,
                    _ => CliOutput.StateHeader
                }, orbits.Select(CliOutput.Orbit));
                return;
            }

            foreach (var orbit in orbits)
            {
                CliContext.Out.WriteLine(orbit.ToString());
            }
        });
    }

    [Command("sub-point", Description = "The sub-observer point of an object on a celestial body, in planetocentric, planetodetic or planetocentric cartesian coordinates")]
    public int SubPoint(
        [Argument("object", Description = "Object projected, a celestial body or a spacecraft: " + ObjectDescription)]
        string @object,
        [Argument("body", Description = "Celestial body onto which the object is projected: " + ObjectDescription)]
        string body,
        KernelOptions kernels,
        EarthOrientationOptions earthOrientation,
        EpochOptions epoch,
        AberrationOptions aberration,
        OutputOptions output,
        [Option("as", ValueName = "planetocentric|planetodetic|cartesian", Description = "Coordinates written: planetocentric, planetodetic, or the planetocentric cartesian position on the surface")]
        string @as = "planetocentric",
        [Option("datum", ValueName = "body|shape|wgs84|grs80", Description = "Datum of the planetodetic coordinates: the body's geodetic datum (WGS84 for the Earth), its radii, WGS84 or GRS80")]
        string datum = "body",
        [Option("method", ValueName = "intercept|near-point", Description = "Point: intercept, the coordinates of the object read from the body (the line to its centre); near-point, the point of the body's ellipsoid nearest the object as CSPICE's subpnt_c computes it, its light time included")]
        string method = "intercept",
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(output.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var format = CliOutput.Format(output.Format, tabular: false);
            var kind = CliValues.Choice(@as, "--as", "planetocentric", "planetodetic", "cartesian");
            var point = CliValues.Choice(method, "--method", "intercept", "near-point");
            CelestialBody shapeBody = null;
            var geodeticDatum = CliValues.Datum(datum, "--datum", () => ReferenceEllipsoid.Of(shapeBody));
            if (!string.Equals(datum?.Trim(), "body", System.StringComparison.OrdinalIgnoreCase) && kind != "planetodetic")
            {
                throw new CliInputException("--datum: the datum applies to the planetodetic coordinates, --as planetodetic.");
            }
            var at = CliValues.Epoch(epoch.Epoch, "--epoch");
            var correction = CliValues.Enumeration<Aberration>(aberration.Aberration, "--aberration");
            CliEarthOrientation.Set(earthOrientation.Eop);

            CliKernels.Load(kernels.Kernels);
            var objectId = CliValues.Object(@object, "object");

            // A site has no sub-observer point (#681). A site by the library's rule (SpiceApi.IsSiteOfNamedBody); NOTO and
            // NEW NORCIA, of no body SPICE names, are objects of the kernels and projected (#750)
            if (SpiceApi.IsSiteOfNamedBody(objectId))
            {
                throw new CliInputException(
                    $"object: sub-point projects a celestial body or a spacecraft; {@object} is a site.");
            }

            var celestialItem = Helpers.CreateCelestialItem(objectId, @object, "object", at, Helpers.ProjectedObjectRemedy);
            var celestialBody = Helpers.CreateCelestialBody(CliValues.Object(body, "body"), body, "body");
            // The body is a celestial body, which a barycentre cannot replace (#1044)
            CliContext.ReadsEphemerides(at, objectId);
            if (point == "near-point")
            {
                // The point of subpnt_c's NEAR POINT/ELLIPSOID, its coordinates on the datum (#996)
                shapeBody = celestialBody;
                var nearPoint = celestialItem.SubObserverPoint(celestialBody, at, SubPointMethod.NearPoint, correction, geodeticDatum());
                switch (kind)
                {
                    case "cartesian":
                        Write(format, nearPoint.Position.ToString(), CliOutput.Cartesian(nearPoint.Position));
                        break;
                    case "planetodetic":
                        Write(format, nearPoint.Planetodetic.ToString(), CliOutput.Planetodetic(nearPoint.Planetodetic));
                        break;
                    default:
                        Write(format, nearPoint.Planetocentric.ToString(), CliOutput.Planetocentric(nearPoint.Planetocentric));
                        break;
                }

                return;
            }

            var planetocentric = celestialItem.SubObserverPoint(celestialBody, at, correction);

            switch (kind)
            {
                case "cartesian":
                    var position = planetocentric.ToCartesianCoordinates().Normalize() * planetocentric.RadiusFromPlanetocentricLatitude(celestialBody);
                    Write(format, position.ToString(), CliOutput.Cartesian(position));
                    break;
                case "planetodetic":
                    shapeBody = celestialBody;
                    var planetodetic = planetocentric.ToPlanetodetic(celestialBody, geodeticDatum());
                    Write(format, planetodetic.ToString(), CliOutput.Planetodetic(planetodetic));
                    break;
                default:
                    Write(format, planetocentric.ToString(), CliOutput.Planetocentric(planetocentric));
                    break;
            }
        });
    }

    [Command("angular-separation", Description = "The angle between two objects seen from an observer, in rad")]
    public int AngularSeparation(
        [Argument("observer", Description = "Observer: " + ObjectDescription)]
        string observer,
        [Argument("first", Description = "First object: " + ObjectDescription)]
        string first,
        [Argument("second", Description = "Second object: " + ObjectDescription)]
        string second,
        KernelOptions kernels,
        EpochOptions epoch,
        AberrationOptions aberration,
        OutputOptions output,
        [Argument(CliValues.Unexpected, Description = "Nothing: a value with spaces is quoted, everything but the objects is an option")]
        string[] unexpected = null)
    {
        return CliContext.Execute(output.Verbose, () =>
        {
            CliValues.NoMore(unexpected);
            var format = CliOutput.Format(output.Format, tabular: false);
            var at = CliValues.Epoch(epoch.Epoch, "--epoch");
            var correction = CliValues.Enumeration<Aberration>(aberration.Aberration, "--aberration");

            CliKernels.Load(kernels.Kernels);
            var observerId = CliValues.Object(observer, "observer");
            var observerObject = Helpers.CreateLocalizable(observerId, observer, "observer", at);
            var firstId = CliValues.Object(first, "first");
            var firstObject = Helpers.CreateLocalizable(firstId, first, "first", at);
            var secondId = CliValues.Object(second, "second");
            var secondObject = Helpers.CreateLocalizable(secondId, second, "second", at);
            CliContext.ReadsEphemerides(at, observerId, firstId, secondId);

            var angle = observerObject.AngularSeparation(at, firstObject, secondObject, correction);
            Write(format, CliOutput.Real(angle), [new CliOutput.Field("angle_rad", angle)]);
        });
    }

    /// <summary>Writes a record: its text, or its fields in json.</summary>
    internal static void Write(OutputFormat format, string text, IReadOnlyList<CliOutput.Field> fields)
    {
        if (format == OutputFormat.Json)
        {
            CliOutput.WriteJson(CliContext.Out, fields);
        }
        else
        {
            CliContext.Out.WriteLine(text);
        }
    }
}
