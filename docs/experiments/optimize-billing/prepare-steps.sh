#!/bin/sh
# Run in docs/experiments/optimize-billing from a clone containing both research revisions.
set -eu
test "$#" = 1 && test -f "$1" || { echo "Pass the local StateMachines 0.1.0-rc.1 nupkg" >&2; exit 1; }
test ! -d artifacts/nuget || { echo "Use a fresh checkout with no previous interop cache" >&2; exit 1; }
mkdir -p artifacts/nuget artifacts/feed artifacts/Full
export NUGET_PACKAGES="$PWD/artifacts/nuget" DOTNET_CLI_HOME="$PWD/artifacts/cli"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
cp "$1" artifacts/feed/Immutive.StateMachines.0.1.0-rc.1.nupkg
git -C ../../.. archive fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b products/Optimize | tar -xf - -C artifacts
git -C ../../.. archive 6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5 \
    products/Immutability products/Purity products/StructuralView products/ValueCollections | tar -xf - -C artifacts
(
    cd artifacts/products/Optimize
    dotnet pack src/Immutive.Optimize -c Release -o ../../feed \
        -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
)
# Restore the five products before allowing only our private feed for the tested build.
cp Billing.csproj artifacts/Full/
dotnet restore artifacts/Full -p:Products="$PWD/artifacts/products" \
    -p:BillingFeatures=VALUES+IMM+PURE+RULES+EDIT \
    -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
python3 -B check-steps.py
