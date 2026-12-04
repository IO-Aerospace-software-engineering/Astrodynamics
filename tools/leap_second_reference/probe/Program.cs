// The probe of #616 (design): a CDM, an OPM and an OMM with a date inside the leap second of 2016-12-31, Time.Parse of
// a second 60, and the UTC label of a TAI instant inside that leap second. Not in the solution.
// Run from the repository root: dotnet run -c Release --project tools/leap_second_reference/probe -- .

using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using System.Text.RegularExpressions;

string Try(Func<string> f) { try { return f(); } catch (Exception e) { return $"{e.GetType().Name}: {e.Message.Split('\n')[0]}" + (e.InnerException!=null? " <- "+e.InnerException.Message.Split('\n')[0]:"") + (e is CcsdsFormatException && e.GetType().GetProperty("Errors")?.GetValue(e) is System.Collections.IEnumerable en ? " ["+string.Join("; ", en.Cast<object>().Take(2))+"]" : ""); } }

// The CCSDS test files of the repository, from the repository root
var tests = Path.Combine(args.Length > 0 ? args[0] : ".", "IO.Astrodynamics.Net/IO.Astrodynamics.Tests/CCSDS/");
var tca = new DateTime(2016, 12, 31, 23, 59, 59, 500, DateTimeKind.Utc);
var cdm = new Cdm(new CdmHeader { CreationDateUtc = tca.AddHours(-6), Originator = "PROBE", MessageId = "LEAP" },
    new CdmRelativeMetadataData { TcaUtc = tca, ScreenEntryTimeUtc = tca.AddSeconds(-30), ScreenExitTimeUtc = tca.AddSeconds(30) },
    new List<CdmSegment> {
      new() { Metadata = new CdmParticipantMetadata { Object = CdmObjectRole.Object1, ObjectDesignator = "1", CatalogName = "SATCAT", ObjectName = "A", InternationalDesignator = "2000-001A", ReferenceFrame = CdmReferenceFrame.Eme2000, CovarianceMethod = CdmCovarianceMethod.Calculated, Maneuverable = CdmManeuverable.No },
              Data = new CdmData { StateVector = new CdmStateVector { PositionMeters = new Vector3(7e6,0,0), VelocityMetersPerSecond = new Vector3(0,7500,0) }, CovarianceMatrix = CdmCovarianceMatrix.FromRtnCovariance(Matrix.Diagonal(100,100,100,0.01,0.01,0.01)) } },
      new() { Metadata = new CdmParticipantMetadata { Object = CdmObjectRole.Object2, ObjectDesignator = "2", CatalogName = "SATCAT", ObjectName = "B", InternationalDesignator = "2000-002A", ReferenceFrame = CdmReferenceFrame.Eme2000, CovarianceMethod = CdmCovarianceMethod.Calculated, Maneuverable = CdmManeuverable.No },
              Data = new CdmData { StateVector = new CdmStateVector { PositionMeters = new Vector3(7e6,10,0), VelocityMetersPerSecond = new Vector3(0,-7500,0) }, CovarianceMatrix = CdmCovarianceMatrix.FromRtnCovariance(Matrix.Diagonal(100,100,100,0.01,0.01,0.01)) } } });
string xml = Try(() => cdm.ToXml(new CcsdsWriteOptions { ValidateContent = false }));
Console.WriteLine("CDM written TCA: " + Regex.Match(xml, "<ndm:TCA>[^<]*").Value + (xml.Length<400? xml : ""));
var noChecks = new CcsdsReadOptions { ValidateSchema = false, ValidateContent = false };
foreach (var v in new[] { "2016-12-31T23:59:60.500", "2016-12-31T23:59:60", "2016-12-31T23:59:59.500", "2017-01-01T00:00:00.500", "2015-12-31T23:59:60.500", "2016-366T23:59:60.5Z" })
{
    var doc = Regex.Replace(xml, "<ndm:TCA>[^<]*", "<ndm:TCA>" + v);
    Console.WriteLine($"CDM TCA={v}: schema only: {Try(() => Cdm.Parse(doc, new CcsdsReadOptions { ValidateContent = false }).RelativeMetadataData.Tca.ToString())}; parse (no checks): {Try(() => Cdm.Parse(doc, noChecks).RelativeMetadataData.Tca.ToString())}; parse (default): {Try(() => Cdm.Parse(doc).RelativeMetadataData.Tca.ToString())}");
}
var opm = File.ReadAllText(tests + "OPM/iss_minimal.xml");
foreach (var v in new[] { "2016-12-31T23:59:60.500", "2016-12-31T23:59:59.500" })
{
    var doc = opm.Replace("<EPOCH>2024-01-15T12:00:00.000", "<EPOCH>" + v);
    Console.WriteLine($"OPM EPOCH={v}: no checks {Try(() => Opm.Parse(doc, noChecks).GetEpoch().ToString())}; default {Try(() => Opm.Parse(doc).GetEpoch().ToString())}");
}
var omm = File.ReadAllText(tests + "iss.omm");
foreach (var v in new[] { "2016-12-31T23:59:60.500", "2016-12-31T23:59:59.500" })
{
    var doc = omm.Replace("<EPOCH>2026-01-13T05:00:55.752768", "<EPOCH>" + v);
    Console.WriteLine($"OMM EPOCH={v}: no checks {Try(() => Omm.Parse(doc, noChecks).GetEpoch().ToString())}; default {Try(() => Omm.Parse(doc).GetEpoch().ToString())}");
}
foreach (var s in new[] { "2016-12-31T23:59:60.5Z", "2016-12-31T23:59:60.5 UTC", "2016-12-31T23:59:60.5 TAI", "2015-12-31T23:59:60.5Z" })
    Console.WriteLine($"Time.Parse({s}): {Try(() => Time.Parse(s).ToString())}");
Console.WriteLine("TAI -> ToUtc() -> TAI:");
foreach (var ms in new[] { 35500, 36000, 36500, 36999, 37000 })
{
    var tai = new Time(new DateTime(2017, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddMilliseconds(ms), TimeScale.TAI);
    var utc = tai.ToUtc();
    Console.WriteLine($"  {tai} -> {utc} -> {utc.ToTai()}  lost {(tai - utc.ToTai()).TotalSeconds} s; utc==tai {utc == tai}");
}
