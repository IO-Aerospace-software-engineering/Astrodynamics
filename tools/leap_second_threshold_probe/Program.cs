// Probes of #830 (the managed threshold search across a UTC leap second), no kernel read:
//   dotnet run -c Release -- labels        the crossings, extremes and booleans in and around the leap second of 2016-12-31,
//                                          main's UTC search against the TDB search and the fix emulated (TDB + IC-8 labels)
//   dotnet run -c Release -- extremes      how far from the leap second main moves or loses a local extreme
//   dotnet run -c Release -- uniform-cost  option A's cost: an ordinary UTC window searched on TDB offsets against main
//   dotnet run -c Release -- tirs          a quantity of Frame.TIRS (UT1 = UTC) across the leap second, main against option B
switch (args.Length > 0 ? args[0] : "labels")
{
    case "extremes": ExtremeReach.Run(); break;
    case "uniform-cost": UniformCost.Run(); break;
    case "tirs": Tirs.Run(); break;
    default: Labels.Run(); break;
}
