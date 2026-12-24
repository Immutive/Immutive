# #68 生成と静的保証の実験

SDK 10.0.405、C# 14、Linux x64 で [宣言](native/Model.cs) → [利用側](native/Program.cs) をビルドした。製品の配布候補には含めない。以下はこのディレクトリで順に実行する。

```sh
dotnet run -c Release
dotnet run -c Release --project native
dotnet publish native -c Release -r linux-x64 -p:PublishAot=true
native/bin/Release/net10.0/linux-x64/publish/Native
dotnet run -c Release --no-build -- --measure
```

## 実測した範囲

| #68 | 期待と試験 | 結果 |
|---|---|---|
| IN-15, 22 | `Array`, `Unknown`, `ClosedGeneric`, `ChildMutable`, `ForcedUnknown`, `SuppressedImm`, `Assumed`, `OrdinaryWarnings` | 両属性とも単独で検査。可変・不明は POC103 に IMM001/002 と経路を含めて生成拒否。IMM001 抑制時も拒否。信頼宣言があるだけの外部形状は POC102 で拒否。別名前空間の同名の通常型までエラーにする初期不具合を再現し、完全修飾名で絞って既存の警告を維持した。 |
| IN-18, 19, 21 | `EvaluationOrder_Once_Miss_Hit_Normalized`, `ThrowOnHit1/2`, `ChangedPrepare`, `RecursiveNormalization`, `ForeignChild`, `NullVsEmpty` | 毎回左から一度だけ引数を評価し、同じ例外参照と後続の評価打切りを確認。外部条件で変わった出力は別代表。子を指定 context で正規化してから親を共有し、原本を保持。 |
| IN-19 | `Hidden`, `MultipleCtors`, `SideEffectCtor`, `NameConflict`, `RecordTypeName`, `ForcedTypeName`, `NamedReorder`, `FactoryBranch`, `Cycle`, `ExpandedGraph` | POC102 で拒否し生成量 0。静的に扱えない既存 factory は利用側で明示的に `context.Intern(Create(...))` と合成する。 |
| IN-20, 22 | `ExternalConsumer`, `ExternalRuntime`, `PrivateConstructor`, `PrivateKey`, `NoExternalHook`, `GenericNew`, `NoInit`, `NoWith`, `GeneratorMissing` | モデルと runtime を同一 DLL に生成。別 DLL の利用コードのコンパイルに成功し、鍵・内部検索・直接生成はコンパイラが拒否。runtime だけ別 DLL に置く案は POC100。生成器なしでは CreateInterned が未定義。native は通常実行と NativeAOT ともに成功。 |
| IN-22 | `ForcedRecord`, `ForcedOwnCtor`, `ForcedInit`, `Counterexample_*` | 強制型の record・自前 ctor・init を拒否。生成器なしでは暗黙 ctor、record copy、手書き adapter がコンパイル可能。別生成器の partial に可変状態と private ctor 呼出しを追加すると最終形状の Analyzer が POC104 で検出し、抑制すると通る。reflection で別参照も生成できた。 |
| IN-23, 24 | `ExplicitAndDefaultWith`, `SharedDefaultWeak`, `WarmedHits_3000_0B` | 明示 context で A→B→A を再利用。context 省略時は共有 Weak へ移動。Strong の Tag と Theme、既定 Weak の Theme で各1,000回の命中時に合計 0 B（呼出スレッド、暖機後、Trim が変更しない入力）。 |

## 対応形と境界

- `[Internable]` は単一宣言の public sealed partial 位置指定 record。通常の new と Create は継続。明示した factory は同順の型付き引数を取る partial 宣言か単一 return の new に限定した。IOperation を検査し、直接参照、string.Trim()、同じ型の単項 static 補助メソッドだけを型付き一時変数へ再構成する。補助処理は毎回実行する。呼出スタックに依存する処理は対象外。
- `[Interned]` は public sealed partial class の get-only 自動プロパティから private ctor、Create と1項目ずつ更新する With を生成する。With の多重定義のため同一型の項目の重複を拒否。参照の null を拒否する。既定 Weak はこの実験の明示的 opt-in に限る。
- 両者の状態は int、string（Ordinal）、対応する子の 1〜8 項目。子を正規化してから参照と参照ハッシュを使用。実行時の訪問済み表を持たず、共有辺を繰り返した場合の展開を型ごとに最大 4,096 訪問、深さ 64 に制限した。13段の二分形（8,191 訪問）は拒否する。これは実験用の上限で、製品の不変性検査の異なる型の件数制限とは独立。
- [生成器](generator/InternGenerator.cs) は現行製品の MarkerGenerator と ImmutabilityAnalyzer をソース参照し、コンパイルのコピーにだけ検査用の partial と属性を付ける。通常の警告設定は変更しない。失敗時はこの生成器の全モデルを保留する。同一パスの他生成器の出力には依存しない。[最終形状の検査](generator/ShapeAnalyzer.cs) は宣言数、interface、ctor を照合する。静的 interface の手書き実装、同一 DLL 内のコード、他生成器、unsafe、reflection、Analyzer の抑制は信頼境界。出所・純粋性は認証しない。
- 生成器 DLL に製品の属性生成器と解析器も含まれる。実パッケージとの多重ロード、版違い、IDE、別 runtime DLL での安全な生成用公開接続点は未確認。将来は判定エンジンの内部共有と実パッケージでの重複診断確認が必要。Invariants・JSON の規約は別実験。直接の new はコンパイラで拒否でき、record copy の自動変換や Code Fix は未実装。

`--measure` は同じ runtime と 2 項目の record 20 型を入力に、生成器の有無を 2 組暖機して 8 組で順序交替する。生成 UTF-8 バイト、DLL サイズ、メソッド本体の IL バイト合計、Roslyn ドライバー時間（出力量取得を含む）、構文解析から Release emit までの時間とプロセス全体の割当差を出力する。参照は再利用し、毎回コンパイルとドライバーを新規作成。MSBuild 全体、IDE 増分、別の最終形状 Analyzer の費用は含まない。
