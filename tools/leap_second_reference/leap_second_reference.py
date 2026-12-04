"""CSPICE references of a UTC date inside a leap second (#616), for the CCSDS readers and Time.Parse.

For each leap second of the leapseconds kernel (DELTET/DELTA_AT: the 27 inserted from 1972-06-30 to 2016-12-31, and the model's step of
1971-12-31, where TAI - UTC goes from 9 s to 10 s as in the library's table; UTC then stepped by 0.1077580 s), the script reads
the UTC texts YYYY-MM-DDT23:59:60.f of its eve (f = 0, .5, .9999999) with str2et, converts the ET to TAI seconds past
J2000 with unitim, and prints the TAI calendar of that instant in 100 ns ticks (.NET's DateTime.Ticks, TAI calendar),
next to the closed form: the eve's 23:59:59 + 1 s + f, plus TAI - UTC before the leap second (DELTA_AT of the entry
before). Then the extras: the carry of a fraction of 8 digits, the day-of-year form and the 1971-12-31 step (by SPICE), and two
offset forms (by the closed form: str2et reads no offset). Then the controls: 23:59:60.5 on a day without a leap second (str2et normalises it to 00:00:00.5 of
the next day, CSPICE's rule) and 23:59:60.5 tagged TDB or TDT (SPICE(BADTIMESTRING): no second 60 in a uniform scale).

The ticks of SPICE are rounded to the nearest tick: an ET near 5e8 s resolves 6e-8 s, so the check is |SPICE - closed
form| <= 1 tick.

Run from the repository root (spiceypy 8.3.0 with CSPICE N0067):
  python3 -I tools/leap_second_reference/leap_second_reference.py \
      IO.Astrodynamics.Net/IO.Astrodynamics.Tests/Data/SolarSystem/latest_leapseconds.tls
"""
import datetime
import json
import sys

import spiceypy as sp

TICKS_PER_SECOND = 10_000_000
EPOCH = datetime.datetime(1, 1, 1)
J2000_TAI = datetime.datetime(2000, 1, 1, 12, 0, 0)  # the TAI epoch of unitim's TAI seconds


def ticks(dt):
    delta = dt - EPOCH
    return (delta.days * 86400 + delta.seconds) * TICKS_PER_SECOND + delta.microseconds * 10


def spice_tai_ticks(text):
    tai = sp.unitim(sp.str2et(text), "ET", "TAI")
    return ticks(J2000_TAI) + round(tai * TICKS_PER_SECOND)


def main(lsk):
    sp.furnsh(lsk)
    table = sp.gdpool("DELTET/DELTA_AT", 0, 100)
    # The dates of DELTET/DELTA_AT are @-dates: seconds past J2000 of a calendar without leap seconds
    entries = [(table[i], datetime.datetime(2000, 1, 1, 12) + datetime.timedelta(seconds=table[i + 1]))
               for i in range(0, len(table), 2)]
    # Before its first entry the kernel's TAI - UTC is 9 s (DELTA_T_A's first offset less one), as the library's table:
    # 1971-12-31T23:59:60 is its first leap second
    entries = [(9.0, None)] + entries
    rows, worst = [], 0
    for (before, _), (after, date) in zip(entries, entries[1:]):
        eve = date - datetime.timedelta(days=1)
        for fraction in ("0", "5", "9999999"):
            text = f"{eve:%Y-%m-%d}T23:59:60.{fraction}"
            closed = ticks(eve.replace(hour=23, minute=59, second=59)) + TICKS_PER_SECOND \
                + int(fraction.ljust(7, "0")) + round(before) * TICKS_PER_SECOND
            spice = spice_tai_ticks(text)
            worst = max(worst, abs(spice - closed))
            rows.append({"utc": text, "taiTicks": closed, "spiceTaiTicks": spice, "taiMinusUtcBefore": before})
    # The carry of a fraction of more than 7 digits on the eve (in TAI, on the day of 86401 s: 23:59:59.99999999 is
    # 23:59:60.0, 23:59:60.99999999 is 00:00:00.0 of the next day) and the day-of-year form, read by SPICE; the offset
    # forms, which str2et does not read, by the closed form alone (local time minus its offset: 2017-01-01T00:59:60.5+01:00
    # is 2016-12-31T23:59:60.5 UTC, and 2016-12-31T23:59:60.5+01:00 is 22:59:60.5 UTC, no leap second)
    extras = []
    for text in ("2016-12-31T23:59:59.99999999", "2016-12-31T23:59:60.99999999", "2016-366T23:59:60.5",
                 "1971-12-31T23:59:60.5"):
        extras.append({"utc": text, "spiceTaiTicks": spice_tai_ticks(text),
                       "spiceUtc": sp.et2utc(sp.str2et(text), "ISOC", 7)})
    eve = datetime.datetime(2016, 12, 31, 23, 59, 59)
    extras.append({"utc": "2017-01-01T00:59:60.5+01:00", "taiTicks": ticks(eve) + 15 * TICKS_PER_SECOND // 10
                   + 36 * TICKS_PER_SECOND})
    extras.append({"utc": "2016-12-31T23:59:60.5+01:00", "refused": "22:59:60.5 UTC, no leap second"})
    controls = []
    for text in ("2015-12-31T23:59:60.5", "2016-06-30T23:59:60.5", "2016-12-31 23:59:60.5 TDB",
                 "2016-12-31 23:59:60.5 TDT", "2016-12-31T12:30:60.5"):
        try:
            et = sp.str2et(text)
            controls.append({"text": text, "spice": sp.et2utc(et, "ISOC", 7)})
        except sp.stypes.SpiceyError as e:
            controls.append({"text": text, "spice": e.short})
    json.dump({"toolkit": sp.tkvrsn("TOOLKIT"), "leapSeconds": len(entries) - 1, "worstTicks": worst,
               "rows": rows, "extras": extras, "controls": controls}, sys.stdout, indent=1)
    print()


if __name__ == "__main__":
    main(sys.argv[1])
