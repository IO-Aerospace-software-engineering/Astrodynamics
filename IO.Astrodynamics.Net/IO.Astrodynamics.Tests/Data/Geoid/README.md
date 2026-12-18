# Extracts of NGA's EGM2008 geoid grid (#998)

Frozen extracts of the EGM2008 geoid undulations of the U.S. National Geospatial-Intelligence Agency (NGA), 2.5′ grid
(`egm08_25`, tide free, WGS84), as PROJ distributes it (`https://cdn.proj.org/us_nga_egm08_25.tif`, SHA-256
`4191d471eefebf24091b56dbc604353cb3b8cf8cc70e448bb9ae56a272bef17a`, downloaded on 2026-12-16). Each value is NGA's own
node, written `%10.4f` in the ISG 2.0 format by `tools/geoid_reference/geoid_measure.py isg` on 2026-12-17. The licence
of NGA's EGM2008 grid: confirmed by S. Guillet, 2026-12-17. Never downloaded by the tests, so expected values do not move.

| File | Extent | Step | Nodes | Read for |
|---|---|---|---|---|
| `egm2008_california_2.5min.isg` | 35° N to 39° N, 121° W to 115° W | 2.5′ | 97 × 145 | NGA's test points at (37° N, 119° W) and (36° N, 117.0167° W); the edges of a regional grid |
| `egm2008_california_15min.isg` | the same | 15′ | 17 × 25 | the interpolation error against the 2.5′ nodes it skips |
| `egm2008_global_2deg.isg` | the globe | 2° | 91 × 181 | the poles (NGA's test points at 90° N and 90° S), the bicubic across a pole, the antimeridian |

Read by `GeoidModelTests`.
