#!/bin/bash
# One density profile of the Mars Climate Database v6.2 web interface (LMD/OU/IAA/ESA/CNES), diurnal mean, from
# 80 to 400 km above the areoid at longitude 0 (zkey=2).
# Usage: mcd_query.sh <Ls deg> <latitude deg> <scenario: 1 clim ave EUV, 2 clim min EUV, 3 clim max EUV> <output file>
set -e
base="https://www-mars.lmd.jussieu.fr/mcd_python"
page=$(curl -sS -m 120 -G "$base/cgi-bin/mcdcgi.py" \
  --data-urlencode "var1=rho" --data-urlencode "var2=none" --data-urlencode "var3=none" --data-urlencode "var4=none" \
  --data-urlencode "datekeyhtml=1" --data-urlencode "ls=$1" --data-urlencode "localtime=0" \
  --data-urlencode "year=" --data-urlencode "month=" --data-urlencode "day=" --data-urlencode "hours=" \
  --data-urlencode "minutes=" --data-urlencode "seconds=" --data-urlencode "julian=" --data-urlencode "martianyear=" \
  --data-urlencode "sol=" --data-urlencode "latitude=$2" --data-urlencode "longitude=0" \
  --data-urlencode "altitude=80000 400000" --data-urlencode "zkey=2" --data-urlencode "spacecraft=none" \
  --data-urlencode "isfixedlt=off" --data-urlencode "dust=$3" --data-urlencode "hrkey=1" --data-urlencode "averaging=loct" \
  --data-urlencode "zonmean=off" --data-urlencode "diumean=off" --data-urlencode "animation=off" \
  --data-urlencode "animframes=12" --data-urlencode "colorm=jet" --data-urlencode "proj=cyl" --data-urlencode "plat=" \
  --data-urlencode "plon=" --data-urlencode "trans=" --data-urlencode "iswind=off" --data-urlencode "latpoint=" \
  --data-urlencode "lonpoint=")
file=$(echo "$page" | grep -o "txt/[0-9a-f]*\.txt" | head -1)
curl -sS -m 60 "$base/$file" -o "$4"
