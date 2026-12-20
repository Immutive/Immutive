"""各アプリが意図したターゲットでビルドされたか、プロジェクトの宣言と実行時設定で確認する。"""
import json
from xml.etree import ElementTree as ET

TARGETS = ("net10.0", "net11.0")


def check_targets(project, targets=TARGETS):
    metadata = ET.parse(project)
    tfms = metadata.findtext(".//TargetFrameworks") or metadata.findtext(".//TargetFramework", "")
    if sorted(tfms.split(";")) != sorted(targets):
        raise RuntimeError(f"{project.name} の対象は {targets} です。宣言 {tfms}")


def check_runtime(dll, target, *, shared_framework=None):
    config = json.loads(dll.with_suffix(".runtimeconfig.json").read_text(encoding="utf-8-sig"))
    options = config["runtimeOptions"]
    expected = ["Microsoft.NETCore.App"]
    if shared_framework:
        expected.append(shared_framework)
        frameworks = options.get("frameworks", [])
    else:
        frameworks = [options.get("framework", {})]
    version = target.removeprefix("net") + "."
    if (options["tfm"] != target or sorted(f.get("name", "") for f in frameworks) != sorted(expected)
            or any(not f.get("version", "").startswith(version) for f in frameworks)):
        raise RuntimeError(f"{dll} の実行設定が {target} ではありません。{options}")


def launch(dll, target, *, shared_framework=None):
    check_runtime(dll, target, shared_framework=shared_framework)
    # 他のメジャー / マイナーの runtime に移行させない。
    return ["dotnet", "--roll-forward", "LatestPatch", dll]
