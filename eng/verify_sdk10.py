"""安定版の .NET 10 SDK で、別アセンブリから生成した項目を使う。"""
import json
from pathlib import Path
import re
import shutil
import subprocess


def verify_sdk10(root, version, run):
    installed = subprocess.check_output(["dotnet", "--list-sdks"], cwd=root, text=True)
    patches = re.findall(r"^10\.0\.(\d+)\s", installed, re.MULTILINE)
    if not patches:
        raise RuntimeError("安定版の .NET 10 SDK が必要です。")
    sdk = f"10.0.{max(map(int, patches))}"

    # ほかの注文例は引き続き親ディレクトリの .NET 11 SDK で検証する。
    folder = root / "eng/sdk10"
    shutil.copytree(Path(__file__).with_name("sdk10"), folder, ignore=shutil.ignore_patterns("bin", "obj"))
    settings = {"sdk": {"version": sdk, "rollForward": "disable", "allowPrerelease": False}}
    (folder / "global.json").write_text(json.dumps(settings), encoding="utf-8")
    active = subprocess.check_output(["dotnet", "--version"], cwd=folder, text=True).strip()
    if active != sdk:
        raise RuntimeError(f".NET SDK {sdk} を指定しましたが、{active} が選ばれました。")
    print(f".NET SDK {active}", flush=True)
    run("dotnet", "build", "Consumer", "-c", "Release", "-warnaserror",
        "-p:ConsumerVersion=" + version, "-p:RestorePackagesPath=" + str(root / "packages"), cwd=folder)
    run("dotnet", "Consumer/bin/Release/net10.0/Consumer.dll", version, cwd=folder)
