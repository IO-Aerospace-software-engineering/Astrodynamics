// Prints the density of the library's MarsStandardAtmosphere: "km rho" every km from 0 to 500 km, at the default solar
// input or at the one given (F10.7 at 1 AU in sfu, then the heliocentric distance in AU): dotnet run -c Release [f107 au]
using System;
using System.Globalization;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;

var model = args.Length == 2
    ? new MarsStandardAtmosphere(double.Parse(args[0], CultureInfo.InvariantCulture),
        double.Parse(args[1], CultureInfo.InvariantCulture) * Constants.AU)
    : new MarsStandardAtmosphere();
for (double km = 0; km <= 500; km += 1)
{
    var context = AtmosphericContext.FromAltitude(km * 1000.0);
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{km} {model.GetDensity(context):R}"));
}
