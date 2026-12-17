// ITRS (the IERS conventional rotation, #993) against SPICE's ITRF93 over 2016-12-01 to 2026-02-12, every 1.31 days, as the
// mode spicefinals of itrs_probe.c measures the model before #993. Usage: dotnet run -c Release -- <Data/SolarSystem> <finals2000A.all>
// Measured 2026-12-17 with finals2000A.all of 2026-12-16: max 4.307e-8 rad (8.88 mas, 0.275 m), RMS 0.209 m, 2565 epochs.
using IO.Astrodynamics;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
SpiceApi.Instance.LoadKernels(new DirectoryInfo(args[0]));
var eop = IersEarthOrientationParameters.Load(args[1]);
static double Angle(Quaternion a, Quaternion b){var r=Matrix.FromQuaternion(a).Multiply(Matrix.FromQuaternion(b).Transpose());double tr=r[0,0]+r[1,1]+r[2,2];var ax=new Vector3(r[2,1]-r[1,2],r[0,2]-r[2,0],r[1,0]-r[0,1]);return Math.Atan2(ax.Magnitude()/2,(tr-1)/2);}
var itrs=new ItrsFrame(eop);
var t=new Time(2016,12,1,3,0,0,TimeScale.UTC); var end=new Time(2026,2,12,TimeScale.UTC);
double worst=0; Time at=t; double sum=0; int n=0;
while(t<end){ double a=Angle(itrs.GetStateOrientationToIcrf(t).Rotation, Frame.ITRF93.GetStateOrientationToIcrf(t).Rotation); if(a>worst){worst=a;at=t;} sum+=a*a;n++; t=t.AddHours(1.31*24);}
Console.WriteLine($"ITRS(conventional, finals2000A of 2026-12-16) vs ITRF93, 2016-12 to 2026-02-12, {n} epochs: max {worst:E3} rad = {worst*206264806.247:F2} mas = {worst*6378137:F3} m at {at}; RMS {Math.Sqrt(sum/n)*6378137:F3} m");
