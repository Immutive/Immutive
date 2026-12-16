"""利用ガイドの Program.cs 全文をそれぞれ別のアプリとして実行する。"""
from pathlib import Path
import shutil
import subprocess

from verify_matrix import TARGETS, launch
from verify_usage import blocks, PACKAGE


def verify_guides(root, source, run, args, version):
    # 同じ名前の注文モデルや生成された補助型をアプリ同士で参照させない。
    guides = {
        "type-rules": ["purchase\n2\n1", "True\nTrue\nTrue\n100.00\n100.00\nModified"],
        "stable-ids": ["900"],
        "selection-parts": None,
        "bulk-pricing": ["部品と作業の同じ ID を別々に計算し、変更 3 件、変換 4 回を確認しました。"],
        "generated-shapes": ["3"],
        "display-defaults": None,
    }
    projects = []
    for name, expected in guides.items():
        guide = (source / "docs" / f"{name}.md").read_text(encoding="utf-8")
        examples = blocks(guide, "csharp")
        if expected is None:
            expected = blocks(guide, "text")
        if not examples or len(examples) != len(expected):
            raise RuntimeError(f"{name} の実行例または期待値が不足しています。")
        for i, (code, output) in enumerate(zip(examples, expected), 1):
            folder = Path("guides") / f"{name}-{i}"
            app = root / folder
            app.mkdir(parents=True)
            (app / "Program.cs").write_text(code, encoding="utf-8")
            extra = ""
            if name == "display-defaults":
                for resource in (source / "tests/DisplayContracts").glob("EstimateLabels*.resx"):
                    shutil.copyfile(resource, app / resource.name)
                extra = '<AdditionalFiles Include="EstimateLabels.resx" />'
            (app / f"{folder.name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFrameworks>{";".join(TARGETS)}</TargetFrameworks>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
    <RootNamespace>OrderExample</RootNamespace>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="{PACKAGE}" Version="{version}" />{extra}</ItemGroup>
</Project>""", encoding="utf-8")
            projects.append((folder, output))
    if len(projects) != 7:
        raise RuntimeError(f"ガイドの実行例は 7 本です。検出数 {len(projects)}")
    entries = "".join(f'<Project Path="{folder.as_posix()}/{folder.name}.csproj" />' for folder, _ in projects)
    (root / "Guides.slnx").write_text(f"<Solution>{entries}</Solution>", encoding="utf-8")
    run("dotnet", "build", "Guides.slnx", "-m:2", *args, cwd=root)
    for target in TARGETS:
        for folder, expected in projects:
            dll = root / folder / "bin/Release" / target / f"{folder.name}.dll"
            result = subprocess.check_output(launch(dll, target), cwd=root, encoding="utf-8")
            if result.rstrip() != expected.rstrip():
                raise RuntimeError(f"{target} {folder} の出力が一致しません。{result!r}")
        print(f"{target} 利用ガイドの実行例 {len(projects)} 件を確認しました。", flush=True)
