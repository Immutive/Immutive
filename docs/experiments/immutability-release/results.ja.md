# 既定検査の追加で 1.0.1 の利用コードがどう変わるか

[互換性と配布範囲 #441](https://github.com/Immutive/Immutive/issues/441) の事前比較。2026-12-30、Linux x64、C# 14、.NET SDK 10.0.405 と 11.0.101。目的は、既存の検査結果を維持しながら新しいモデルへの指定漏れを検出できるかを確かめること。既定検査を選ばないプロジェクトでソース変更が必要になる例が見つかれば、属性名を固定せず alpha を維持する。

## 試したパッケージ

| パッケージ | 入手元 | SHA-256 |
|---|---|---|
| Immutive.Immutability 1.0.1 | [公開版](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.1) の添付 | `b7cd01280642c4a7e91a919cf672c6b0dca865d29863626eccbc6fcc8643a1d2` |
| Immutive.Immutability 1.1.0-alpha.1 | 比較用ビルド | `855a749fb0981a54c9ca159dacd3cbf2eb913f19672907e25d3e6e0b55c29d76` |
| Immutive.Purity 1.0.0-beta.5 | 比較用ビルド | `7c3f1e8f0862aa9af5498c896f989c474dc97e9fa64f5dd1505853f7c9f62212` |

公開版は GitHub Release の digest と照合し、パッケージのリポジトリ情報に `1c888273c1f481a3188894da8c3d171d4844d48c56f134396f66e35da54a693c` を確認した。比較用の2点は [9c7846e](https://github.com/Immutive/Immutive/commit/9c7846ef76c50e2cd3136ff5e43bca6a3e99107e8e80e558e76f781ac0e6e821) から通常の Release 構成で作成した。ハッシュは今回の実行の識別に使う。パッケージ化の時刻などで再ビルド時に変わり得る。日英の説明と検査を更新した配布候補のハッシュと検証結果は #441 で区別する。

## 再現

この調査ブランチのルートで実行する。製品ファイルは上記の比較元と同じ。SDK 両版を含む `DOTNET_ROOT` と Python 3.10 以上が必要。公開版だけはダウンロードし、スクリプトが SHA-256 を照合してから利用する。

```sh
root=$(pwd)
feed=$(mktemp -d)
curl -fL https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.1/Immutive.Immutability.1.0.1.nupkg -o "$feed/Immutive.Immutability.1.0.1.nupkg"
(cd products/Immutability && dotnet pack src/Immutive.Immutability -c Release -o "$feed")
(cd products/Purity && dotnet pack src/Immutive.Purity -c Release -o "$feed")
python3 -B docs/experiments/immutability-release/check.py "$root" "$feed"
python3 -B docs/experiments/immutability-release/shadow.py "$root" "$feed"
```

比較元のコミット情報を含むパッケージを作るには別に 9c7846e をチェックアウトし、そちらで pack して `root` もその場所に向ける。[check.py](check.py) は各 SDK で新しいキャッシュとローカルソースを使い、復元したパッケージを入力と照合する。`--part standalone`、`--part collision`、`--part combined` で個別に実行できる。[shadow.py](shadow.py) は入力パッケージから本来の DLL 名を保って Analyzer を取り出し、SDK の csc と参照パック 10.0.16・11.0.1 でコンパイルする。これは単独導入の検査とは別の、名前解決だけを変える実験。

## 反例と修正

1. 既存の利用者が `using OldApp;` と `using Immutive.Immutability;` を併用し、前者の `[assembly: ImmutableByDefault]` と `[Mutable]` を利用する。1.0.1 は `[Immutable]` の付いた `Item.Items` の配列だけに IMM001 を出す。パッケージを変えただけで両属性が曖昧になり、各 SDK で CS0104 が2件発生した。
2. 既定検査を有効にしない場合は、`[assembly: OldApp.ImmutableByDefault]` と `[OldApp.Mutable]` を指定する。両 SDK で 1.0.1 と同じ位置の IMM001 だけに戻った。旧属性を Immutive の属性へ書き換えると検査対象が変わる。
3. 別の生成ファイルがグローバルに同名の属性を宣言した場合も検査する。ガイドの5型で短い属性名を使うとビルドが成功したまま、`Line.Quantities` と `History.Editor` の IMM001 が2件とも消える。生成ファイルを残して `[assembly: global::Immutive.Immutability.ImmutableByDefaultAttribute]` と `[global::Immutive.Immutability.MutableAttribute]` を指定すると、両方が戻る。別属性を Immutive の属性とみなす変更は避ける。

## 残すべき挙動

- 1.0.1 と比較用 alpha は各 SDK の既存142例でともに77警告。過検出、見逃し、ID の違いは各0件。警告の重大度、経路・理由、ソースの型名の位置も照合した。既定検査を選んだガイドの5型は両 SDK で上記の2警告。これは既存例の合計に含めない。
- Purity 1.0.0-beta.5 と併用し、`examples/DefaultRules` の計算例で保存値 1200、編集後の数量 5、年の一致 True を確認する。`Draft` から `[Mutable]` を除くと書き込み可能な `Quantity` が IMM001 の警告になる。計算から `Clock.Year()` を呼ぶと PURE001 が出る。`[assembly: PureByDefault]` により、こちらの重大度はエラー。
- 製品の配布検査に別途、旧属性を修飾した状態で既定指定を外し、可変なジェネリック型を別名経由で `ImmutableArray` の要素に保持するケースを追加した。比較元では実行しない。

## 判断と限界

現状は alpha を維持する。警告の件数だけでは、既存ソースのコンパイル失敗も、意図した既定検査の未適用も検出できない。安定化前に、追加属性を専用の名前空間に分ける案などを同じ例で比較する。属性の完全名を変える場合は、別 DLL の可変型の認識、Purity の属性検索、併用例、比較用コード、旧候補からの移行をまとめて再検査する。少なくとも既定検査を使わない利用者が元のソースでビルドでき、併用時に可変な編集状態を保存する誤りが隠れないことを条件とする。

対象は手元の比較用パッケージのコマンドライン検査。Windows、IDE、他の全 Analyzer、配布後の原本、実運用での衝突頻度やビルド時間はこの試験から推定しない。[#73](https://github.com/Immutive/Immutive/issues/73) は既に終了し、今回の判断は名前解決の反例に基づく。この検証でタグ作成、外部公開、レジストリ送信は行わない。

## 配布候補そのものの再確認

[変更後のソース](https://github.com/Immutive/Immutive/commit/10115b8ab9565f45a8464a64d2ce9d3867c6478ef3db8b9db9756cb3d982a9cf) から再度パックした。配布手順の例でも新しい属性を完全修飾した。ローカルで渡すパッケージはこの表の2点。比較用のビルドとは区別する。

| パッケージ | SHA-256 |
|---|---|
| Immutive.Immutability 1.1.0-alpha.1 | `e772abbc8078a98c6362660b95b7407229a2029dab6bbee0fa962d88d699b8ca` |
| [Immutive.Purity 1.0.0-beta.6](https://github.com/Immutive/Immutive/commit/c3feb1b6030b9968b5c1870c2428cc2eedd0efed3be0ea317700b3cf5734e090) | `82063b522d447a81ff078956ebcda02728ce1b7c1f961fcd289264a07ac92622` |

- Linux、SDK 10・11 で上の Immutability のパッケージに対して製品の `eng/verify_package.py` を実行。各142例と各77警告が一致。既定指定を付けた5型で IMM001 が2件、指定を外し旧属性を修飾した別の検査で IMM001 と IMM002 各1件。リポジトリのパッケージ照合、版・コミット・ダイジェストと診断データの検査も成功した。
- 同じ2つの SDK で [shadow.py](shadow.py) を再実行し、同名のグローバル属性があると2件の警告が消え、完全修飾名で回復することを確認した。短い名前の使用だけで成功を判断できない。
- 前記コマンドで `root` に 10115b8、`feed` に上の2点と公開版1.0.1を指定し、[check.py](check.py) を `--part combined --purity 1.0.0-beta.6` で実行。両 SDK とも計算結果は同じ。編集後は行16で IMM001、行24で PURE001 が出た。[照合した出力](candidate.txt)。
- 配布先を GitHub Release とするバージョンの検査と日英の文面の仮生成まで。公開タグ、登録、実配布、配布先からの再取得は行っていない。全製品を再パックする本番の公開ワークフローとは別の検査。
