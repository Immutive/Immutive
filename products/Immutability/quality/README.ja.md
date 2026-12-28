# Immutive.Immutability の品質評価

[English](README.md) ・ [導入と判定表](../README.ja.md) ・ [実測値と公開可否 #16](https://github.com/Immutive/Immutive/issues/16)

## 配布版ごとの単独導入結果

表の版を選ぶと `Immutive.Immutability` の診断記録、コミットを選ぶと検査した nupkg と JSON の完全な SHA-256 を確認できます。表の値は先頭12桁です。

| 版 | コミット | nupkg の SHA-256 | JSON の SHA-256 |
|---|---|---|---|
| [1.0.1](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.1/Immutive.Immutability.json) | [`1c888273c1f4`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.1/release.json) | `b7cd01280642` | `d1f25f9b9f8f` |
| [1.0.0](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0/Immutive.Immutability.json) | [`5c37f0709277`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0/release.json) | `48a96be2e887` | `7f022a77c355` |
| [1.0.0-alpha.1](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0-alpha.1/Immutive.Immutability.json) | [`b54c2b7ff1df`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0-alpha.1/release.json) | `e3053cdfd6fd` | `1caadd9bb6e5` |

各版を SDK 10.0.405（net10.0）と 11.0.101（net11.0）に単独で導入した記録です。各版・各 SDK とも142例中、警告は期待どおり77件（IMM001 が45件、IMM002 が32件）、無警告は65例でした。見逃し、誤警告、診断 ID の誤りは各0件です。1.0.1 で検査名が5件変わったため、各版の `package_diagnostics` で当時の期待値と実測値を比較してください。

添付 JSON は配布前の候補の検査記録です。単独導入の検査では IDE での編集、増分解析の範囲、応答時間を測っていません。これらは各配布ファイルについて未確認です。

## v1.0.1

[1.0.0 の互換性基準](#v100)を維持します。属性、診断 ID、既定の警告レベル、ホスト要件は同じです。添付の `Immutive.Immutability.json` で SDK ごとの単独導入結果を確認できます。

- 同名型があると、`extern alias` で参照した標準の `List<int>` を `AssumeImmutable` で信頼できてしまいました。[修正後](https://github.com/Immutive/Immutive/issues/73#issuecomment-8089883654)は IMM001 です。警告をエラーにしている場合は、信頼宣言を外し、要素も不変な `ImmutableArray<int>` などに置き換えてください。
- ValueCollections 1.1.0 の `ValueLookup` と `ValueMultiSet` は、全型引数が適合すれば IMM002 が解消します。可変の Builder や配列を含む要素は IMM001、標準の `ILookup` は引き続き未確認です。

### 開発中の編集試験

[公開版と変更版の編集試験](https://github.com/Immutive/Immutive/issues/73#issuecomment-8090280508)では 1,000 型のモデルで .NET 10・11 計 8,160 件の診断数が期待と一致しました。共有 Linux の .NET 11 で追加割当 p95 は 4.821 → 4.607 MiB、追加時間 p95 は 425.33 → 469.84 ms でした。時間の回帰は否定できません。250 ms の目標は未達でした。比較対象は公開版 1.0.0 と開発時の `c5c3c78` で、配布した 1.0.1 の性能は未確認です。[#73 の終了判断](https://github.com/Immutive/Immutive/issues/73)により、専有環境での再測定は予定していません。

## v1.0.0

[Immutive.Immutability 1.0.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0) の添付3点をリリースノートの SHA-256 と照合してください。`release.json` に対象コミットとパッケージ、品質報告書のハッシュがあります。`Immutive.Immutability.json` の `package_diagnostics` で単独導入時の期待値・実測値と SDK 別集計を確認できます。

[公開前の評価](https://github.com/Immutive/Immutive/issues/16#issuecomment-8030464526)と[配布物の確認状況](https://github.com/Immutive/Immutive/issues/16)を区別してください。下の RC の数値は RC 固有です。

## v1.0.0-rc.1

[RC の検証記録と再現条件](https://github.com/Immutive/Immutive/issues/16#issuecomment-8029922258)。対象は `a438825`、Linux で作成した 34,654 バイトの候補。SHA-256 は `5f1a83cb229fe9ba800f9cc09bc77e1e4bc58351583ee252a12a0bbb546640c4`。配布前の結果です。

- 単独導入は2 SDK 合計284例で154警告、ValueCollections 併用は400例で312警告。すべて期待と一致。
- [実務モデル](../experiments/alpha/qualification.ja.md)は変更を再現した19型をすべて検出。不変を想定した32型への指摘なし。判断できない5型には IMM002。
- 1,000型の全体再解析は、対照との差の p95 が SDK 10 / 11 で +109.88 / +104.32 ms、割り当て量は +5.12 / +5.04 MiB。SDK ごとに60ペア。

## v1 の契約

**採用の目安**　C# で保存する状態を型で表し、未確認もビルドエラーにするチームに適する。配列は読み取り専用ビューに包むだけでは不十分。構築時にコピーし要素型も不変にする。[利用者の宣言](../README.ja.md)と依存先をレビューする。

| 論点 | 決定と理由 |
|---|---|
| 適用範囲 | `Immutive.Immutability` の属性をコンパイルごとに内部生成する。利用側に実行時依存を増やさず、既存コード全体への検査を強制しない。別アセンブリの同名属性は根拠にしない。 |
| 診断 | 既定は Warning。可変があれば IMM001、未確認だけなら IMM002、どちらもなければ無警告。型名に最大1件。可変を先に直せるよう、型の宣言からメンバーや型引数を通る原因経路を1つ示す。 |
| 信頼 | `[Immutable]` の検査が優先。`[AssumeImmutable]` は依存先の契約をレビューできる場合に限る。派生型や実装クラスには引き継がない。配列・既知の可変型・外側を含む型引数の検査は省略しない。標準コレクションでは公開鍵トークンも照合するが、依存先の真正性は利用者が管理する。 |
| 互換性 | 公開した 1.0.0 の nupkg と診断例を v1 の比較基準とする。属性の名前・引数・対象、ID・既定重大度、優先順位、型名位置と経路の意味、対応ホストの下限を維持。意図的な非互換変更は次のメジャー版にする。修正で警告が変わる場合は反例と移行方法を残す。メッセージ全文や同順位の原因の順序には依存しない。 |

### 1.0.1 での修正　外部別名で参照する可変コレクション

1.0.0 では利用側にも `System.Collections.Generic.List<T>` があると、`extern alias Framework` で参照した標準の `Framework::System.Collections.Generic.List<int>` を保持しても IMM002 になり、標準のリストを `AssumeImmutable` で指定すると警告が出ない場合がありました。1.0.1 ではどちらも IMM001 になります。[別名の検査例](../tests/Contracts/CollectionContracts.cs)では、利用側の型や未署名の依存先の同名型と区別しています。

この警告が出た場合は、値を `ImmutableList<int>` にコピーしてから保持し、可変リストに対する前提を外してください。

## 保証の根拠と再現

| 検査対象 | 入力と期待値 | 根拠 |
|---|---|---|
| 診断と編集 | record、struct、継承、ref、配列、コレクション、別アセンブリ、編集・取り消し後の ID、位置、経路を照合 | [契約テスト](../tests/Contracts) |
| 探索 | 浅い経路での再訪は件数を増やさない。4,096型まで、深さ0〜63を探索。4,097型目、深さ64は未確認。循環と拡大するジェネリックを区別 | [境界例](../tests/Contracts/CollectionContracts.cs) |
| 導入 | SDK 10.0.405 と 11.0.101 で空のキャッシュ、ローカル復元。両言語の例、重大度変更、修正、単独と ValueCollections 併用 | [パッケージ検査](../eng/verify_package.py) |
| 開発環境 | Linux・Windows の C# 14、Roslyn 4.14 の C# 13。4.13 は CS9057。VS 2022 17.14 と VS Code の指定構成で未保存編集、他製品と診断 ID 衝突を確認 | [ホスト別の再現](../experiments/hosts/README.ja.md) |
| 実用性 | 人員計画・受注・在庫・設定・履歴。変化を実行で示せる型、安定、未確認、委任を別集計 | [実務比較](../experiments/alpha/compare.py) |
| 性能 | 同じ属性を手書きした対照とビルド時間・RSS・生成量・再解析遅延・割り当てを比較 | [負荷の測定](../experiments/performance/README.ja.md) |
| 配布物 | 同じ SDK・OS・コミットで2回生成し、Source Link、埋め込みソース、ZIP と DLL の差を検査 | [再現性](../experiments/reproducibility/README.ja.md) |

リポジトリのルートから `python3 products/Immutability/eng/ci.py` を実行する。[統合と品質台帳](../../../assurance/README.ja.md)の HTML・JSON はパッケージの内容を示す。診断の実測には[非公開予行](../../../docs/release-route.md#公開せずに試す)で生成した同じ SHA-256 の `quality/Immutive.Immutability.json` を使う。

**制約**　書き換えられる内部キャッシュにも警告が出る。任意の getter、遅延処理の結果、外部状態、所有権、スレッド安全性の証明は対象外。検査した IDE 以外の組み合わせ、巨大な複数プロジェクトでの応答性、未知のコードでの誤検出率は未確認。
