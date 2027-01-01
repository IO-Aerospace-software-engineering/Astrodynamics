"""Orbits about the Moon and Mars carried forwards by GMAT R2026a with and without the solid tide of their Love number k2.

Usage, from the repository root: python3 -I gmat_love_tides.py <GMAT directory, that holds bin/> <empty scratch directory>
Output: one line a date, orbit tide days x y z vx vy vz (m, m/s, ICRF axes, days of 86400 s of TDB); tide is "none" or "k2".

The inputs are those of SolidTideLoveReferenceTests, in Data/SolidTideReference: LP165P and GMM-2B to degree 20, the centre of Mars,
and love-orbits.txt. The two bodies are defined in the script, so that SPICE gives their position and their axes to GMAT.
"""
import concurrent.futures
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
DATA = HERE.parents[1] / 'IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data'
REFERENCE, SOLAR = DATA / 'SolidTideReference', DATA / 'SolarSystem'
COMPONENTS = ('X', 'Y', 'Z', 'VX', 'VY', 'VZ')
# The body, its model, GM (m3/s2) and radius (m) of the model, k2, the axes, the third bodies, and what GMAT is told of it
BODIES = {
    'Moon': {'field': 'LP165P_to20', 'gm': '4902801056000.0', 'radius': '1738000.0', 'k2': 0.02405, 'axes': 'MOON_PA', 'third': 'Earth, Sun',
             'create': 'Moon', 'naif': 301, 'about': 'Earth', 'orbit': [SOLAR / 'de440s.bsp'],
             'pck': [SOLAR / 'moon_pa_de421_1900-2050.bpc'], 'frames': [SOLAR / 'moon_080317.tf']},
    'Mars': {'field': 'GMM2B_to20', 'gm': '42828371901284.0', 'radius': '3397000.0', 'k2': 0.169, 'axes': 'IAU_MARS', 'third': 'Sun, Jupiter',
             'create': 'Planet', 'naif': 499, 'about': 'Sun', 'orbit': [SOLAR / 'de440s.bsp', REFERENCE / 'mars_centre.bsp'],
             'pck': [SOLAR / 'pck00011.tpc'], 'frames': []}}


def files(paths):
    return '{' + ', '.join(f"'{path}'" for path in paths) + '}'


def script(orbit, tide, report, scratch):
    body, epoch, days, *state = orbit[1:]
    b = BODIES[body]
    lines = ["GMAT SolarSystem.EphemerisSource = 'SPICE';", f"GMAT SolarSystem.SPKFilename = '{SOLAR}/de440s.bsp';",
             'GMAT Earth.Mu = 398600.4355070226;', 'GMAT Sun.Mu = 132712440041.27939;', 'GMAT Jupiter.NAIFId = 5;',
             'GMAT Jupiter.Mu = 126712764.0999999;', f"Create {b['create']} Centre;", f"GMAT Centre.NAIFId = {b['naif']};",
             f"GMAT Centre.CentralBody = '{b['about']}';", "GMAT Centre.PosVelSource = 'SPICE';",
             f"GMAT Centre.OrbitSpiceKernelName = {files(b['orbit'])};", f"GMAT Centre.PlanetarySpiceKernelName = {files(b['pck'])};"]
    lines += [f"GMAT Centre.FrameSpiceKernelName = {files(b['frames'])};"] if b['frames'] else []
    lines += ["GMAT Centre.RotationDataSource = 'SPICE';", f"GMAT Centre.SpiceFrameId = '{b['axes']}';",
              f"GMAT Centre.Mu = {float(b['gm']) / 1e9!r};", f"GMAT Centre.EquatorialRadius = {float(b['radius']) / 1e3!r};"]
    for name, axes in (('CentreICRF', 'ICRF'), ('CentreMJ2000Eq', 'MJ2000Eq')):
        lines += [f'Create CoordinateSystem {name};', f'GMAT {name}.Origin = Centre;', f'GMAT {name}.Axes = {axes};']
    # The state is given in the axes of the ICRF, and integrated in those of GMAT's MJ2000Eq
    for spacecraft, axes in (('Probe', 'CentreICRF'), ('Sat', 'CentreMJ2000Eq')):
        lines += [f'Create Spacecraft {spacecraft};', f'GMAT {spacecraft}.DateFormat = TDBGregorian;',
                  f"GMAT {spacecraft}.Epoch = '{epoch.replace('_', ' ')}';", f'GMAT {spacecraft}.CoordinateSystem = {axes};',
                  f'GMAT {spacecraft}.DisplayStateType = Cartesian;']
    lines += [f'GMAT Probe.{c} = {float(v) / 1e3!r};' for c, v in zip(COMPONENTS, state, strict=True)]
    lines += ['Create ForceModel FM;', 'GMAT FM.CentralBody = Centre;', 'GMAT FM.PrimaryBodies = {Centre};',
              'GMAT FM.GravityField.Centre.Degree = 20;', 'GMAT FM.GravityField.Centre.Order = 20;',
              f"GMAT FM.GravityField.Centre.PotentialFile = '{scratch / b['field']}.cof';"]
    lines += [f"GMAT FM.GravityField.Centre.TideFile = '{scratch / body}.tide';",
              "GMAT FM.GravityField.Centre.TideModel = 'Solid';"] if tide == 'k2' else ["GMAT FM.GravityField.Centre.TideModel = 'None';"]
    lines += [f"GMAT FM.PointMasses = {{{b['third']}}};", 'GMAT FM.Drag.AtmosphereModel = None;', 'GMAT FM.ErrorControl = RSSStep;',
              'Create Propagator Prop;', 'GMAT Prop.FM = FM;', 'GMAT Prop.Type = PrinceDormand78;', 'GMAT Prop.InitialStepSize = 30;',
              'GMAT Prop.Accuracy = 1e-13;', 'GMAT Prop.MinStep = 0;', 'GMAT Prop.MaxStep = 60;', 'GMAT Prop.MaxStepAttempts = 500;',
              'Create ReportFile RF;', f"GMAT RF.Filename = '{report}';", 'GMAT RF.Precision = 17;',
              'GMAT RF.WriteHeaders = false;', 'GMAT RF.LeftJustify = On;', 'BeginMissionSequence;']
    lines += [f'Sat.{c} = Probe.CentreMJ2000Eq.{c};' for c in COMPONENTS]
    before = 0.0
    for day in map(float, days.split(',')):
        lines += [f'Propagate Prop(Sat) {{Sat.ElapsedSecs = {(day - before) * 86400.0!r}}};',
                  f"Report RF {' '.join(f'Sat.CentreICRF.{c}' for c in COMPONENTS)};"]
        before = day
    return '\n'.join(lines) + '\n'


def run(gmat, scratch, orbit, tide):
    name = f'{orbit[0]}-{tide}'
    source, report = scratch / f'{name}.script', scratch / f'{name}.txt'
    source.write_text(script(orbit, tide, report, scratch))
    done = subprocess.run(['./GmatConsole', '--run', str(source)], cwd=gmat / 'bin', capture_output=True, text=True, check=False)
    if done.returncode or '**** ERROR' in done.stdout or not report.exists():
        raise RuntimeError(f'GMAT failed on {name}:\n{done.stdout[-2000:]}')
    rows = [[1e3 * float(value) for value in line.split()] for line in report.read_text().splitlines()]
    return [' '.join([orbit[0], tide, day, *map(repr, row)]) for day, row in zip(orbit[3].split(','), rows, strict=True)]


def main(gmat, scratch):
    gmat, scratch = pathlib.Path(gmat).resolve(), pathlib.Path(scratch).resolve()
    for body, b in BODIES.items():
        subprocess.run([sys.executable, '-I', str(HERE.parent / 'gmat_reference/egm2008_to_cof.py'), str(REFERENCE / b['field']),
                        str(scratch / f"{b['field']}.cof"), b['gm'], b['gm'], b['radius'], '20'], check=True)
        (scratch / f'{body}.tide').write_text(''.join(f"k 2 {m} {b['k2']}\n" for m in range(3)), encoding='ascii')
    orbits = [line.split() for line in (REFERENCE / 'love-orbits.txt').read_text(encoding='ascii').splitlines() if line[0] != '#']
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        for lines in pool.map(lambda job: run(gmat, scratch, *job), [(orbit, tide) for orbit in orbits for tide in ('none', 'k2')]):
            print('\n'.join(lines))


if __name__ == '__main__':
    main(*sys.argv[1:3])
