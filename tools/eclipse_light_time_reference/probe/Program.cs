// The contacts of CelestialItem.IsOcculted and the values of ShadowFraction with Aberration.LT (their default) and
// Aberration.None, for the design of #1012 (choice B). Run from this directory: dotnet run -c Release
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

SpiceApi.Instance.LoadKernels(new DirectoryInfo(Path.GetFullPath("../../../IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem")));
var sun = Stars.SunBody;
var earth = PlanetsAndMoons.EarthBody;
var moon = PlanetsAndMoons.MoonBody;

// The contacts of the occultation of the Sun by a front body seen from a state, by bisection to 1e-9 s of IsOcculted
// stepped every 10 s with LT; the None contact searched 120 s on each side.
void Contacts(string name, CelestialItem front, Func<double, OrbitalParameters> from, Time t0, double seconds)
{
    double Root(Func<double, bool> f, double lo, double hi)
    {
        bool flo = f(lo);
        for (int i = 0; i < 60; i++)
        {
            var m = 0.5 * (lo + hi);
            if (f(m) == flo) lo = m; else hi = m;
        }

        return 0.5 * (lo + hi);
    }

    OccultationType Occ(double s, Aberration ab) => sun.IsOcculted(front, from(s), ab) ?? OccultationType.None;
    const double step = 10.0;
    double maxDt = 0.0, maxDf = 0.0;
    int count = 0;
    Console.WriteLine(name);
    for (double s = 0.0; s < seconds; s += step)
    {
        foreach (var full in new[] { false, true })
        {
            Func<double, Aberration, bool> f = full ? (x, ab) => Occ(x, ab) == OccultationType.Full : (x, ab) => Occ(x, ab) != OccultationType.None;
            if (f(s, Aberration.LT) == f(s + step, Aberration.LT)) continue;
            var tl = Root(x => f(x, Aberration.LT), s, s + step);
            var tn = Root(x => f(x, Aberration.None), s - 12 * step, s + 12 * step);
            Console.WriteLine($"  {(full ? "full   " : "any    ")} LT {t0.AddSeconds(tl).ToUtc()}  None {t0.AddSeconds(tn).ToUtc()}  LT - None {tl - tn,12:F6} s");
            maxDt = Math.Max(maxDt, Math.Abs(tl - tn));
            count++;
        }

        for (double u = s; u < s + step; u += 0.5)
        {
            var o = from(u);
            maxDf = Math.Max(maxDf, Math.Abs(sun.ShadowFraction(front, o, Aberration.LT) - sun.ShadowFraction(front, o, Aberration.None)));
        }
    }

    Console.WriteLine($"  {count} contacts, max |t_LT - t_None| = {maxDt:F6} s, max |ShadowFraction_LT - ShadowFraction_None| = {maxDf:E2}");
}

void EarthShadow(string name, double a, double inclination, Time t0, double hours)
{
    var orbit = new KeplerianElements(a, 0.0, inclination, 0.3, 0.0, 0.0, earth, t0, Frame.ICRF);
    Contacts(name, earth, s => orbit.AtEpoch(t0.AddSeconds(s)), t0, hours * 3600.0);
}

EarthShadow("Earth shadow, LEO 400 km, i = 51.6 deg, two-body, from 2025-01-01 TDB", 6778137.0, 51.6 * Math.PI / 180.0,
    new Time(2025, 1, 1, 0, 0, 0, TimeScale.TDB), 6.0);
EarthShadow("Earth shadow, GEO, i = 0, two-body, from 2025-03-20 TDB", 42164137.0, 0.0, new Time(2025, 3, 20, 0, 0, 0, TimeScale.TDB), 24.0);

var dallas = new Site(901, "DALLAS", earth, new Planetodetic(longitude: -96.8 * Math.PI / 180.0, latitude: 32.8 * Math.PI / 180.0, altitude: 200.0));
var e0 = new Time(2024, 4, 8, 17, 0, 0, TimeScale.UTC);
Contacts("Solar eclipse by the Moon, 2024-04-08, site at 96.8 W, 32.8 N, 200 m (WGS84)", moon,
    s => dallas.GetEphemeris(e0.AddSeconds(s), earth, Frame.ICRF, Aberration.None), e0, 3.5 * 3600.0);
