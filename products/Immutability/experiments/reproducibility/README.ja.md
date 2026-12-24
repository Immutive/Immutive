# アナライザーの再ビルドと Source Link

同じコミットを同じ OS・SDK で繰り返しビルドしたときの一致と、異なる OS で作ったパッケージの差を切り分ける。配布時は Linux で作った一つのファイルを両 OS で検査し、検査したファイルをそのまま使う。比較用の再ビルドは配布しない。

## 再現手順

.NET SDK 11.0.101 と 10.0.405、Python 3.12 を使う。対象リビジョンのクリーンな作業ツリーを OS ごとに用意し、リポジトリのルートで実行する。Git のリモートはこのモノレポに向ける。コマンドはアナライザーの Release 出力をクリーンするため、同じ作業ツリーで他のビルドを同時に走らせない。

```sh
python products/Immutability/experiments/reproducibility/check.py pack --output artifacts/repro
```

対象の版に検査コードがない場合は、検査コードのあるツリーから `pack --repo <対象のルート> --output artifacts/repro` と指定する。各 OS の `repro.json` を保存し、次のように比較する。

```sh
python products/Immutability/experiments/reproducibility/check.py compare linux/repro.json windows/repro.json
```

- `pack` はコミット時刻を指定して2回ビルドし、パッケージのバイト一致、DLL の再現可能フラグ、リポジトリとコミットを照合する。[共通検査](../../../StructuralView/eng/SourceLink/Program.cs)で CodeView と埋め込み PDB、生成ソースのハッシュを検査する。追跡中の C# 文書はビルドに使ったファイル、PDB、Git オブジェクトの SHA-256 を比較する。過去の Beta のみ、改行を LF に戻すと Git に一致する差を記録して調査を続ける。
- `compare` は製品名・版、コミット、SDK、収録ファイルと文書の集合が同じレポートを比較する。ZIP の作成 OS、属性、時刻、圧縮後サイズと、展開した内容の差を分けて表示する。テキストには元のハッシュと CRLF を LF にそろえたハッシュの両方を記録する。元のファイルには手を加えない。
- `il` はメソッド順の IL バイト列、`userStrings` は文字列リテラルの比較用ハッシュ。IL だけではトークンが参照する文字列の違いを判定できない。これらの一致から全メタデータの一致や実行時の同値性は推定しない。

## Beta で Windows と Linux のハッシュが異なった理由

[P4](https://github.com/Immutive/Immutive/issues/16#issuecomment-8029076156) の `1.0.0-beta.1` と同じ[コミット](https://github.com/Immutive/Immutive/commit/50ca6e0c926c2158f47dd63d9d9fe264ce7666f7f55813707c2d41f4e5d3348f)を SDK 11.0.101 で再ビルドした。各条件で2回のクリーンビルドがバイト単位で一致し、両 OS とも P4 のハッシュを再現した。表の3行目は改行の影響を切り分ける対照実験。ローカルの同じ Linux ホストでチェックアウト時に `core.autocrlf=true` を指定した。通常の LF でも同じホストで1行目を再現した。

| ビルド環境と C# ソースの改行 | バイト数 | nupkg の SHA-256 |
|---|---:|---|
| [Ubuntu](https://github.com/Immutive/Immutive/actions/runs/51564515369/job/159367630591)・LF | 33,173 | `9bda36e1286bf0e5ec267b422d71abbe53188da94ae008c76eafbd3dded9e0ca` |
| [Windows Server 2022](https://github.com/Immutive/Immutive/actions/runs/51564515369/job/159367630902)・CRLF | 33,184 | `9af5efa0b094d6af327cf59243d9adeb619da0058372b4ebafa91d28b8fe0ffc` |
| Linux・CRLF | 33,185 | `d16588be72a562c48f329739bc973d85d0217aca1949a651bf0597781a021ba0` |

両ジョブの `REPRO_JSON` に続く JSON を保存すると `compare` で追試できる。

| 観点 | Windows と Ubuntu の比較 |
|---|---|
| ZIP | 8件すべてで作成 OS と外部属性が異なる。時刻は同じ。日英 README と LICENSE は展開後に一致 |
| NuGet が生成した XML | `.nuspec`、`.rels`、`[Content_Types].xml`、`.psmdcp` の4件は改行を LF にそろえると一致 |
| DLL | どちらも 30,208 バイト。37メソッドの IL は一致。属性のソースを生成する複数行文字列は LF にそろえると一致 |
| 埋め込み PDB | Source Link は両方とも対象コミットを指す。追跡中の C# 2件は Windows では Git とチェックサムが一致しない。SDK が生成・埋め込みした AssemblyAttributes と AssemblyInfo も含め、4件とも LF にそろえると一致 |

Linux 同士でも改行を変えると収録ファイルのうち DLL だけに差が出た。CRLF にすると追跡中のソースと文字列は Windows と一致したが、SDK の生成ソースと埋め込み PDB は異なるままだった。Source Link の URL が正しくても、改行が変わるとデバッガーが Git のソースを検証できない。

追加で Source Link の URL から追跡ソース2件を実際に取得した。SHA-256 はどちらも Git と Ubuntu の PDB に一致し、Windows の PDB とは異なった。対象コミットのルートで次を実行し、`repro.json` の `documents` 内の `hash` と照合できる。

```bash
set -eo pipefail
base="https://raw.githubusercontent.com/Immutive/Immutive/$(git rev-parse HEAD)/products/Immutability/src/Immutive.Immutability"
for file in ImmutabilityAnalyzer.cs MarkerGenerator.cs; do
  curl -fsS "$base/$file" | sha256sum
done
```

## RC 以降の扱い

[.gitattributes](../../.gitattributes) で製品の C# ソースとアナライザーへの追加入力を LF に固定する。既存の作業ツリーには古い改行が残り得るため、新しいチェックアウトで検証する。追跡ソースのチェックサムが Git と合わない場合は検査を失敗させる。SDK 生成物や ZIP を書き換えて OS 間の一致を強制せず、[共通の配布手順](../../../../docs/release-route.md)で同一の nupkg を両 OS で利用側から検査する。OS 間の独立ビルドのバイト一致、デバッガーによるネットワーク経由の取得はこの検査の保証外。
