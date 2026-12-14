export PATH=$HOME/.dotnet:$PATH DOTNET_TC_CallCountingDelayMs=0
cd "$(dirname "$0")"
for rep in 1 2; do
for c in "R4 None Sample3600s 15 15" "R4 StateTransitionOnly Sample3600s 15 15" "R4 Covariance Sample3600s 15 15" "R2 None Sample3600s 10 11" "R2 StateTransitionOnly Sample3600s 8 9" "R2 Covariance Sample3600s 8 9" "R4 None None 15 15" "R4 Covariance None 15 15" "R2 Covariance Sample60s 3 5"; do
 set -- $c
 for t in 9683725 b3d1da6 main fix; do echo -n "$rep $t "; (cd p-$t/out && dotnet Probe.dll cov $1 $2 $3 $4 $5); done
done; done
