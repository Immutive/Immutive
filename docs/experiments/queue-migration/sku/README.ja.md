# 番号が違っても1件に見える検索

[English](README.md) ・ [測定](result.txt) ・ [#467](https://github.com/Immutive/Immutive/issues/467)

#450 の設定読込と #453 のグリッド選択で、拒否理由や値の解釈に、型の生成規則だけでは見えない違いが出た。受注の検索も、利用環境が数字を符号として使うと、存在する別の商品に移るのではないか。実アプリでカタログの実装だけを入れ替え、入力の再生が検出を増やすか調べた。

## 結果

- [変更前](https://github.com/Immutive/Immutive/blob/c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5/examples/BusinessDataManagement/Catalog.cs) は数字の1を正符号にすると120から20を取得した。[候補](https://github.com/Immutive/Immutive/blob/d4905b6799ddfc8a45ac456146d184fd714c12f37f71918b3a689e269854dd82/examples/BusinessDataManagement/Catalog.cs) の不変書式で、864条件のうち番号または分類別小計が期待と異なるケースは136件から0件に減った。92件は存在が変わり、44件はどちらも結果あり。後者のうち36件では同じ1件のまま番号が変わり、8件では複数件から1件になった。初版で存在と件数を混同したため、合計件数を追加出力して再検査した。件数だけで旧保証を再利用できない。
- 変更しない Allocation に既存ツール CompareInvariants の --explore を適用すると963入力で差0。型の数値制約の比較と検索操作の再生は対象が違う。商品を選ぶ前の文字解釈から、引当後の分類別小計まで調べることで検出した。保存形式、単位、商品型は変更しない。恒久検査には #469 の短い例を採用した。
- 別枠の36件中11件で結果が変わった。特殊な正符号の環境で +120 や #+120 は商品120になり、符号が p なら #p120 は番号に一致しなくなる。# の直後の空白も記録した。任意の地域固有の符号を SKU として扱う契約はない。名前検索の対照は不変。名前のあらゆる部分一致や保存後の挙動は保証しない。

## 追試

このディレクトリで [スクリプト](run.py) の参照先のコミットを用意し、Python 3.12、SDK 11.0.101、.NET 10.0.16、SQLite の復元済み依存を使う。#423 の既存プロジェクトを使い、同一の受注アプリに2版の Catalog.cs を組み込む。Linux x64、共有環境で前後各1回のビルド15.660 / 14.210秒、再生2.173 / 1.557秒。DB 作成、出力を含む追試の負担の目安で、検索の速度比較には使わない。

```sh
python3 run.py
python3 summarize.py
dotnet "$COMPARE_DLL" obj/before/bin/Release/net10.0/Probe.dll obj/after/bin/Release/net10.0/Probe.dll BusinessDataManagement.Allocation --explore
```

COMPARE_DLL は #422 の CompareInvariants.dll。[C#](Search.cs) は10万件の一時 DB、引当あり・なし、表示や分類・在庫条件3種、未登録を含む8番号、3表記、6符号設定を固定。期待値は検索処理を通さず番号で原本を取得し、既知の引当から手計算する。原本生成や直接参照が正しいという仮定を置く。実際のブラウザーや全カルチャを列挙していない。
