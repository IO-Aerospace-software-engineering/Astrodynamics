# Near-parabolic mean elements reference

`reference.py` gives the references of #845: mean elements of the near-parabolic band 1 − 1e-6 < e < 1 given by a mean
motion (an OMM's `MEAN_MOTION`), about the Earth (`BODY399_GM` of `gm_de440.tpc`). For each set it prints, at 50 digits
(mpmath), the semi-major axis ∛(μ/n²), the perigee radius a (1 − e), the true anomaly (rad) of the mean anomaly read by Kepler's
equation (the reading of the OMM's theory) and read as Barker's D + D³/3 (the reading of the library within the band,
#368, #459), and the error code of Vallado's `sgp4init` (python `sgp4` 2.27, WGS72OLD, mode `a`) on those elements. It
also prints the largest perigee radius of a bound Earth orbit in the band (apoapsis inside the Hill sphere).

Developer tool, run by hand; the build and the tests never run it.

```bash
python3 -I tools/near_parabolic_mean_elements/reference.py
```

Requires mpmath 1.4 and sgp4 2.27.

Its values at the edge of the band, e = 1 − 1e-6 taken as the double (0.99999899999999997), are the expected values of
`OmmMeanElementsAndEpochTests.ToMeanElements_MeanMotionAtTheEdgeOfTheBand_IsTheEllipseOfKeplersEquation`.
