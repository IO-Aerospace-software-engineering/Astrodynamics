# Space-Track

!!! note
    The types of this page live in the `IO.Astrodynamics.SpaceTrack` namespace, which is not among the implicit usings of the
    package. Since 13.9.0.

[space-track.org](https://www.space-track.org) is the site where the 18th and 19th Space Defense Squadrons of the United States
warn satellite operators of close approaches. An operator sends two files there: the trajectory it plans, and a notification of
each maneuver. The library writes both as the *Spaceflight Safety Handbook for Satellite Operators* asks for them (version 1.7,
April 2023), gives the names that the site reads, finds in the alerts received what the service writes in their comments, and
reads the public list of the encounters.

**No file written by the library was sent to the service yet.** Whether it takes them is not known. The library sends nothing:
the operator uploads the files with its own account.

## The two files

```csharp
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SpaceTrack;
using IO.Astrodynamics.TimeSystem;

// Inputs: spacecraft (Spacecraft, with one DeltaVManeuver in RTN in its plan), solution (PropagationSolution, of its
// propagation over the window), window (Window), encounter (Time), the date of the encounter that the maneuver avoids
const string account = "EXAMPLE"; // The name of the operator's account on space-track.org
const int number = 99999; // The catalogue number of the satellite

// The trajectory, with the maneuver in it
Oem trajectory = spacecraft.ToOem(window, TimeSpan.FromSeconds(60), new OemExportOptions
{
    Originator = account,
    ReferenceFrame = CcsdsReferenceFrame.EME2000,
    MillisecondDates = true
});
string trajectoryFile = SpaceTrackFileNames.ForEphemeris(number, spacecraft.Name, window.StartDate, SpaceTrackEphemerisKind.Special, "mnvr");
trajectory.Save(trajectoryFile, new CcsdsWriteOptions { Format = CcsdsFormat.Kvn, NumberFormat = CcsdsNumberFormat.FixedDecimals });

// The notification of the maneuver
ExecutedManeuver executed = solution.Maneuvers.Single();
var burn = (DeltaVManeuver)executed.Definition;
var maneuver = new NotifiedManeuver(executed.ThrustWindow.StartDate, executed.ThrustWindow.Length, burn.Components,
    ManeuverPurpose.CollisionAvoidance, ManeuverStatus.Predicted)
{
    Id = "COLA-1",
    Tca = encounter,
    EphemerisFileName = trajectoryFile
};
var notification = new ManeuverNotification(account, spacecraft.Name, number, window.StartDate, [maneuver]);
notification.Save(SpaceTrackFileNames.ForNotification(notification));
```

## The trajectory

It is an [OEM](oem.md) in the text form, with two choices of writing:

| Choice | What it does |
|--------|--------------|
| `OemExportOptions.MillisecondDates` | Every date of the message is a whole millisecond, and each state is computed at the date written |
| `CcsdsWriteOptions.NumberFormat` = `CcsdsNumberFormat.FixedDecimals` | Decimal numbers without exponent, as in the handbook: positions in km with 9 decimals, velocities in km/s with 12, covariances with 8 significant digits; dates with 3 decimals |

- **The axes.** The handbook takes `EME2000`, `J2000` or `ITRF`. **`GCRF` and `ICRF` are not in its list**: set
  `OemExportOptions.ReferenceFrame`, whose default is `GCRF` about the Earth. `EME2000` with the covariances in `RTN`, which
  `ToOem` writes, is what the service asks for to compute a probability.
- **A burn between two milliseconds** ends a block at the millisecond before it, and the next block starts at the millisecond
  after it. A burn on a whole millisecond keeps its date in both blocks, before and after.
- **The precision.** The decimals move a position by 0.8 µm at most, at the states and between them (measured on a LEO).
- **The covariance** is in the message when the propagation has propagated one. Without it the service computes no probability.
- **The period.** The service screens 7 days, or 10 for an orbit whose period is over 225 minutes, and never the past.

`SpaceTrackFileNames.ForEphemeris` gives the name of the file, in which the site reads the satellite, the start and the kind, such as
`MEME_99999_TERN_0030812_special_mnvr_unclassified.txt`:

| `SpaceTrackEphemerisKind` | Meaning |
|---------------------------|---------|
| `Operational` | The trajectory that the satellite will follow |
| `Special` | One under study, a maneuver to choose for instance; once decided, it is sent again as `Operational` |

## The maneuver notification

`ManeuverNotification` is the file that announces, confirms or cancels maneuvers. It borrows the keywords of the
[OPM](opm.md) in text, but it is not an OPM of the standard: it can hold no state, and fields of the service follow each maneuver.
So it has a type of its own, and `Opm.Load` refuses it, naming this one. It has no XML form. That of the example above:

```text
CCSDS_OPM_VERS = 2.0
CREATION_DATE = 2027-01-03T08:12:00.000
ORIGINATOR = EXAMPLE
USER_DEFINED_RELEASABILITY = PRIVATE
USER_DEFINED_CLASSIFICATION = UNCLASSIFIED

OBJECT_NAME = TERN
USER_DEFINED_NORAD_CAT_ID = 99999
CENTER_NAME = EARTH
TIME_SYSTEM = UTC

MAN_EPOCH_IGNITION = 2027-01-03T08:41:59.363
MAN_DURATION = 1.275 [s]
MAN_REF_FRAME = RTN
MAN_DV_1 = 0.000000000 [km/s]
MAN_DV_2 = 0.000050000 [km/s]
MAN_DV_3 = 0.000000000 [km/s]
USER_DEFINED_MAN_ID = COLA-1
USER_DEFINED_EPHEM = MEME_99999_TERN_0030812_special_mnvr_unclassified.txt
USER_DEFINED_MAN_PURPOSE = COLA
USER_DEFINED_TCA = 2027-01-03T09:42:00.000
USER_DEFINED_MAN_STATUS = PREDICTED
```

- **It is private by default.** `IsPublic = true` lets the service share it with the other operators.
- **The missing fields.** `GetMissingFields()` names the keywords that the handbook wants and the notification has not, such as
  `USER_DEFINED_TCA` for a collision avoidance without the date of its encounter. `ToKvn` and `Save` then throw
  `InvalidOperationException` naming them, unless `allowMissingFields` is true.
- **The values** are rounded when they are given, as the file writes them: the dates and the durations to the millisecond, the
  change of velocity to the micrometre per second. A notification written and read again holds the same ones.
- **The axes** of the change of velocity are `RTN`: radial, transverse, normal. `StateVector.ToRtn` turns an inertial vector to them.
- **To confirm or cancel** a maneuver, send it again with the same `Id` and another status:
  `maneuver with { Status = ManeuverStatus.Cancelled }`.

`Load`, `Parse`, `TryLoad` and `TryParse` read a notification. The fields can be in any order, those of a maneuver from its
`MAN_EPOCH_IGNITION` on. The fields without a property (a state, a covariance, a mass) are kept as text in `OtherFields` and written back.
`ManeuverNotificationException`, a `CcsdsFormatException`, gives the `Line` of what cannot be read: an unknown keyword, a field
given twice, another unit, a value that is not one of its field. `ManeuverNotification.IsNotification(text)` tells such a file from
an OPM of the standard.

### NotifiedManeuver

| Member | Keyword | Description |
|--------|---------|-------------|
| `Ignition` | `MAN_EPOCH_IGNITION` | The start of the thrust, not its middle |
| `Duration` | `MAN_DURATION` | The duration of the thrust, zero for an impulse |
| `DeltaV` | `MAN_DV_1` to `MAN_DV_3` | The change of velocity in m/s; the file has km/s |
| `ReferenceFrame` | `MAN_REF_FRAME` | `RTN`, or the text of the file read |
| `Purpose` | `USER_DEFINED_MAN_PURPOSE` | A `ManeuverPurpose` |
| `Status` | `USER_DEFINED_MAN_STATUS` | A `ManeuverStatus` |
| `Id` | `USER_DEFINED_MAN_ID` | An identifier of 30 characters at most |
| `Tca` | `USER_DEFINED_TCA` | The date of the encounter avoided |
| `EphemerisFileName` | `USER_DEFINED_EPHEM` | The name of the file of the trajectory sent with it |

### ManeuverPurpose

`SpaceTrackCodes` gives the code of each value (`ToCode`) and the value of a code (`TryParsePurpose`, `TryParseStatus`).

| Value | Code | Value | Code |
|-------|------|-------|------|
| `Aerobraking` | `AEROBRAKE` | `Trim` | `TRIM` |
| `AttitudeAdjustment` | `ATT_ADJUST` | `Other` | `OTHER` |
| `CollisionAvoidance` | `COLA` | `PeriodReduction` | `PER_RED` |
| `Deorbit` | `DEORBIT` | `Relocation` | `RELOCATION` |
| `Disposal` | `DISPOSAL` | `ScienceObjective` | `SCI_OBJ` |
| `FlybyTargeting` | `FLYBY_TARG` | `SpinRateAdjustment` | `SPIN_RATE_ADJUST` |
| `LaunchAndEarlyOrbit` | `LEOP` | `StationKeeping` | `SK` |
| `ManeuverCleanup` | `MNVR_CLEANUP` | `TrajectoryCorrection` | `TRAJ_CORR` |
| `MassAdjustment` | `MASS_ADJUST` | | |

### ManeuverStatus

| Value | Code | Description |
|-------|------|-------------|
| `Predicted` | `PREDICTED` | Planned |
| `Determined` | `DETERMINED` | Confirmed |
| `Cancelled` | `CANCELLED` | Called off |

### The name of the file

`SpaceTrackFileNames.ForNotification` gives a name such as `EXAMPLE_2027003081200_99999COLA.opm`: the account, the date of the
file to the second, the catalogue number and the purpose. The handbook asks for a unique identifier after the account and leaves its
form open.

## What an alert says in its comments

An alert of the service is a [CDM](cdm.md), which `Cdm.Load` reads in text or in XML. The service also writes values that the
standard has no field for, in the comments. `CdmNotes.Read` finds them:

```csharp
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.SpaceTrack;

// Inputs: cdm (Cdm)
CdmNotes notes = CdmNotes.Read(cdm);
CdmObjectNotes other = notes.Object2;
if (other.HardBodyRadiusMeters is { } radius)
{
    Console.WriteLine($"Radius {radius} m, from {other.HardBodyRadiusSource}{(other.IsUsualServiceRadius ? ", a usual value" : "")}");
}

if (other.TrackingIssues != TrackingIssues.None)
{
    Console.WriteLine($"Look at the observations: {other.TrackingIssues}");
    Console.WriteLine($"Last one {other.LastObservationAge?.TotalDays:F1} days before the encounter, weighted residual up to {other.MaximumWeightedRms}");
}
```

| Member of `CdmObjectNotes` | Description |
|----------------------------|-------------|
| `HardBodyRadiusMeters`, `HardBodyRadiusSource` | The radius of the object: that of its operator (`RadiusSource.Operator`), otherwise that the service used (`RadiusSource.Service`), null without either |
| `IsUsualServiceRadius` | Whether it is 5, 3 or 1 m, the values the service gives to an object whose size it does not know |
| `CollisionAreaRadiusMeters` | The radius of the disc of `AREA_PC`, √(A/π), for an object whose radius no comment gives: 11.3 m for 400 m2. Null without an area, and for one that is only the disc of a usual radius (5, 3 or 1 m, within 5 mm). It takes the place of no radius that is said (13.10.0) |
| `DensityForecastUncertainty`, `DensitySensitivityPosition`, `DensitySensitivityVelocity` | How the error of the forecast density of the air moves the object at the encounter (the comments `DCP`). `Cdm.ToStateVector` gives it to the state (`StateVector.AtmosphereError`), and the probabilities count it once for the two objects since 14.0.0 ([why](../guides/shared-air-density.md)) |
| `AtmosphereErrorRefusal` | Why the values above are not given to the state, as when they move the object by more than its covariance holds; null when they are, or when there are none. Since 14.0.0 |
| `TrackingIssues` | The limits that the observations pass, below |
| `MaximumWeightedRms`, `MinimumResidualsAcceptedPercent` | Two of these limits: that of the weighted residual for the type of the object, and 80 %. Since 13.10.0 |
| `LastObservationAge` | The time from the last observation (`TIME_LASTOB_END`, or `TIME_LASTOB_START` without it) to the encounter; null when the alert gives neither. Since 13.10.0 |
| `Comments` | Every comment of the object, as written |

`CdmNotes.CombinedHardBodyRadiusMeters` is the radius of the two objects together, `HBR` in the comments of the encounter or just before
the first object, where NASA writes it: it is never that of one object. A comment has no standard form: one with another spelling or another unit stays in `Comments`, gives no value and is no error.

### TrackingIssues

NASA's *Spacecraft Conjunction Assessment and Collision Avoidance Best Practices Handbook* (NASA/SP-20205011318, revision 2) gives limits
on the observations behind an alert. An alert that passes one says less than its covariance claims:

| Value | Limit |
|-------|-------|
| `LastObservationTooOld` | The last observation is older before the encounter than the span of the observations used (`ACTUAL_OD_SPAN`) |
| `FewResidualsAccepted` | Fewer than 80 % of the residuals were accepted (`RESIDUALS_ACCEPTED`) |
| `HighWeightedRms` | The weighted residuals (`WEIGHTED_RMS`) are over `MaximumWeightedRms`: 1.5 for a satellite, 2 for a rocket stage, 5 for a debris, an object of another type or without one |

## The public list

An account that operates neither of the two objects is not given the whole alert. It sees the public list (`cdm_public`), in JSON or in
CSV: for each encounter its date, its distance and its probability, and the number, the name, the type and the size of each object.
`PublicConjunctionList` reads it, since 13.10.0:

```csharp
using IO.Astrodynamics.SpaceTrack;

// Inputs: path (string), the file downloaded from the site
PublicConjunctionList list = PublicConjunctionList.Load(path);
foreach (PublicConjunction encounter in list.LatestByEncounter())
{
    Console.WriteLine($"{encounter.Object1.Name} and {encounter.Object2.Name}, {encounter.Tca}: {encounter.MissDistanceMeters} m, probability {encounter.CollisionProbability}");
}

foreach (UnreadRow row in list.UnreadRows)
{
    Console.WriteLine($"Row {row.Row} not read. {row.Reason}");
}
```

**Nothing can be computed from it**: it gives neither the position of the objects nor their uncertainty. The whole alert is a
[CDM](cdm.md), which the operator of the satellite receives.

| Member of `PublicConjunctionList` | Description |
|-----------------------------------|-------------|
| `Load`, `Parse`, `TryLoad`, `TryParse` | Read a file or a text; a text that is no such list throws `FormatException` |
| `IsPublicList(text)` | Tells such a list from another file, by the names of its fields |
| `Conjunctions` | The encounters, in the order of the file |
| `UnreadRows` | The rows that hold no encounter that can be read: the rank of each, from 1, and the reason |
| `LatestByEncounter()` | The most recent row of each encounter, by its date. Two rows are of one encounter when they name the same two objects less than 10 minutes apart, a tenth of a turn in low orbit |

| Member of `PublicConjunction` | Field | Description |
|-------------------------------|-------|-------------|
| `Id` | `CDM_ID` | The number of the alert |
| `CreationDate` | `CREATED` | When the service wrote it, in UTC |
| `Tca` | `TCA` | The date of the encounter, in UTC |
| `MissDistanceMeters` | `MIN_RNG` | The distance in m |
| `CollisionProbability` | `PC` | The probability; null when it is not given, or is not from 0 to 1 |
| `IsEmergencyReportable` | `EMERGENCY_REPORTABLE` | Whether the service calls it urgent |
| `Object1`, `Object2` | | The two objects, below |

| Member of `PublicConjunctionObject` | Field | Description |
|-------------------------------------|-------|-------------|
| `NoradCatalogId` | `SAT_1_ID` | The catalogue number |
| `Name` | `SAT_1_NAME` | The name |
| `ObjectType` | `SAT1_OBJECT_TYPE` | What it is, as in a CDM |
| `RadarSize` | `SAT1_RCS` | A [`RadarSize`](enumerations.md#radarsize) |
| `ServiceRadiusMeters` | `SAT_1_EXCL_VOL` | The radius that the service used in m: 5, 3 or 1 m for an object whose size it does not know |

A row needs `TCA`, `MIN_RNG` and the two numbers. Every other member is null when the list does not give it.

## What was checked

- **Another independent reference tool and ccsds-ndm 3.1.1** read the trajectories written with the two choices above: a day of a LEO, a GEO and an HEO in
  `EME2000`, three burns, a covariance for each of the 1459 states. The states read by the first, at the dates and between them, are those
  of the propagation within 0.06 mm (`tools/oem_reference`).
- **The files of the service.** Its two examples of a notification are read and written again with the same values, each one missing
  `USER_DEFINED_NORAD_CAT_ID`, which the handbook wants; the comments of its two examples of an alert, published in JSON and put in the
  text form for this check, are read with their radii and the effect of the density. These files are not in the repository.
- **An encounter published by NASA** (volume 2 of the handbook below, the CDM of ICON and a debris) is read as printed: the probability
  at its radius of 4.5 m is 1.6012e-4, NASA's 1.601e-4.
- **The public list** has no published format. The names of its 16 fields are those of a list downloaded on 2026-12-30, which is not in
  the repository; the tests read made-up rows that have them.
- **The notification** has no other public reader. The tests read back each value written, and compare the text with the rules of the
  handbook on made-up files.

## See Also

- [OEM](oem.md)
- [OPM](opm.md)
- [CDM](cdm.md)
- [Conjunction Assessment](conjunction-assessment.md)
- [Impulse Maneuvers](impulse-maneuvers.md)
