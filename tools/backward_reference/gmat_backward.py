"""The orbits of orbits.txt carried 1, 3 and 7 days back and forwards by GMAT R2026a, the constants and models those of the
library (tools/gmat_reference/README.md, "Alignment of the models").

Usage, from the repository root: python3 -I gmat_backward.py <GMAT directory, that holds bin/> <empty scratch directory> [burn | areas]
Output: one line a date, orbit forces days x y z vx vy vz (m, m/s, ICRF axes); forces hold T (Sun and Moon), S (solar
radiation pressure) and D (drag). With "burn", the state is that of the object without the burn of JoinedReference.java,
12 hours before its date: it is carried back to the burn, then forwards from it, and the lines are at 0, 1, 3 and 7 days.
With "areas", the forces TSD alone, the object showing the Sun three times the area that it shows the air.
"""
import concurrent.futures
import math
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
DATA = HERE.parents[1] / 'IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data'
MASS, CD, CR = 1000.0, 2.2, 1.3
# With "areas": the area that receives the radiation over that of the drag
AREA_RATIO = 3.0
COMPONENTS = ('X', 'Y', 'Z', 'VX', 'VY', 'VZ')
# The days of the three legs of a run, each counted from the end of the one before
LEGS = ((1, 1), (3, 2), (7, 4))
# The burn of JoinedReference.java: days before the state, m/s in the axes of the ICRF, exhaust velocity in m/s
BURN_DAYS, DELTA_V, EXHAUST_VELOCITY = 0.5, (0.3, -0.2, 0.1), 300.0 * 9.80665
BURN_LEGS = ((0, 0.5), *LEGS)


def script(orbit, forces, direction, report, burn, ratio):
    name, area_ratio, *state = orbit
    area = float(area_ratio) * MASS / CD
    lines = ["GMAT SolarSystem.EphemerisSource = 'SPICE';",
             f"GMAT SolarSystem.SPKFilename = '{DATA}/SolarSystem/de440s.bsp';",
             'GMAT Earth.Mu = 398600.4355070226;', 'GMAT Earth.EquatorialRadius = 6378.1366;',
             'GMAT Earth.Flattening = 0.0033528131084554157;', 'GMAT Sun.EquatorialRadius = 695700.0;',
             'GMAT Sun.Mu = 132712440041.27939;', 'GMAT Luna.Mu = 4902.800118457549;']
    # The state is given in the axes of the ICRF, and integrated in those of GMAT's EarthMJ2000Eq
    for spacecraft, axes in (('Probe', 'EarthICRF'), ('Sat', 'EarthMJ2000Eq')):
        lines += [f'Create Spacecraft {spacecraft};', f'GMAT {spacecraft}.DateFormat = UTCGregorian;',
                  f"GMAT {spacecraft}.Epoch = '05 Mar 2026 00:00:00.000';",
                  f'GMAT {spacecraft}.CoordinateSystem = {axes};', f'GMAT {spacecraft}.DisplayStateType = Cartesian;']
    lines += [f'GMAT Probe.{c} = {float(v) / 1e3!r};' for c, v in zip(COMPONENTS, state)]
    lines += [f'GMAT Sat.DryMass = {MASS};', f'GMAT Sat.DragArea = {area!r};', f'GMAT Sat.SRPArea = {ratio * area!r};',
              f'GMAT Sat.Cd = {CD};', f'GMAT Sat.Cr = {CR};', 'Create ForceModel FM;', 'GMAT FM.CentralBody = Earth;',
              'GMAT FM.PrimaryBodies = {Earth};', 'GMAT FM.GravityField.Earth.Degree = 10;',
              'GMAT FM.GravityField.Earth.Order = 10;',
              f"GMAT FM.GravityField.Earth.PotentialFile = '{DATA}/GmatReference/EGM2008_to70_TideFree_IO.cof';",
              "GMAT FM.GravityField.Earth.TideModel = 'None';",
              f"GMAT FM.PointMasses = {{{'Sun, Luna' if 'T' in forces else ''}}};",
              'GMAT FM.RelativisticCorrection = Off;', 'GMAT FM.ErrorControl = RSSStep;']
    if 'S' in forces:
        lines += ['GMAT FM.SRP = On;', 'GMAT FM.SRP.SRPModel = Spherical;', 'GMAT FM.SRP.Flux = 1361.1664654085755;',
                  'GMAT FM.SRP.Nominal_Sun = 149597870.7;']
    if 'D' in forces:
        lines += ['GMAT FM.Drag.AtmosphereModel = NRLMSISE00;',
                  "GMAT FM.Drag.HistoricWeatherSource = 'ConstantFluxAndGeoMag';",
                  "GMAT FM.Drag.PredictedWeatherSource = 'ConstantFluxAndGeoMag';", 'GMAT FM.Drag.F107 = 150;',
                  'GMAT FM.Drag.F107A = 150;', 'GMAT FM.Drag.MagneticIndex = 1;']
    else:
        lines += ['GMAT FM.Drag.AtmosphereModel = None;']
    lines += ['Create Propagator Prop;', 'GMAT Prop.FM = FM;', 'GMAT Prop.Type = PrinceDormand78;',
              'GMAT Prop.InitialStepSize = 30;', 'GMAT Prop.Accuracy = 1e-12;', 'GMAT Prop.MinStep = 0;',
              'GMAT Prop.MaxStep = 600;', 'GMAT Prop.MaxStepAttempts = 500;', 'Create ReportFile RF;',
              f"GMAT RF.Filename = '{report}';", 'GMAT RF.Precision = 17;', 'GMAT RF.WriteHeaders = false;',
              'GMAT RF.LeftJustify = On;']
    if burn:
        lines += ['Create ImpulsiveBurn IB;', 'GMAT IB.CoordinateSystem = EarthICRF;', 'GMAT IB.DecrementMass = false;',
                  *(f'GMAT IB.Element{i + 1} = {v / 1e3!r};' for i, v in enumerate(DELTA_V))]
    lines += ['BeginMissionSequence;']
    lines += [f'Sat.{c} = Probe.EarthMJ2000Eq.{c};' for c in COMPONENTS]
    back = 'BackProp ' if direction < 0 else ''
    if burn:
        mass = MASS * math.exp(-math.hypot(*DELTA_V) / EXHAUST_VELOCITY)
        lines += [f'Propagate BackProp Prop(Sat) {{Sat.ElapsedDays = {-BURN_DAYS}}};', 'Maneuver IB(Sat);',
                  f'Sat.DryMass = {mass!r};']
    for _, leg in BURN_LEGS if burn else LEGS:
        lines += [f'Propagate {back}Prop(Sat) {{Sat.ElapsedDays = {direction * leg}}};',
                  f"Report RF {' '.join(f'Sat.EarthICRF.{c}' for c in COMPONENTS)};"]
    return '\n'.join(lines) + '\n'


def run(gmat, scratch, orbit, forces, direction, burn, ratio):
    name = f"{orbit[0]}-{forces}-{'back' if direction < 0 else 'forwards'}"
    source, report = scratch / f'{name}.script', scratch / f'{name}.txt'
    source.write_text(script(orbit, forces, direction, report, burn, ratio))
    done = subprocess.run(['./GmatConsole', '--run', str(source)], cwd=gmat / 'bin', capture_output=True, text=True,
                          check=False)
    if done.returncode or '**** ERROR' in done.stdout or not report.exists():
        raise RuntimeError(f'GMAT failed on {name}:\n{done.stdout[-2000:]}')
    rows = [[1e3 * float(value) for value in line.split()] for line in report.read_text().splitlines()]
    return [' '.join([orbit[0], forces, str(direction * day), *map(repr, row)])
            for (day, _), row in zip(BURN_LEGS if burn else LEGS, rows, strict=True)]


def main(gmat, scratch, mode=''):
    burn, areas = mode == 'burn', mode == 'areas'
    orbits = [line.split() for line in (DATA / 'BackwardReference/orbits.txt').read_text(encoding='utf-8').splitlines() if line[0] != '#']
    jobs = [(orbit, forces, direction, burn, AREA_RATIO if areas else 1.0) for orbit in orbits for forces in (('TSD',) if areas else ('T', 'TS', 'TSD'))
            for direction in ((1,) if burn else (-1, 1))]
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for lines in pool.map(lambda job: run(pathlib.Path(gmat).resolve(), pathlib.Path(scratch).resolve(), *job), jobs):
            print('\n'.join(lines))


if __name__ == '__main__':
    main(*sys.argv[1:4])
