#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
mkdir -p artifacts/feed
dotnet pack ../../../products/StateMachines/src/Immutive.StateMachines -c Release -o "$PWD/artifacts/feed"
dotnet pack ../../../products/StructuralView/src/Immutive.Invariants -c Release -o "$PWD/artifacts/feed" -p:NuGetAudit=false -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
