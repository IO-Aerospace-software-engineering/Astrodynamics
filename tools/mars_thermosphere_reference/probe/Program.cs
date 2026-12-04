using System;
using System.Globalization;
using IO.Astrodynamics.Atmosphere;
var m = new MarsStandardAtmosphere();
for (double km = 0; km <= 500; km += 1)
{
    var ctx = new AtmosphericContext { Altitude = km*1000.0 };
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{km} {m.GetDensity(ctx):E9}"));
}
