"""The orbits of orbits.txt carried 1, 3 and 7 days forwards by GMAT R2026a with its solid tides and its relativistic
correction, the constants those of SolidTideReference.java.

Usage, from the repository root: python3 -I gmat_tides.py <GMAT directory, that holds bin/> <empty scratch directory>
Output: one line a date, orbit forces days x y z vx vy vz (m, m/s, ICRF axes); forces are "none", "solid" (TideModel Solid),
"tides" (SolidAndPole), "relativity" (RelativisticCorrection) and "both" (the last two).
"""
import concurrent.futures
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
DATA = HERE.parents[1] / 'IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data'
COMPONENTS = ('X', 'Y', 'Z', 'VX', 'VY', 'VZ')
LEGS = ((1, 1), (3, 2), (7, 4))
TIDES = {'solid': 'Solid', 'tides': 'SolidAndPole', 'both': 'SolidAndPole'}


def script(orbit, forces, report, field):
    name, *state = orbit
    lines = ["GMAT SolarSystem.EphemerisSource = 'SPICE';",
             f"GMAT SolarSystem.SPKFilename = '{DATA}/SolarSystem/de440s.bsp';",
             'GMAT Earth.Mu = 398600.4415;', 'GMAT Earth.EquatorialRadius = 6378.1366;',
             'GMAT Earth.Flattening = 0.0033528131084554157;',
             'GMAT Sun.Mu = 132712440041.27939;', 'GMAT Luna.Mu = 4902.800118457549;']
    # The state is given in the axes of the ICRF, and integrated in those of GMAT's EarthMJ2000Eq
    for spacecraft, axes in (('Probe', 'EarthICRF'), ('Sat', 'EarthMJ2000Eq')):
        lines += [f'Create Spacecraft {spacecraft};', f'GMAT {spacecraft}.DateFormat = UTCGregorian;',
                  f"GMAT {spacecraft}.Epoch = '05 Mar 2026 00:00:00.000';",
                  f'GMAT {spacecraft}.CoordinateSystem = {axes};', f'GMAT {spacecraft}.DisplayStateType = Cartesian;']
    lines += [f'GMAT Probe.{c} = {float(v) / 1e3!r};' for c, v in zip(COMPONENTS, state)]
    lines += ['Create ForceModel FM;', 'GMAT FM.CentralBody = Earth;', 'GMAT FM.PrimaryBodies = {Earth};',
              'GMAT FM.GravityField.Earth.Degree = 10;', 'GMAT FM.GravityField.Earth.Order = 10;',
              f"GMAT FM.GravityField.Earth.PotentialFile = '{field}';",
              f"GMAT FM.GravityField.Earth.TideModel = '{TIDES.get(forces, 'None')}';",
              'GMAT FM.PointMasses = {Sun, Luna};', 'GMAT FM.Drag.AtmosphereModel = None;',
              f"GMAT FM.RelativisticCorrection = {'On' if forces in ('relativity', 'both') else 'Off'};",
              'GMAT FM.ErrorControl = RSSStep;', 'Create Propagator Prop;', 'GMAT Prop.FM = FM;',
              'GMAT Prop.Type = PrinceDormand78;', 'GMAT Prop.InitialStepSize = 30;', 'GMAT Prop.Accuracy = 1e-12;',
              'GMAT Prop.MinStep = 0;', 'GMAT Prop.MaxStep = 600;', 'GMAT Prop.MaxStepAttempts = 500;',
              'Create ReportFile RF;', f"GMAT RF.Filename = '{report}';", 'GMAT RF.Precision = 17;',
              'GMAT RF.WriteHeaders = false;', 'GMAT RF.LeftJustify = On;', 'BeginMissionSequence;']
    lines += [f'Sat.{c} = Probe.EarthMJ2000Eq.{c};' for c in COMPONENTS]
    for _, leg in LEGS:
        lines += [f'Propagate Prop(Sat) {{Sat.ElapsedDays = {leg}}};',
                  f"Report RF {' '.join(f'Sat.EarthICRF.{c}' for c in COMPONENTS)};"]
    return '\n'.join(lines) + '\n'


def run(gmat, scratch, orbit, forces):
    name = f'{orbit[0]}-{forces}'
    source, report = scratch / f'{name}.script', scratch / f'{name}.txt'
    source.write_text(script(orbit, forces, report, scratch / 'field.cof'))
    done = subprocess.run(['./GmatConsole', '--run', str(source)], cwd=gmat / 'bin', capture_output=True, text=True, check=False)
    if done.returncode or '**** ERROR' in done.stdout or not report.exists():
        raise RuntimeError(f'GMAT failed on {name}:\n{done.stdout[-2000:]}')
    rows = [[1e3 * float(value) for value in line.split()] for line in report.read_text().splitlines()]
    return [' '.join([orbit[0], forces, str(day), *map(repr, row)]) for (day, _), row in zip(LEGS, rows, strict=True)]


def main(gmat, scratch):
    gmat, scratch = pathlib.Path(gmat).resolve(), pathlib.Path(scratch).resolve()
    # The field of the library, its central term with the GM of the model
    subprocess.run([sys.executable, '-I', str(HERE.parent / 'gmat_reference/egm2008_to_cof.py'),
                    str(DATA / 'SolarSystem/EGM2008_to70_TideFree'), str(scratch / 'field.cof'), '3.986004415e14', '3.986004415e14',
                    '6378136.3', '70'], check=True)
    orbits = [line.split() for line in (DATA / 'SolidTideReference/orbits.txt').read_text(encoding='ascii').splitlines() if line[0] != '#']
    jobs = [(orbit, forces) for orbit in orbits for forces in ('none', 'solid', 'tides', 'relativity', 'both')]
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        for lines in pool.map(lambda job: run(gmat, scratch, *job), jobs):
            print('\n'.join(lines))


if __name__ == '__main__':
    main(*sys.argv[1:3])
