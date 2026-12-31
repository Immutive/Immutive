#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-}" in
  --offline) ;; # The source bundle includes both local packages.
  "")
    bash pack.sh
    dotnet pack ../../../products/StructuralView/src/Immutive.Invariants -c Release \
      -o "$PWD/artifacts/feed" -p:NuGetAudit=false -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
    ;;
  *) echo 'usage: bash review.sh [--offline]' >&2; exit 2 ;;
esac
dotnet --version
dotnet run -c Release --project Trial.csproj -- --review
z3 -version
dotnet run -c Release --project Proof/Proof.csproj
