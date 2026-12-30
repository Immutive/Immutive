set -eu
# Run once from a clean experiment directory, after the local packages are built.
cp -R probe/bin/Release/net10.0 before
cp -R before after
cp improved/lib/net10.0/Immutive.ValueCollections.dll after/
cmp before/Immutive.ValueCollections.dll out/C0/run/Immutive.ValueCollections.dll
if cmp -s before/Immutive.ValueCollections.dll after/Immutive.ValueCollections.dll;then exit 1;fi
echo 'version,round,kind,n,ns_op,B_op' > probes.csv
export DOTNET_TieredCompilation=0
for i in 1 2 3 4; do
    order='before after'
    if [ $((i%2)) = 0 ];then order='after before';fi
    for v in $order;do
        taskset -c 2 dotnet "$v/Probe.dll" "$v" "$i" > "$v/$i.csv"
        grep '^# proper' "$v/$i.csv"
        grep -v '^#' "$v/$i.csv" >> probes.csv
    done
done
