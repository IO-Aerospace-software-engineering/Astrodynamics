"""Orekit and ccsds-ndm read the documents of the probe for space-track.org: the OPM in both forms, and the OEM in fixed decimals.

    python3 -I orekit_space_track.py <orekit data directory> <directory of the probe> [<other>.opm ...]

Each OPM in text is compared with the XML of the same message and with the numbers of its own text; an OPM given after the directory
is only read. The states of each OEM are compared with the solution of the library, at the dates written and between them, once Orekit has
turned its EME2000 to the GCRF. Needs orekit_jpype (13.1.9.1 used) and ccsds-ndm (3.1.1 used). The data directory only has to hold the
leap seconds (tai-utc.dat of the USNO, or UTC-TAI.history of the IERS): of the centre of a message Orekit asks its name and its GM, given here.
"""
import glob
import math
import os
import sys

import jpype
import orekit_jpype

orekit_jpype.initVM()

from ccsds_ndm.ndm_io import NdmIo
from java.io import File
from org.orekit.bodies import CelestialBody, CelestialBodyFactory, CelestialBodyLoader
from org.orekit.data import DataContext, DataSource, DirectoryCrawler
from org.orekit.files.ccsds.ndm import ParserBuilder
from org.orekit.frames import FramesFactory
from org.orekit.time import AbsoluteDate, DateTimeComponents, TimeScalesFactory
from org.orekit.utils import Constants


def earth_without_ephemerides():
    """The Earth as the parsers need it, its name and its GM, without the JPL ephemerides that Orekit would read for it."""
    body = jpype.JProxy(CelestialBody, dict={"getName": lambda: "Earth", "getGM": lambda: Constants.EGM96_EARTH_MU})
    CelestialBodyFactory.addCelestialBodyLoader(CelestialBodyFactory.EARTH, jpype.JProxy(CelestialBodyLoader, dict={"loadCelestialBody": lambda name: body}))


def builder():
    return ParserBuilder().withMu(Constants.EGM96_EARTH_MU).withDefaultMass(1.0)


def rows(path):
    """The keywords and the values of a text, units aside, in order."""
    with open(path, encoding="ascii") as text:
        for line in text:
            key, equals, value = line.partition("=")
            if equals and not line.startswith("COMMENT"):
                yield key.strip(), value.split("[")[0].strip()


def orekit_opm(path):
    """What Orekit reads of an OPM: its texts and dates, and its numbers in the units of the message."""
    opm = builder().buildOpmParser().parseMessage(DataSource(File(path)))
    metadata, data = opm.getMetadata(), opm.getData()
    state = data.getStateVectorBlock()
    texts = [opm.getHeader().getOriginator(), metadata.getObjectName(), metadata.getObjectID(), metadata.getCenter().getName(),
             metadata.getReferenceFrame().getName(), metadata.getTimeSystem().name(), state.getEpoch()]
    pv = state.toTimeStampedPVCoordinates()
    numbers = [v / 1000 for v in (*pv.getPosition().toArray(), *pv.getVelocity().toArray())]
    elements = data.getKeplerianElementsBlock()
    if elements is not None:
        numbers += [elements.getA() / 1000, elements.getE(), *(math.degrees(v) for v in (elements.getI(), elements.getRaan(), elements.getPa(), elements.getAnomaly()))]
    spacecraft = data.getSpacecraftParametersBlock()
    if spacecraft is not None:
        numbers += [spacecraft.getMass()]
    covariance = data.getCovarianceBlock()
    if covariance is not None:
        matrix = covariance.getCovarianceMatrix()
        numbers += [matrix.getEntry(i, j) / 1e6 for i in range(6) for j in range(i + 1)]
    for maneuver in data.getManeuvers():
        texts += [maneuver.getEpochIgnition(), maneuver.getReferenceFrame().getName()]
        numbers += [maneuver.getDuration(), maneuver.getDeltaMass(), *(v / 1000 for v in maneuver.getDV().toArray())]
    return [str(t) for t in texts], numbers


def second_opm(path):
    """The numbers of the state, of the covariance and of the maneuvers that ccsds-ndm reads."""
    with open(path, encoding="utf-8-sig") as text:  # the byte order mark of the XML, which ccsds-ndm does not take
        message = NdmIo().from_string(text.read())
    data = message.body.segment.data
    state = data.state_vector
    blocks = [[state.x, state.y, state.z, state.x_dot, state.y_dot, state.z_dot]]
    if data.covariance_matrix is not None:
        axes = ("x", "y", "z", "x_dot", "y_dot", "z_dot")
        blocks.append([getattr(data.covariance_matrix, f"c{a}_{b}") for i, a in enumerate(axes) for b in axes[: i + 1]])
    blocks += [[m.man_duration, m.man_delta_mass, m.man_dv_1, m.man_dv_2, m.man_dv_3] for m in data.maneuver_parameters]
    return [float(v.value) for block in blocks for v in block]


def close(first, second, tolerance):
    return len(first) == len(second) and all(math.isclose(a, b, rel_tol=tolerance, abs_tol=1e-300) for a, b in zip(first, second))


def text_numbers(path, prefixes):
    return [float(value) for key, value in rows(path) if key.startswith(prefixes) and "FRAME" not in key and "EPOCH" not in key]


def check_opm(path):
    texts, numbers = orekit_opm(path)
    xml_texts, xml_numbers = orekit_opm(path[:-4] + ".xml")
    state = ("X", "Y", "Z", "CX", "CY", "CZ", "MAN_")
    written = text_numbers(path, state)
    # Orekit keeps its numbers in SI units: the last digits of a number in km are those of the change of units, twice
    everything = text_numbers(path, (*state, "SEMI_MAJOR", "ECC", "INCL", "RA_OF", "ARG_OF", "TRUE_AN", "MASS"))
    return (len(numbers), texts == xml_texts and close(numbers, xml_numbers, 1e-15), close(numbers, everything, 1e-14),
            close(second_opm(path), written, 0) and close(second_opm(path[:-4] + ".xml"), written, 1e-15))


def check_oem(path, utc):
    message = builder().buildOemParser().parseMessage(DataSource(File(path)))
    segments = list(message.getSegments())
    propagators = [s.getPropagator() for s in segments]
    gcrf = FramesFactory.getGCRF()
    worst = [0.0, 0.0]
    with open(path[:-4] + ".ref", encoding="ascii") as reference:
        for number, line in enumerate(reference):
            block, epoch, *values = line.split()
            date = AbsoluteDate(DateTimeComponents.parseDateTime(epoch), utc)
            position = propagators[int(block)].getPVCoordinates(date, gcrf).getPosition()
            worst[number % 2] = max(worst[number % 2], math.dist(position.toArray(), [float(v) for v in values[:3]]))
    states = sum(len(list(s.getCoordinates())) for s in segments)
    covariances = sum(len(list(s.getCovarianceMatrices())) for s in segments)
    second = NdmIo().from_path(path).body.segment
    return (len(segments), states, covariances, *worst,
            [sum(len(s.data.state_vector) for s in second), sum(len(s.data.covariance_matrix) for s in second)] == [states, covariances])


def main():
    data, directory, *others = sys.argv[1:]
    DataContext.getDefault().getDataProvidersManager().addProvider(DirectoryCrawler(File(data)))
    earth_without_ephemerides()
    utc = TimeScalesFactory.getUTC()
    failed = 0
    print("OPM            numbers  XML the same  text the same  ccsds-ndm")
    for path in sorted(glob.glob(os.path.join(directory, "*.opm"))):
        count, *same = check_opm(path)
        failed += not all(same)
        print(f"{os.path.basename(path):13}  {count:7}  {'yes' if same[0] else 'NO':>12}  {'yes' if same[1] else 'NO':>13}  {'yes' if same[2] else 'NO':>9}")
    print("\nOEM      blocks  states  covariances  at the dates (m)  between them (m)  ccsds-ndm")
    for path in sorted(glob.glob(os.path.join(directory, "*.oem"))):
        blocks, states, covariances, at, between, second = check_oem(path, utc)
        failed += not second
        print(f"{os.path.basename(path):7}  {blocks:6}  {states:6}  {covariances:11}  {at:16.2e}  {between:16.2e}  {'yes' if second else 'NO':>9}")
    for path in others:
        for name, reader in (("Orekit", lambda p: len(orekit_opm(p)[1])), ("ccsds-ndm", lambda p: len(second_opm(p)))):
            try:
                print(f"{os.path.basename(path)}: {name} reads {reader(path)} numbers")
            except Exception as error:  # the refusal of the reader
                print(f"{os.path.basename(path)}: {name} refuses: {str(error)[:200]}")
    sys.exit(failed)


if __name__ == "__main__":
    main()
