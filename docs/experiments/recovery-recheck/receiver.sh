#!/bin/sh
set -eu
cd "$(dirname "$0")"
mkdir -p obj
from=22210803b7b7c103173d77ddd83caa9c3b45c47aa55d97b25f4f7290d4841d43
prior=b930af7179e1b490969f32ea442a852f5ce09e994e7a0169e6a6b131de050a13
git show "$from:docs/experiments/business-composition/Receivers.cs" > obj/original.txt
git show "$prior:docs/experiments/state-machines/src/Immutive.StateMachines/Contracts.cs" > obj/contracts.txt
{
    grep '^public readonly record struct RequestKey(' obj/contracts.txt
    sed -n '/^internal static class Receivers/,/^    static bool Manual(/p' obj/original.txt |
        sed 's/^internal static class Receivers/internal static partial class Receivers/'
    echo '}'
} > obj/ReceiverModel.cs
export DOTNET_TieredCompilation=0
dotnet run --project Receiver.csproj -c Release "$@"
