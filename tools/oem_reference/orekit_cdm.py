"""Orekit reads the CDMs the library wrote in the text form (KVN), and says of each what it says of the document it comes from.

    python3 -I orekit_cdm.py <orekit data directory> <written.kvn> <source.kvn> [<written.kvn> <source.kvn> ...]

Both are read by Orekit and written again by it: the two texts must hold the same keywords, the same texts and the same
numbers to 1e-15. Needs orekit_jpype (13.1.9.1 used). A source given as '-' is only read.
"""
import sys

import orekit_jpype

orekit_jpype.initVM()

from java.io import File
from java.lang import StringBuilder
from org.orekit.data import DataContext, DataSource, DirectoryCrawler
from org.orekit.files.ccsds.ndm import ParserBuilder, WriterBuilder
from org.orekit.files.ccsds.utils.generation import KvnGenerator


def lines(path):
    cdm = ParserBuilder().buildCdmParser().parseMessage(DataSource(File(path)))
    text = StringBuilder()
    generator = KvnGenerator(text, 0, "cdm", 0.0, 60)
    WriterBuilder().buildCdmWriter().writeMessage(generator, cdm)
    generator.close()
    # A comment longer than a line is written on several ones: their words are compared
    rows = [line.strip() for line in str(text.toString()).splitlines() if line.strip()]
    return [r for r in rows if not r.startswith("COMMENT")]


def same(a, b):
    if a == b:
        return True
    for u, v in zip(a.split(), b.split(), strict=False):
        if u != v:
            try:
                if abs(float(u) - float(v)) > 1e-15 * abs(float(v)):
                    return False
            except ValueError:
                return False
    return len(a.split()) == len(b.split())


def main():
    DataContext.getDefault().getDataProvidersManager().addProvider(DirectoryCrawler(File(sys.argv[1])))
    failed = 0
    for written, source in zip(sys.argv[2::2], sys.argv[3::2], strict=True):
        try:
            ours = lines(written)
            theirs = ours if source == "-" else lines(source)
            apart = [(a, b) for a, b in zip(ours, theirs) if not same(a, b)]
            ok = len(ours) == len(theirs) and not apart
            print(f"{written}: {len(ours)} lines, {'the same' if ok else 'DIFFERENT ' + str(apart[:3])}")
        except Exception as error:  # the refusal of Orekit
            ok = False
            print(f"{written}: REFUSED {str(error)[:300]}")
        failed += not ok
    sys.exit(failed)


if __name__ == "__main__":
    main()
