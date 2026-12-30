set -eu
export DOTNET_TieredCompilation=0 DOTNET_PROCESSOR_COUNT=1
cd "$1"
test ! -e times.csv
test ! -e history.csv
echo 'round,arm,width,pattern,n,mean_ns,p99_ns,max_ns,update_B,create_B,live_B' >times.csv
echo 'round,arm,width,stride,n,saved,mean_ns,update_B,live_B' >history.csv
for i in 0 1 2 3; do
    dotnet bin/Release/net10.0/Run.dll time "$i" >> times.csv
    dotnet bin/Release/net10.0/Run.dll history "$i" >> history.csv
done
