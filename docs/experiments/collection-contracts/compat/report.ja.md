# #618　ValueCollections の制約を保ったまま契約を抽出できるか

## 対象と方法

[現行ソース](https://github.com/Immutive/Immutive/tree/6864bd2e3d2e92508dc19bc4c79582ea3383c536c4324786c09f6dc645b90389/products/ValueCollections)の公開 IValue 系インターフェースを同じ名前空間のまま別アセンブリに抽出し、残る全実装を新しいアセンブリに対して再コンパイルした。インターフェース15個のうち11個にある CollectionBuilder 属性を外した。属性は具象型を生成する ValueCollectionFactories、SpecializedFactories、ValueMultiSet を直接参照するため、現状のまま移すと契約から実装への参照が残る。この試作は全移動の費用を調べるためのもので、既存 1.x に適用していない。実験のアセンブリ版 2.0.0.0 は未公開の仮値。

- [GitHub Release 1.0.0](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.0.0) と [1.1.3](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.3) の nupkg を SHA-256 で照合。net10.0 資産を直接参照して [外部ラッパー](../../../../products/ValueCollections/tests/Immutive.ValueCollections.Tests/ExternalCollectionContractTests.cs) の ExternalList と [利用側](Client.cs) をそれぞれ別の DLL にビルドした。ラッパーは現行試験のクラス本体を使用し、可視性を public に変更した。ハッシュの組立は内部の実装に委ねる。
- それぞれの既存 DLL を再ビルドせずに同版、分離版（転送なし）、分離版（TypeForwardedTo あり）に対して実行。1.0.0 から公開済み 1.1.3 への差し替えも確認。ディレクトリに必要な DLL を明示配置し、.deps.json を介さず .NET 10.0.16 / 11.0.1 の別プロセスで読み込んだ。
- 内容・比較器・更新の期待値は、実装の型が違っても同じ比較器で同じ列なら双方向に等しくハッシュが一致すること、別の比較器は区別されること、SetItem と AddRange の後も元の並びと比較器が残ること。全ての型に対する同等性は仮定しない。
- [診断の入力](Misuse.cs) は比較1件、更新結果の破棄2件、生成結果の破棄1件。公開済み 1.1.3 の Analyzer を同じ条件で読み込ませ、診断コードと行を記録した。

## 結果

|入力|契約を同居|全移動・転送なし|全移動・型転送あり|
|---|---|---|---|
|1.0.0 向けにビルドした利用者と外部ラッパー|同版と公開 1.1.3 で成功|TypeLoadException|成功|
|1.1.3 向けにビルドした利用者と外部ラッパー|同版で成功|TypeLoadException|成功|
|インターフェースを宛先とする C# コレクション式をビルド|成功|未測定|CS9174|
|1.1.3 Analyzer の4つの誤用検出|4/4|未測定|2/4|

実行結果は両ランタイムで一致。[記録](observed.txt)の no-forward の例外は期待した拒否。転送時には既存の利用者が呼ぶ生成メソッドが実装 DLL に残り、戻り値の IValueList は型転送先に解決された。ValueArray、ValueList、ExternalList の3×3通りの等価・ハッシュ、比較器と更新の3経路はすべて合格。

- **既存のバイナリが動いても、同じソースは通らない。** 新しいコンパイルで `IValueList<string> literal = ["L", "R"]` の宛先に生成方法がない。`new ValueArray<string>(["L", "R"])` と明示すると復帰した。分離後のラッパー DLL 自体は契約だけを参照してビルドできたが、利用例での構築には実装を使う。契約側に既定実装を持たせればまた前提が変わる。
- **公開診断が失われる。** 分離後もインターフェースの参照比較 VC001 とその Add の戻り値破棄 VC002 は検出。具象 ValueArray の Add の戻り値破棄 VC002 と ToValueList の破棄 VC003 が未検出。[現行 Analyzer](../../../../products/ValueCollections/src/Immutive.ValueCollections.Analyzers/ValueCollectionEqualityAnalyzer.cs) は呼出先宣言と IValueCollection のアセンブリ一致を検査する。分離すれば別の場所で定義される。副作用のある外部実装まで診断対象に広げないため、この検査を無条件に外すこともできない。

## 採否

1.x の公開型を一括で移動する案は採らない。ここで差が出た原因は実装 DLL からの移動であり、共通契約（案A）と製品別契約（案B）のどちらでも同じ検討が必要。今回の利用側が必要とする境界検索は、新規の小さな契約と [既存 1.1.3 への適合例](../replay/CheckedScores.cs) で扱える。既存製品にはこのための変更を入れない。

**次メジャーで再評価する条件**　複数の外部実装が既存の IValue 系の比較規則と更新の全契約を共有し、利用者が具象実装を参照できず、明示的な変換も成立しない場合。既存型への参照を転送する期間、インターフェースを宛先とする全コレクション式の移行、契約と具体型を区別する Analyzer の改訂、旧版との混載、.NET Framework と netstandard2.0、既存の公開 API・診断・比較器の全試験を合わせて見積もる。今回の小規模な動作試験は次版の互換性認定には使わない。

## 基底2契約だけを移すとどうなるか

全移動で問題になった CollectionBuilder を残せる小さな案も試した。[実行記録の末尾](observed.txt) の readers が対象。IValueCollection と IValueSequence だけを同じ名前空間のまま抽出して型転送し、残る13契約は旧アセンブリ側に保った。

- .NET 10 と 11 で、旧2版を参照するバイナリの実行と未修正のコレクション式の再コンパイルが成功。外部ラッパーとの等価性・ハッシュ9組、比較器の区別3組、更新後の保持3組も一致。ただし IValueList を実装する外部ラッパーは引き続き具象実装の DLL を参照する。
- 分析器の同じ4件では VC001 の1件だけを検出した。IValueList.Add と ValueArray.Add のいずれも、生成操作も、マーカーを置いた DLL とは別の DLL に宣言される。[分析器の判定](../../../../products/ValueCollections/src/Immutive.ValueCollections.Analyzers/ValueCollectionEqualityAnalyzer.cs) は戻り値を捨てた呼出しで宣言元とマーカーのアセンブリの一致を要求する。単に移動数を減らしても、この条件は守れない。
- 部分移行で解消するのは今回のコレクション式の問題。リスト利用者の参照独立には達せず、診断数も全移動で2件、部分移動で1件、従来の4件を下回る。将来の設計ではマーカーと操作の出所をどう確認するかも扱う必要がある。

## 再現

Linux x64、Python 3、curl、同じインストール先に .NET SDK 11.0.101、.NET 10.0.16 のターゲットパック、10.0.16 と 11.0.1 のランタイムを用意し、このディレクトリで実行する。失敗を期待する子プロセスのコアダンプを抑止する。

```sh
set -e
ulimit -c 0
mkdir -p obj
python3 replay.py > obj/result.txt
diff -u observed.txt obj/result.txt
```

[実験コード](replay.py) は obj/input に2版の配布物がなければ公開 Release から取得する。照合値は各 Release の配布物の SHA-256。固定コミットのソースの字形に合わせて抽出しており、汎用変換器ではない。SDK 付属の csc を C# 14 で直接呼ぶ。製品の pack、配置・発行、署名、推移的な復元・インストール、トリミング・AOT、旧 Framework、実行時の別ロードコンテキスト、全15種の振る舞いと全診断の網羅は対象外。
