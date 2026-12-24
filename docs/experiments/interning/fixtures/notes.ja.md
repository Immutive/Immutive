# 生成・更新・復元の接続試験

#68 の仕様案 4〜7 に対し、手書きの型別アダプターと実製品の生成結果を比較した。実験ディレクトリから次を実行する。製品参照の出力も `fixtures/obj` に置く。

```sh
bash fixtures/check.sh
bash fixtures/check.sh native
dotnet fixtures/obj/out/bin/Integration/release/Integration.dll measure
```

SDK 10.0.405、.NET 10.0.16、linux-x64、GCC 14.2 で Release と NativeAOT を実行。後者は MSBuild のローカル IPC が必要。ローカルの復元済みパッケージを使った検証では `NuGetAudit=false` を指定した。AOT は実行プロジェクトだけで有効にする。コマンドラインから全参照に `PublishAot=true` を渡すと netstandard2.0 の生成器で NETSDK1207 になる。

## 期待値と観測

| 条件 | 検査 | 結果と境界 |
|---|---|---|
| IN-16、17、21 | `Check.GeneralFactory`、`Race.Check` | 外部 DLL の Supplier は全呼び出しで実行し、値の変更と例外を観測。協力する Price は毎回名前の trim と金額の計算・検証を行い、同じ出力を共有。拒否時は Try が null、失敗例外も維持。異なる結果を返す build は未登録。並行 miss 2 件が同時に build へ入り、同じ代表を返した。 |
| IN-06、18、23 | `Invariants.Verify`、`Persistence.Verify` | 実生成の Quantity と手書きの PreparedQuantity で null、範囲内外、複数違反のコード・順序・対象・例外を独立した表と照合。既存代表があっても規則の拒否・例外が届く。Selection の Create、With、JSON で生存中の親子を共有し、2→10→2 で元の代表に復帰。並列更新と Trim、既定 Weak への明示的な切替も確認。 |
| IN-13 | `Collections.Verify` | ValueArray と ValueList は具象型ごとに分離。Ordinal の原表記と走査順、既知の比較器の参照を保持し、未知の比較器と共通インターフェイス指定を拒否。ValueArray&lt;Price&gt; は子を同じ context で共有し、元配列を維持。金額の scale が異なる要素は V が一致しても分離。 |
| IN-08、13、18 | `Persistence.Verify` | 同じ値の別入力、null と空文字、1.0 と 1.00、double の ±0、既存代表、再ロードと別スコープ、欠損・重複・型違い・未知フィールド・$ref・失敗後の再試行を確認。5 行が親 4、子 3 の代表に分かれた。 |
| IN-06、16 | `check.sh`、`control` | Invariants 単独、Invariants なしの factory、組み合わせを実行。可変プロパティ、規則型の不一致、直接 new は順に INV001、INV002、INV003 のみでビルド失敗。公開プロパティで Quantity を STJ の生成対象に含めると CS1729 を再現。 |

## 採用条件と反例

- **生成接続点**　外部 factory は `c.Intern(supplier.Quote(...))` が安全な初期案。生成前検索は完全な出力を確定できる場合に絞る。Price の既定の業務比較は Code だけ、構造キーは Code・decimal の 4 整数・double のビット。Item は同一スコープに正規化した子を参照で照合する。価格入力の空白除去は通常 factory の仕様。正規化後も検証が成立するのは親の条件が子の参照に依存しないため。既存の検証済み値への Intern は作成操作を再実行しない。
- **Invariants**　現行の FactorySource は Create と TryCreate を生成する。With は独自の Selection で試した。実製品では `c.Intern(Quantity.Create(...))` に留め、毎回検証と子の生成を行う。PreparedQuantity は将来の生成形状の比較用で、実際の Guard の対象外。将来は同じ生成器が両方の opt-in を入力から認識し、TryCreate 内の全検証成功後に検索を挿入する案を優先する。現行 Guard は型内の static TryCreate 以外の直接 new を拒否するため、別の Key.Build に ctor 呼び出しを移す案はそのままでは通らない。生成器所有の TryCreate 内で検索、miss 時の new、再照合を完結させるには lookup と登録を分ける内部接続点が別途必要。名前予約と INV003 を弱めず、公開の未検証ルートを作らない。外部状態を変える規則は純粋規則の契約を越えた検出用。リソース翻訳と任意の規則の移植は未検証。
- **独立した生成器**　STJ が Invariants の未生成 ctor を知らず、引数なしの `new Quantity()` を出力した。成功例ではその子を internal にし、専用 DTO から正規 factory を呼ぶ。生成結果の相互参照を前提にできない。IMM001/002 は実製品 Analyzer と警告のエラー化で検査。手書きモデルの追加 partial 宣言で Immutable を補い、単一宣言を要求する Quantity には直接指定した。属性だけの自動検査や強制生成の静的保証は別のコンパイラ実験の範囲。
- **値コレクション**　ValueHashSet で [A,B,C] から A を除いた値と [B,C] は V と走査順が一致したが、双方に D を加えた走査順は異なった。この観測はランタイム依存。現在の順序だけでは将来の更新を保証できない。ValueSortedSet でも同じ V のまま原表記と順序を変えられる。両集合の共有を保留する。対象リストの内部 hashCache は安定した要素・比較器で計算結果だけを保持する。所有権違反、UnsafeMoveFrom 後の可変別名、内部ノードの再利用は対象外。
- **JSON**　同期・単一ルートの値形式だけを対象とする。WithInterning は新しい標準設定を入力とし、型登録済みの Wire を返す。反射は無効。既存 converter、Preserve、独自の深さ・末尾カンマなどを拒否する。任意のオプション合成は保証しない。呼び出し元が Wire を保持すると context も保持される。ロード失敗時は局所 context を捨てる。注入した context では不正な親の前に成功した子が残る。トランザクション、循環・多態・未知型、JSON 字句や STJ 自体が失う精度は保証外。
- **検証順序**　負の金額の行に `{}` が続くと、要素ごとの converter は最初に ArgumentException を返し、通常の DTO 復元は後続の欠損を JsonException で報告した。配列全体の converter で全 DTO を復元し末尾も検査した後に、子と親の生成前検索を行うよう修正。双方で JsonException、Path は `$[1]` になった。この方式では DTO 配列の割当が残る。

## 測定の読み方

`measure` は入力 10,000 件、重複率 0、90、99% で各方式を 2 回予熱後、順序を交替して 7 回ずつ CSV に記録する。行ごとに異なる DTO、同じラベル、コードの trim、金額の違いで親子の構造数を決める。各回の全値と親子別の参照数を時間外で照合する。Strong は各回新規。raw / A / B は生成単独、normal / preserve / after / during は復元込み。preserve は参照同一性を保存する別契約で、入力には同じ値でも別の DTO が並ぶ。既存の別名を保つ検査は別途実施した。during には型別 converter と設定生成、全 DTO、既に正規化された子への再検索も含む。時間と当該スレッドの割当は 1 行当たり、GC はバッチ中のプロセス全体。保持量や個別呼び出しの遅延分布はこの測定の対象外。
