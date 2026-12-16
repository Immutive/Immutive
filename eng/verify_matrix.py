"""各アプリが意図したターゲットでビルドされたか、プロジェクトの宣言と実行時設定で確認する。"""
import json
from xml.etree import ElementTree as ET

TARGETS = ("net10.0", "net11.0")


def check_targets(project, targets=TARGETS):
    metadata = ET.parse(project)
    tfms = metadata.findtext(".//TargetFrameworks") or metadata.findtext(".//TargetFramework", "")
    if sorted(tfms.split(";")) != sorted(targets):
        raise RuntimeError(f"{project.name} の対象は {targets} です。宣言 {tfms}")


def check_runtime(dll, target):
    config = json.loads(dll.with_suffix(".runtimeconfig.json").read_text(encoding="utf-8-sig"))
    options = config["runtimeOptions"]
    if (options["tfm"] != target or options["framework"]["name"] != "Microsoft.NETCore.App"
            or not options["framework"]["version"].startswith(target.removeprefix("net") + ".")):
        raise RuntimeError(f"{dll} の実行設定が {target} ではありません。{options}")


def launch(dll, target):
    check_runtime(dll, target)
    # 他のメジャー / マイナーの runtime に移行させない。
    return ["dotnet", "--roll-forward", "LatestPatch", dll]
