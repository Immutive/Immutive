# 製品ソースで次に必要な解析を絞る

[調査対象 e39992d](https://github.com/Immutive/Immutive/tree/e39992d92c56ed52a9b01b6f8e4c51ecb5e43d19881d4bd8653c5ee49587e904) で、現在の問い合わせにそのまま入力できる手書きの処理を探した。対象は Git が追跡する `products/*/src` 配下の C# ファイル。ツールを含め、別ディレクトリのテスト・ベンチマークやビルド時の生成コードを集めていない。[これまでの比較](../report.ja.md) のサンプルを分母に混ぜない。

## 署名が一致するか

[調査コード](Census.cs) は Roslyn の C# 14 と FileBasedProgram を用い、各製品で観測した条件付きコンパイルの記号を組み合わせる。StructuralView で 2 通り、ValueCollections で 16 通り、他の 8 製品で各 1 通り。各項目はファイル名と宣言位置で重複を除いた和。存在しないビルド構成を含み得る。製品ごとに SDK Roslyn と実行環境の参照を渡す簡易束縛であり、各プロジェクトの依存や生成器は解決していない。

| 抽出条件 | 件数 |
|---|---:|
| 317 ファイルで本体がある MethodDeclarationSyntax | 3,473 |
| そのうち static | 890 |
| そのうち非入れ子・非総称型の通常の非総称メソッド | 484 |
| そのうち Int32 戻り | 9 |
| かつ引数は int と ref int だけ、戻りは値渡し | 0 |

静的メソッドで総称と入れ子を許しても Int32 戻り 18 件からの候補は 0。別名を使う陽性対照と完全修飾名の対照を検出した。未解決型をすべて Int32 の候補にすると 1 件残る。WPF の `Binding BrushBinding(DependencyProperty)` であり、型名・初期化から除いた。上の件数は宣言の選別であり、ビルド成功、警告件数、全ソースに対する解析の成否を表さない。

整数型・bool・char とその ref に広げても 2 件。Purity の HasStack は BCL 呼出しと例外処理を要する。StructuralView の TakeLowestBit は直線的な処理だが、符号なしの桁ごとの関係、参照先の読取りと上書き、検査付き減算が同時に必要になる。値域だけなら例えば入力 12 に対する戻り 4 と更新後 8 の取り違えを、それぞれが 0～12 であるという条件では検出できない。この処理を比較対象とした。

## 実ファイルのビット列挙で確認したこと

[TakeLowestBit](../../../../products/StructuralView/src/StructuralView/Engine/InspectionRuntime.Common.cs#L14) のファイルだけを固定してコンパイルした。[入口](Program.cs) が固定したテキスト、署名と型初期化を確認し、現行ライブラリで C# と IL の両方、検査有無の両方が未確認になることを検査する。別の[実験用の変換](Cell.cs)で Roslyn の操作と新たに出力した Release IL を別々に読み、同じセルのアクセス列・値・出口条件を作る。コードのロードや実行は行わない。正常にコンパイルされた単一ファイルと、有効で他から干渉されない 64 ビットのセルを仮定する。

[独立仕様](check_bits.py) では入力 x のビット i が立つことを Bᵢ、それより下に 1 があることを Lᵢ とする。正常時の戻りのビットは Bᵢ ∧ ¬Lᵢ、更新後は Bᵢ ∧ Lᵢ。64 桁の論理式を作り、実装の減算式を期待値に使わない。正常時は読取り 4 回と書込み 1 回。x が非零なら最下位の 1 だけが返り、残りは符号なしで厳密に小さい。x が零なら通常は零を書いて零を返す。検査ありのビルドでは 2 番目の減算で OverflowException となり、読取り 4 回、書込みなし。1 番目の減算だけが明示的な unchecked である。

Z3 4.13.3 の 60 問で UNSAT 40、SAT 20 が期待と一致。原本と 4 変異の計 20 関係の網羅性・排他性を検査した。原本の 4 関係では各出口への到達と全入力での事後条件を照合した。検査のない設定で 2 番目の減算を unchecked にした 2 関係も全入力で同値。次の 14 関係は指定入力で差が生じることを調べた。

| 変更 | 設定 | 入力 | 誤りを区別する観測 |
|---|---|---:|---|
| 最初の AND を OR に変更 | 両方 | 1 | 最大値を返し、0 を書く |
| 1 の代わりに 2 を引く | 両方 | 3 | 戻り 1、書込みが 2 から 1 に変化 |
| 最初の減算を checked に変更 | 両方 | 1 | 2 回読んで例外、書込みなし |
| 2 番目の減算を unchecked に変更 | 検査あり | 0 | 例外がなくなり 0 を書いて返す |

単にどこかに差があるという旧検査では、最初の 2 つの変更を交換しても成功した。レビュー後、同一入力の同じ出口で戻り・例外、更新値、アクセス列すべてを求めるようにした。別担当が交換・アクセス履歴だけの変更・個別の事後値の差し替え等 25 件の破損を検出した。式生成器、Roslyn、メタデータの読取りとソルバーは信頼する。JSON はこの試験が直に出力したものだけを使う。

[InspectFlags](../../../../products/StructuralView/src/StructuralView/Engine/InspectionRuntime.Collections.cs#L164) と [Format](../../../../products/StructuralView/src/StructuralView/Definitions.Flags.cs#L40) はいずれも非零条件で呼ぶ。各反復でほかに bits を変更せず、処理が戻るなら、立っているビット数が 1 ずつ減るためループは最大 64 回。Format は零・単独ビットなら呼出しを省く。InspectFlags は単独ビットでも呼ぶ。呼出し側の確認はソース読解による。外部の変換や書式化の正常終了、要素の一意性、製品全体の初期化を証明していない。

## 再現と判断

Linux x64、SDK 10.0.405、Python 3 と libz3.so.4。調査ブランチのルートで実行する。作業ツリーの製品ファイルと SDK を上記の版にそろえる。

```sh
set -eu
scope=docs/experiments/program-semantics/scope
dotnet build "$scope" -c Release
git ls-files -z 'products/*/src/*.cs' | dotnet run --no-build -c Release --project "$scope" -- census .
output=$(mktemp)
dotnet run --no-build -c Release --project "$scope" -- bits products/StructuralView/src/StructuralView/Engine/InspectionRuntime.Common.cs > "$output"
python3 -B "$scope/check_bits.py" "$output"
```

製品へ導入するには[同名 DLL の共存条件](analyzers/reproduce.ja.md)も必要になる。ここではライブラリの受理範囲も製品の依存も変更しない。単独ファイルの入力固定を外したり ulong を int に読み替えたりして適用範囲を広げると、型初期化や検査付き減算の根拠を失う。

次の判断材料は、符号・幅のある式と作用を保つ共通表現を、異なる実装の同じ操作に適用できるか。例えば SDK の Align と上記の例で、式と条件を共有しても、演算子の型・幅、外部書込み、例外、初期化の有無を独立に確認する。未対応箇所を拒否する負例、計算予算内の判定数、割当と保持の比較が揃うまでは、研究用の固定変換を汎用 API に組み込まない。
