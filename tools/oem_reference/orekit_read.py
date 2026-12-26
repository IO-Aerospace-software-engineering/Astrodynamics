"""Orekit reads the documents of the probe, and its states between two lines against the solution of the library.

    python3 orekit_read.py <orekit data directory> <directory of the probe>

Needs orekit_jpype (13.1.9.1 used). Also prints the rotation between Orekit's GCRF and EME2000, against IAU 2006's frame bias.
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


def read(path, utc):
    message = ParserBuilder().withMu(Constants.EGM96_EARTH_MU).buildOemParser().parseMessage(DataSource(File(path)))
    segments = list(message.getSegments())
    propagators = [s.getPropagator() for s in segments]
    frames = [s.getFrame() for s in segments]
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
    return len(segments), segments[0].getInterpolationSamples(), position, velocity, shared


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
    print("document          blocks  states used  position (m)  velocity (m/s)  blocks share the date of their burn")
    for path in sorted(glob.glob(os.path.join(directory, "*_ICRF_*.oem"))):
        blocks, samples, position, velocity, shared = read(path, utc)
        print(f"{os.path.basename(path):16}  {blocks:6}  {samples:11}  {position:12.2e}  {velocity:14.2e}  {'yes' if shared else 'no'}")
    angle, gap = frame_bias()
    print(f"\nEME2000 and GCRF of Orekit: {angle:.3f} mas apart ({angle * MAS * 6778e3:.2f} m at 6 778 km, {angle * MAS * 42164e3:.2f} m at 42 164 km),"
          f" {gap:.4f} mas from the IAU 2006 frame bias")


if __name__ == "__main__":
    main()
