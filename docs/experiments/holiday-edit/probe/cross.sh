set -eu
# Additional sensitivity check. Make the first large HashSet allocation happen
# on the same case in both processes, and exclude its priming batch.
mkdir cross
cp probe/Probe.csproj cross/
sed -e '/^Measure("/d' -e '/^var keys = /a\
var edge = Enumerable.Repeat(-1,32).Append(5).ToArray();\
Measure("prime", keys, edge, true, 1500);\
Measure("edge", keys, edge, true, 2000);\
Measure("miss", keys, Enumerable.Repeat(-1,32768).ToArray(), false, 200);' probe/Program.cs > cross/Program.cs
dotnet build cross -c Release --source "$PWD/feed" -m:1
cp -R cross/bin/Release/net10.0 cross/before
cp -R cross/before cross/after
cp after/Immutive.ValueCollections.dll cross/after/
cmp before/Immutive.ValueCollections.dll cross/before/Immutive.ValueCollections.dll
echo 'version,round,kind,n,ns_op,B_op' > cross.csv
export DOTNET_TieredCompilation=0
for i in 1 2 3 4 5 6 7 8;do
    order='before after'
    if [ $((i%2)) = 0 ];then order='after before';fi
    for v in $order;do
        taskset -c 2 dotnet "cross/$v/Probe.dll" "$v" "$i" > "cross/$v/$i.csv"
        grep -v '^#' "cross/$v/$i.csv" >> cross.csv
    done
done
