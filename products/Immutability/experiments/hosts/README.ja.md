# Immutability の開発環境と移行の検証

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) の P3。通常の製品 CI で検査する C# 14 の SDK 10 / 11 に加え、読み込みの境界、未保存の編集、Analyzer の併用を個別に調べた。[公開 Alpha](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) の実パッケージを使って次の2環境で確認した。

- [Visual Studio 2022](visualstudio/results.ja.md) はエラー一覧の警告 ID、本文、ファイル・行を CLI と照合した。列と波線は判定対象外。
- [VS Code](vscode/results.ja.md) は公式 C# 拡張の診断と CLI を照合し、Problems と波線も画面で確認した。[反映時間と再解析の測定](../performance/README.ja.md)では全体再解析と IDE の通知を区別した。
- [未保存の編集](editor/results.ja.md) では、Roslyn Workspaces 上で無警告 → IMM001 → IMM002 → 無警告に変化した。
- [共存と移行](coexistence/results.ja.md) では、旧属性が残ると警告が出ない例と、重大度の変更で別の製品の診断も消える例を再現した。

## コンパイラーの境界

2026-12-24、Linux x64 で [b4e095e](https://github.com/Immutive/Immutive/commit/b4e095ef0db4b8065c719ccdb2859d3a7fb949a1788ff3032f465f43f3663d86) の候補を使用。実パッケージの DLL を、バージョンを固定した2種類の C# コンパイラーに直接渡した。参照アセンブリは Microsoft.NETCore.App.Ref 10.0.16、言語バージョンは C# 13 に固定。単独導入の142例から C# 14 の部分イベント1例だけを除き、残りの行番号は維持した。

| Microsoft.Net.Compilers.Toolset | 実測 |
|---|---|
| 4.13.0 | CS9057 で読み込みに失敗。生成されるはずの属性がなく CS0246 も発生 |
| 4.14.0 | 141例・77警告。診断の ID、位置、原因と経路が期待値と一致 |

これはコンパイラー単体の測定で、特定の Visual Studio や古い SDK のサポートを意味しない。通常の製品試験では部分イベントも検査する。

## 再実行

製品ディレクトリで検査対象 nupkg のパスを `package`、参照アセンブリのディレクトリを `refs` に指定し、次を実行する。[検証コード](compiler.py) でツールセットの SHA-256 を照合する。

```sh
set -eu
tools="$(mktemp -d)"
for version in 4.13.0 4.14.0
do
  file="microsoft.net.compilers.toolset.$version.nupkg"
  curl -fsSL "https://api.nuget.org/v3-flatcontainer/microsoft.net.compilers.toolset/$version/$file" -o "$tools/$file"
done
python3 -B experiments/hosts/compiler.py "$package" "$tools" "$refs"
```
