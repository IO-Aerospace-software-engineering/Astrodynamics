# Geoid reference measurements (#998)

`geoid_measure.py` makes the measurements of the design of
[#998](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/998) (geoid undulation and orthometric
height). It is a developer tool, run by hand; the build and the tests never run it.

## Data

Not committed. NGA's own host (`earth-info.nga.mil`) did not answer from the session container (the proxy connected,
no response), so the grids come from two mirrors of NGA's EGM2008 geoid:

```bash
mkdir -p /tmp/geoid && cd /tmp/geoid
curl -sO https://cdn.proj.org/us_nga_egm08_25.tif     # PROJ: NGA's 2.5' grid (egm08_25.gtx), float32 GeoTIFF, 81 MB
curl -sLO https://downloads.sourceforge.net/project/geographiclib/geoids-distrib/egm2008-1.tar.bz2   # GeographicLib 1'
tar -xjf egm2008-1.tar.bz2                             # geoids/egm2008-1.pgm, uint16, 3 mm steps, 467 MB
pip install numpy scipy tifffile imagecodecs
```

The PROJ file states "Derived from work by NGA. Public Domain" in its TIFF `Copyright` tag; the licence of NGA's EGM2008 grid is confirmed by S. Guillet, 2026-12-17.
NGA's test points of `hsynth_WGS84.f` (six entries, four distinct points) (EGM2008 to degree 2190, `isw = 82`, tide free) are those quoted by NRL's
TrackerComponentLibrary (`Gravity/getEGMGeoidHeight.m`); the constants are those of `hsynth_WGS84.f` (Holmes and
Pavlis, 2008): the WGS84 normal field of a = 6378137 m, GM = 3.986004418e14 m³/s², ω = 7.292115e-5 rad/s,
C̄20 = −0.484166774985e-3, the zero-degree term ζ0 = −0.41 m.

## Run

```bash
M=IO.Astrodynamics.Net/IO.Astrodynamics/Physics/Models/EGM2008_to70_TideFree
python3 tools/geoid_reference/geoid_measure.py a1 /tmp/geoid/us_nga_egm08_25.tif $M      # writes diff70.npy
python3 tools/geoid_reference/geoid_measure.py degrees /tmp/geoid/us_nga_egm08_25.tif x  # needs diff70.npy
python3 tools/geoid_reference/geoid_measure.py tide /tmp/geoid/us_nga_egm08_25.tif           # needs both .npy
python3 tools/geoid_reference/geoid_measure.py grids /tmp/geoid/us_nga_egm08_25.tif
# an ISG 2.0 file of NGA's nodes over an extent (deg) at a step (minutes, a multiple of 2.5), extent and steps in dms:
#   isg <grid> <out.isg> <lat min> <lat max> <lon min> <lon max> <step>
python3 tools/geoid_reference/geoid_measure.py isg /tmp/geoid/us_nga_egm08_25.tif egm2008_2.5min.isg -90 90 -180 180 2.5
python3 tools/geoid_reference/geoid_measure.py nodes /tmp/geoid/us_nga_egm08_25.tif /tmp/geoid/geoids/egm2008-1.pgm
```

## Converting NGA's grid for the library

The library embeds no geoid (decided by S. Guillet, 2026-12-17): the user loads an ISG 2.0 file. Mode `isg` writes NGA's
nodes, unchanged (%10.4f), as an ISG 2.0 file over any extent, at any multiple of 2.5′: the globe at 2.5′ is
4321 × 8641 nodes, about 410 MB. The test extracts it writes (to be committed under `Data/Geoid/` with the
implementation): 35° N to 39° N, 121° W to 115° W at 2.5′ (97 × 145, 156 kB) and at 15′ (17 × 25, 6 kB); the globe at 2°
(91 × 181, 182 kB). The licence of NGA's EGM2008 grid is confirmed by S. Guillet, 2026-12-17.

## Results (2026-12-16, Linux x64, numpy 2.5.3)

Statistics are area weighted (cos φ) over the 4321 × 8640 nodes of the 2.5′ grid, in metres.

**A1, the degree-70 geoid of the embedded coefficients** (ζ* of `hsynth` plus ζ0, without the zeta-to-N term, whose
coefficients are on NGA's host) − NGA's 2.5′ grid:

| | mean | RMS | 50 % | 95 % | 99 % | 99.9 % | max |
|---|---|---|---|---|---|---|---|
| global | 0.053 | 1.203 | 0.406 | 2.427 | 4.923 | 8.579 | 20.123 |
| omission alone (the grid's own content to degree 70 − grid, 15′ nodes) | 0.000 | 1.178 | 0.399 | 2.364 | 4.792 | 8.605 | 19.994 |
| the rest (degree 70 − the grid's content to degree 70) | 0.053 | 0.246 | 0.026 | 0.242 | 1.255 | 2.906 | 3.556 |

The omission at higher degrees (the grid's own content to degree L − grid): L = 120 RMS 0.713, max 13.89; L = 180
0.430, 7.69; L = 360 0.160, 3.12.

Worst places of A1: Hawaii (19.54° N, 155.54° W) −20.1 m, Sierra Nevada de Santa Marta (10.83° N, 73.67° W) −19.9 m,
Everest −9.6 m. Paris +0.09 m, Kourou +1.26 m, Cape Canaveral +0.26 m, Baikonur −0.27 m.

NGA's test points (hsynth, degree 2190): degree 70 is −1.94 m off at (37° N, 119° W), +0.12 m at (36° N, 117.0167° W),
−0.44 m at the north pole and +0.72 m at the south pole; the 2.5′ grid (bicubic) within 0.5 mm of all six.

**Zero-degree term and tide system.** The weighted mean of (degree 70 without ζ0) − grid is +0.463 m: the grid
includes NGA's −0.41 m (the 5 cm left over is the mean of the zeta-to-N term). The grid is tide free: its source file
name (`…_WGS84_TideFree`) and `hsynth_WGS84.f` (its zero-tide conversion of C̄20, `dc20`, commented out) say so. Mode
`tide` corroborates it only: least-squares fits (with a constant) of the per-row median and mean of (degree 70 − the
grid's content to degree 70) on the zero-tide − tide-free signature 0.3 (9.9 − 29.6 sin² φ) cm, 0 for a tide-free grid
and −1 for a zero-tide one:

| Band | ±40° | ±50° | ±60° | ±70° | ±80° | ±90° |
|---|---|---|---|---|---|---|
| median per row | −0.174 | −0.128 | −0.063 | −0.077 | −0.494 | −0.775 |
| mean per row | −2.947 | −0.985 | −0.213 | −0.113 | −0.921 | −1.201 |

The median between ±50° and ±70° (mostly oceans) is near 0; the mean, and the bands that hold Antarctica (+0.38 m at
80° S: the zeta-to-N term of the ice sheet, which degree 70 lacks) or a narrow band where the signature barely varies,
are not conclusive.

**A3, coarser grids subsampled from the 2.5′ grid** (each coarse node is an NGA node), interpolated at every 2.5′
node off the coarse grid:

| Grid | Nodes | Bilinear RMS / 99 % / max | Bicubic RMS / 99 % / max | int16 cm, row deltas, gzip |
|---|---|---|---|---|
| 5′ | 2161 × 4320 | 0.0128 / 0.053 / 0.478 | 0.0047 / 0.019 / 0.287 | 6.01 MB |
| 10′ | 1081 × 2160 | 0.0418 / 0.173 / 1.507 | 0.0256 / 0.106 / 1.307 | 2.04 MB |
| 15′ | 721 × 1440 | 0.0797 / 0.332 / 2.670 | 0.0556 / 0.232 / 1.654 | 1.03 MB |
| 30′ | 361 × 720 | 0.2167 / 0.923 / 6.639 | 0.1727 / 0.733 / 4.175 | 0.31 MB |
| 1° | 181 × 360 | 0.5223 / 2.269 / 15.171 | 0.4635 / 2.022 / 12.656 | 0.09 MB |

The bicubic is Catmull-Rom (Keys, a = −1/2), across a pole through the node of longitude + 180°. The 15′ grid in mm,
row deltas (int16 after a first int32 column), gzip: 1.51 MB, quantisation 0.5 mm; as ISG 2.0 text with three decimals: 7.52 MB, 2.86 MB gzipped. The cm quantisation is
5 mm at most. On NGA's test points the 15′ grid is within 0.5 mm at the nodes and 8.9 cm off at (36° N, 117.0167° W),
between nodes.

**A2, the 2.5′ grid itself**, interpolated at 4 570 736 nodes of GeographicLib's 1′ grid off the 2.5′ nodes:
bilinear RMS 0.0032, 99 % 0.013, max 0.101; bicubic RMS 0.0010, 99 % 0.0023, max 0.022 (with the 3 mm steps of
GeographicLib's file). At the common 5′ nodes the two mirrors agree within 2 mm (GeographicLib's 3 mm steps).
