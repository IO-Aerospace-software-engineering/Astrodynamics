// The probe of the design of #970. Usage: Probe <data directory> <command> [arguments]
//   profile R2|R4 [rounds]      M1: the cost of the reads by mode and by kind, and the parts of a covariance read
//   cost R2|R4 [rounds]         M3: the reads with the extension of the variational equations and without, interleaved
//   fingerprint <case> [noise]  M4: hashes of what must not move, to compare with a build of main (-p:DefineConstants=MAIN)
//   allocation <case>           M5: the bytes of a propagation with and without option (c), and of a first read
//   accuracy <case> <tol> [noise|-] [sub-steps]   M2: the error of Y and P inside a step, extension and shortened step

using Design970;

var data = args[0];
Case.LoadKernels(data);
switch (args[1])
{
    case "profile":
        Profile.Run(args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
        break;
    case "fingerprint":
        Fingerprint.Run(args[2], args.Length > 3 && args[3] == "noise");
        break;
#if !MAIN
    case "cost":
        Cost.Run(args[2], args.Length > 3 ? int.Parse(args[3]) : 5);
        break;
    case "allocation":
        Allocation.Run(args[2]);
        break;
    case "accuracy":
        Accuracy.Run(args[2], double.Parse(args[3]), args.Length > 4 && args[4] == "noise",
            args.Length > 5 ? int.Parse(args[5]) : 32);
        break;
#endif
    default:
        throw new ArgumentException(args[1]);
}
