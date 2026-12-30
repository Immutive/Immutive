#!/bin/sh
set -eu
cd "$(dirname "$0")"
mkdir -p obj/prior
ref=b930af7179e1b490969f32ea442a852f5ce09e994e7a0169e6a6b131de050a13
root=docs/experiments/state-machines
for name in Contracts Decision RecoveryContracts StateMachine; do
    git show "$ref:$root/src/Immutive.StateMachines/$name.cs" > "obj/prior/$name.cs"
done
git show "$ref:$root/samples/Operations/Business.cs" > obj/prior/Business.cs
dotnet run -c Release "$@"
