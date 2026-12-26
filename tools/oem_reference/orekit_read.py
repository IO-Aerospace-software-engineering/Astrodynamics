"""Orekit reads the documents of the probe in both forms, and its states between two lines against the solution of the library.

    python3 orekit_read.py <orekit data directory> <directory of the probe>

Needs orekit_jpype (13.1.9.1 used). ccsds-ndm (3.1.1 used), when it is there, reads them too. Also prints the rotation between Orekit's GCRF and EME2000, against IAU 2006's frame bias.
"""
import glob
import math
import os
import sys

import orekit_jpype

orekit_jpype.initVM()

from java.io import File
from org.hipparchus.geometry.euclidean.threed import Vector3D
from org.orekit.data import DataContext, DataSource, DirectoryCrawler
from org.orekit.files.ccsds.ndm import ParserBuilder
from org.orekit.frames import FramesFactory
from org.orekit.time import AbsoluteDate, DateTimeComponents, TimeScalesFactory
from org.orekit.utils import Constants

MAS = math.pi / 648000e3


def distance(vector, expected):
    return math.dist((vector.getX(), vector.getY(), vector.getZ()), expected)


def parse(path):
    message = ParserBuilder().withMu(Constants.EGM96_EARTH_MU).buildOemParser().parseMessage(DataSource(File(path)))
    return list(message.getSegments())


def content(segments):
    """Every date, state and covariance that Orekit reads, to compare the two forms of a document."""
    for segment in segments:
        yield str(segment.getMetadata().getReferenceFrame().getName()), []
        for state in segment.getCoordinates():
            yield str(state.getDate()), [*state.getPosition().toArray(), *state.getVelocity().toArray()]
        for covariance in segment.getCovarianceMatrices():
            yield str(covariance.getEpoch()), [v for row in covariance.getCovarianceMatrix().getData() for v in row]


def alike(first, second):
    """The same texts, and the same numbers to the 16 digits that the text form allows."""
    return first[0] == second[0] and all(math.isclose(a, b, rel_tol=1e-15 * 2) for a, b in zip(first[1], second[1], strict=True))


def covariances(segments, path):
    """The number of covariances, once each of their terms is that of the text (km, km/s), or a refusal."""
    rows, blocks = [], []
    with open(path, encoding="ascii") as text:
        for line in text:
            if line.startswith("COV_REF_FRAME"):
                rows = []
                blocks.append(rows)
            elif line.startswith(("COVARIANCE_STOP", "EPOCH")):
                rows = []
            else:
                rows.append(line.split())
    matrices = [c.getCovarianceMatrix() for s in segments for c in s.getCovarianceMatrices()]
    if len(matrices) != len(blocks):
        raise ValueError(f"{len(matrices)} covariances read, {len(blocks)} written")
    for matrix, block in zip(matrices, blocks):
        for i, row in enumerate(block[:6]):
            for j, term in enumerate(row):
                if not math.isclose(matrix.getEntry(i, j), float(term) * 1e6, rel_tol=1e-14):
                    raise ValueError(f"covariance term {i},{j}: {matrix.getEntry(i, j)} for {term}")
    return len(matrices)


def second_reader(path):
    """The number of states that ccsds-ndm reads, or None without it."""
    try:
        from ccsds_ndm.ndm_io import NdmIo
    except ImportError:
        return None
    message = NdmIo().from_path(path)
    return sum(len(s.data.state_vector) for s in message.body.segment)


def read(path, utc):
    segments = parse(path)
    propagators = [s.getPropagator() for s in segments]
    # The solution is in the ICRF: Orekit turns its EME2000 to it
    frames = [FramesFactory.getGCRF() if "_EME2000_" in path else s.getFrame() for s in segments]
    position = velocity = 0.0
    with open(path[:-4] + ".ref", encoding="ascii") as reference:
        for line in reference:
            block, epoch, *values = line.split()
            block, values = int(block), [float(v) for v in values]
            date = AbsoluteDate(DateTimeComponents.parseDateTime(epoch), utc)
            state = propagators[block].getPVCoordinates(date, frames[block])
            position = max(position, distance(state.getPosition(), values[:3]))
            velocity = max(velocity, distance(state.getVelocity(), values[3:]))
    shared = all(segments[i].getStop().equals(segments[i + 1].getStart()) for i in range(len(segments) - 1))
    same = all(alike(a, b) for a, b in zip(content(segments), content(parse(path[:-4] + ".xml")), strict=True))
    states = sum(len(list(s.getCoordinates())) for s in segments)
    second = [second_reader(path), second_reader(path[:-4] + ".xml")]
    return (len(segments), segments[0].getInterpolationSamples(), position, velocity, shared, same, covariances(segments, path),
            "absent" if None in second else "yes" if second == [states, states] else f"NO {second}")


def frame_bias():
    """Orekit's rotation from GCRF to EME2000, in milliarcseconds: its angle, and its distance from the IAU 2006 bias."""
    transform = FramesFactory.getGCRF().getTransformTo(FramesFactory.getEME2000(), AbsoluteDate.J2000_EPOCH)
    columns = [transform.transformVector(v) for v in (Vector3D.PLUS_I, Vector3D.PLUS_J, Vector3D.PLUS_K)]
    x, y, z = columns
    orekit = (z.getY() - y.getZ(), x.getZ() - z.getX(), y.getX() - x.getY())
    # Capitaine & Wallace (2006), IAU SOFA iauPfw06 at J2000: B = R1(-eps) R3(-psi) R1(phi) R3(gamma), to the first order
    arcsecond = math.pi / 648000
    gamma, phi, psi, eps = (a * arcsecond for a in (-0.052928, 84381.412819, -0.041775, 84381.406))
    first_order = (phi - eps, psi * math.sin(phi), gamma - psi * math.cos(phi))
    angle = math.hypot(*(v / 2 for v in orekit))
    gap = math.hypot(*(v / 2 - w for v, w in zip(orekit, first_order)))
    return angle / MAS, gap / MAS


def main():
    data, directory = sys.argv[1:]
    DataContext.getDefault().getDataProvidersManager().addProvider(DirectoryCrawler(File(data)))
    utc = TimeScalesFactory.getUTC()
    print("document             blocks  states used  position (m)  velocity (m/s)  date of a burn shared  XML the same  covariances  ccsds-ndm")
    for path in sorted(glob.glob(os.path.join(directory, "*.oem"))):
        # Its ITRF is not the ITRF93 of the kernels: read, not compared
        blocks, samples, position, velocity, shared, same, matrices, second = read(path, utc)
        compared = "_ITRF_" not in path
        print(f"{os.path.basename(path):19}  {blocks:6}  {samples:11}  {f'{position:.2e}' if compared else '-':>12}  {f'{velocity:.2e}' if compared else '-':>14}"
              f"  {'yes' if shared else 'no':>21}  {'yes' if same else 'NO':>12}  {matrices:11}  {second:>9}")
    angle, gap = frame_bias()
    print(f"\nEME2000 and GCRF of Orekit: {angle:.3f} mas apart ({angle * MAS * 6778e3:.2f} m at 6 778 km, {angle * MAS * 42164e3:.2f} m at 42 164 km),"
          f" {gap:.4f} mas from the IAU 2006 frame bias")


if __name__ == "__main__":
    main()
