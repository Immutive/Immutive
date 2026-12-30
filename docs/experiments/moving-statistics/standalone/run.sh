set -eu
here=$(cd "$(dirname "$0")" && pwd)
test -e R0/checks/bin/Release/net8.0/MathNet.Numerics.dll
mkdir separate
cd separate
mkdir isolated consumer phase R0
cp ../R0/checks/bin/Release/net8.0/MathNet.Numerics.dll R0/
cp "$here/Isolated.csproj.in" isolated/Isolated.csproj
sed 's/namespace MathNet.Numerics.Statistics;/namespace StandaloneProbe;/' \
    "$here/../submissions/A0/MovingStatistics.cs" > isolated/MovingStatistics.cs
cp "$here/Program.cs" consumer/
cp "$here/Phase.cs" phase/Program.cs
(cd isolated && dotnet build Isolated.csproj -c Release --source "$PWD" -m:1 &&
 dotnet list package --include-transitive)
export DOTNET_TieredCompilation=0
for runner in consumer phase; do
  cp "$here/Consumer.csproj.in" "$runner/Consumer.csproj"
  (cd "$runner" && dotnet build Consumer.csproj --source "$PWD" -p:Original=true -m:1 -c Release -o "../$runner-baseline" &&
   dotnet build Consumer.csproj --source "$PWD" -m:1 -c Release -o "../$runner-standalone")
  test ! -e "$runner-standalone/MathNet.Numerics.dll"
  test ! -e "$runner-baseline/Isolated.dll"
  cmp "$runner-baseline/MathNet.Numerics.dll" R0/MathNet.Numerics.dll
  cmp "$runner-standalone/Isolated.dll" isolated/bin/Release/net8.0/Isolated.dll
  if [ "$runner" = consumer ]; then
    out=throughput.csv
    echo 'arm,round,scenario,ns_op,B_op,checksum,min,max,variance' > "$out"
  else
    out=phase.csv
    echo 'arm,round,cycle,first_ns,middle_ns' > "$out"
  fi
  for round in 1 2 3 4; do
    order='baseline standalone'
    if [ $((round%2)) = 0 ]; then order='standalone baseline';fi
    for arm in $order; do
      taskset -c 2 dotnet "$runner-$arm/Consumer.dll" "$arm" "$round" >> "$out"
    done
  done
done
python3 "$here/summary.py"
