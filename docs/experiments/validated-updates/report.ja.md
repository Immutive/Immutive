# 検証付き階層更新はどこまで共通化できるか

**UI 外で一括確定する用途はある。現時点では手書きの変更と既存ファクトリを推奨する。** 配送のように検証済みの子を組み替える場合は、Invariants から型付き更新を生成できた。一方、設定の全行検査も、受注の旧引当解除・再集計・版照合も消えなかった。両アプリで実装を純減できるという[事前条件](protocol.ja.md)を満たさず、新製品も公開 API も提案しない。

[#6 P4a](https://github.com/Immutive/Immutive/issues/6#issuecomment-8114378859) の隔離実験。基準 main は [0f534d4](https://github.com/Immutive/Immutive/commit/0f534d4d3759fedeacf4fedd4a93981a6b972708c2420c054ca767cdc5edad6f)、[比較条件 a525db6](https://github.com/Immutive/Immutive/commit/a525db6571a60c04012c62b53d2b6c16a55ef0fda7345a92faead847bf166f2b)、[測定ソース ec85587](https://github.com/Immutive/Immutive/commit/ec855870c40869d095bf974e74ca5b15ecdb45cee0b334c1b5c6e1079db0bb79)。開発中のソース参照であり、公開済みパッケージの互換性判定には使わない。

## 保証が成立する範囲

| 方式 | 確定を許可するもの | 更新経路と制約 |
|---|---|---|
| [A 任意生成](A/notes.ja.md) | 元の Factory・Guard と生成された各型の TryCreate | 変更値を合成し、指定された子から親へ確定。同じコンパイル内の対応する非循環型。集合・外部型・非公開の追加状態は対象外 |
| [B 独立生成](B/notes.ja.md) | モデル所有者の Build。配送では TryCreate に接続 | 元値を読む型付きの作業値を生成。子の確定順・任意子・非公開状態は明示する。正しくないファクトリ、可変な子、別経路の new や with まで防げない |
| C 手書き | 検証用下書きから既存の確定処理を一度呼ぶ | 重複コピーを避け、親ごとに組み立てる。順序や漏れは利用側で検査 |
| D [現行 Editing](../../../products/StructuralView/src/StructuralView.Editing/EditSession.cs) | 作業値の TryBuild に加え、アプリの最終判定。生成保証型は構築時にも Create | 編集用のスキーマ・セッションを使う。TryBuild だけでは手動検証の成功も保存も表さない。未変換入力・履歴・診断は別に試す |

全案で原本と子は深く不変、規則は決定的で副作用なし、既存台帳は整合済みと仮定した。成功時だけ新しい確定ルートを返し、通常の違反では null と理由を返す。操作の誤り・規則からの例外・取消は外へ伝播する。編集途中の数値や下書きは確定値ではない。同期呼出しの作業中に部分保存しない。任意のコールバックの副作用、別名からの書換え、同時操作、認可、外部在庫の鮮度や DB の原子性を型だけで保証しない。

### 利用例と操作の選択

[既存の配送計画](../../../products/StructuralView/website/invariants/Program.cs)で、区間 10〜20・期限20 を 30〜40・期限40 に移す。開始だけを先に確定すると拒否される。以下は各実装の要点。原本 `plan` は検証済みとする。

```csharp
// A  変更値は別の原本にも使える。子の生成失敗を親に伝える。
var change = new DeliveryPlanUpdate()
    .ChangeWindow(new DeliveryWindowUpdate().WithStart(30).WithEnd(40))
    .WithDeadline(40);
var moved = change.TryApply(plan, out var path, out var violations);

// B  外部型や手書きの構築規則も登録できる。子から親への受け渡しは明示する。
var window = WindowChange.From(plan.Window).SetStart(30).SetEnd(40).Commit(out var error);
var result = window is null ? null
    : PlanChange.From(plan).SetWindow(window).SetDeadline(40).Commit(out error);

// C  元の配送方法を共有し、各ファクトリを一度ずつ通す。
DeliveryPlan? next = null;
if (DeliveryWindow.TryCreate(30, 40, out var valid, out var issues))
    DeliveryPlan.TryCreate(plan.Shipment, valid, 40, out next, out issues);

// D  元モデルの外にスキーマ用の Envelope を一つ置く。
var editor = Envelope.StructureSchema.BeginEdit(new(plan), validation: false);
editor.Batch(f => {
    f.Plan.Window.Start.Set(30);
    f.Plan.Window.End.Set(40);
    f.Plan.Deadline.Set(40);
});
bool built = editor.TryBuild(out var envelope, out var failure);
```

- A の `WithX` と B の `SetX` は通常の型付きメソッド。補完可能で単一・複数とも同じ形。指定フラグまたは元値のコピーで型なし default、null、非指定を区別する。元モデルに With / TryWith を生やさず、同名のプロパティを検査した。A の生成型名や B の予約名を含む任意の名前空間の安全性は未保証。
- `TryUpdate(edit => ...)` はネストした入力が読みやすいが、捕捉した編集オブジェクトの失効と再入の管理が要る。今回は A の不変な変更値、B の readonly ref struct、既存 D のセッションに絞った。A の再利用は値の再適用、B は既存値を持つコピー。いずれも元のモデルに書き戻すハンドルを渡さない。例外型 Update は通常の違反処理を簡潔にしなかったため追加していない。
- [行の操作](Run/Rows.cs)は `Edit<QueueRule>.Set(1, 3)` などの値で、位置は Move 時点の添字。Set の意味は行ごとのアダプターで固定。ByKey のフィールド補完は D が優れる。順に適用し後勝ち。移動後もキーで選び、削除済みキーは同じ一括操作では予約する。操作列や一時バッファを確定モデルに保持しない。値の再設定を繰り返すと中間行が増え得る。
- [#15 の旧試作](https://github.com/Immutive/Immutive/issues/15#issuecomment-8096384787)の期限 default・速達の明示 null を再検査した。選択型 A は最初に失敗した型の全違反と先頭の経路、B のアダプターは先頭コードを返す。同じ RangeAttribute だけでは Start と End を区別できず、4方式の Move が返すのは Window.RangeAttribute まで。テストで同じ値を元のファクトリに再投入し Members を照合した。更新結果だけで項目を区別するには経路の追加が要る。任意コードの分解や多言語のセル表示をこの文字列に依存させない。

## 実アプリに戻すと何が残るか

[設定](../../../examples/ConfigurationEditor/Model.cs)と[注文](../../../examples/BusinessDataManagement/Ledger.cs)のソースを直接リンクし、JSON 生成器の同名出力を避けるため別アセンブリに分けた。公開ホストや製品ファイルを改変していない。

- **設定**　最小2・上限10・割当5+3から、上限4を先に置き3+1で確定、3+2は拒否。9×9×4組を各方式で整数条件と JSON 往復に照合。行移動、追加・削除、合計65、名前、0/32/33行、未変更の兄弟も検査した。JSON と対話入力は既に `Settings.Accept` に合流する。[DraftRules](../../../examples/ConfigurationEditor/DraftRules.cs) は変換不能の値から合計を推測できず、セル別の位置と翻訳も必要。両者が共通に使えるのは確定可能な値の計算と Budget の判定。Accept が理由を返さないため、この試作でも [Explain](Run/Applications.cs) に失敗時の行走査が残る。
- **受注**　既存アプリの合成商品10万件を SQLite で作成。SKU 1 の在庫40、他注文10、旧注文5+3。旧引当だけを外すと20+10は受理、20+11は拒否。10×9組、異なる SKU で後半だけ不正、重複、0/100/101行を照合。`Without(1).Add` の失敗時に out 値を公開すると旧注文が消えるため、成功時だけ結果を使う。同一 Store の二つの Ledger で版2から一方が版3を保存し、古い候補を拒否して再読込した。正当な候補でも保存成功は別の条件。外部条件を固定するのはアプリで、B の必須入力を指定できることは権限の証明にならない。
- **比較の限界**　A は両アプリのコレクション親を生成できない。[統合比較](Run/Applications.cs)の A 欄は共通の手書き行更新と既存判定、B 欄は同じ行更新と[生成アダプター](Run/Integration.cs)を通す。広幅の A/B は同一実装。ここでの差から生成器の優劣を決めない。別に[実物の Budget・Allocation](Run/Submodels.cs)で生成 A/B を直接測った。これは集計済みの値を渡す部分で、親や在庫処理の代用にはできない。
- **回帰**　.NET 10/11 の各実行で既存の設定97件と受注1,487件、[追加の照合](Run/Contracts.cs)2,458件を通した。後者はアサーション数。下位モデル生成後に最上位で違反・例外・取消となる場合と再試行、欠損行、削除行、同じキーで追加し直した行への古い参照を含む。親から見える依存が不明なら全行・全祖先を調べる。他注文は既存の確定した集計値を使い、全注文の再構築はしていない。

## 測定結果

Debian 13 x64、AMD EPYC 9V74、論理 CPU 5 が可視、cgroup は4 CPU 相当・16 GiB。共有環境、SDK 11.0.101、Release、.NET 10.0.16 / 11.0.1、実行時間の比較は TieredCompilation=0。アプリの [Comparison](../../../examples/ConfigurationEditor/Comparison.cs) の計時・割当・保持量と [SnapshotComparison](../../../examples/ConfigurationEditor/SnapshotComparison.cs) の順序交替を[測定コード](Run/Bench.cs)に適用した。方式ごとに同回数の準備後、順を回して8組。1組32〜2,048回。各方式の結果を検査し、最終値を生存させる。

下表は **.NET 10 の中央値、1操作の ns / スレッド割当 B**。行更新の A・B の制約は上記の通り。上から8行は入力の整数変換からメモリ上の確定まで。SKU 在庫は準備済みの同一スナップショットを使う。配送以下は型付き入力の適用と検証。生成型を含む全経路で同じ入力を使用した。

| 入力 | A | B | C 手書き | D 編集開始を含む |
|---|---:|---:|---:|---:|
| 設定・変更なし | 120 / 392 | 113 / 392 | 113 / 392 | 299 / 1,288 |
| 設定・1行 | 275 / 576 | 284 / 576 | 258 / 576 | 4,241 / 6,648 |
| 上限と2行 | 364 / 656 | 316 / 656 | 320 / 656 | 11,900 / 12,016 |
| 合計超過 | 1,187 / 1,408 | 952 / 1,408 | 799 / 1,408 | 15,575 / 12,768 |
| 32行すべて | 2,845 / 3,336 | 2,806 / 3,336 | 1,699 / 3,336 | 104,387 / 110,024 |
| 受注2行 | 837 / 1,464 | 986 / 1,464 | 1,253 / 1,464 | 9,105 / 11,056 |
| 在庫超過 | 1,212 / 1,440 | 951 / 1,440 | 840 / 1,440 | 9,984 / 11,032 |
| 4,096行中の末尾1行 | 74,544 / 110,824 | 58,367 / 110,824 | 59,198 / 110,824 | 283,255 / 194,248 |
| 配送区間と期限 | 52 / 64 | 36 / 64 | 28 / 64 | 8,170 / 10,480 |
| Budget | 30 / 32 | 18 / 32 | 14 / 32 | 5,080 / 5,440 |
| Allocation | 17 / 32 | 18 / 32 | 14 / 32 | 2,312 / 3,628 |
| 深さ1 | 15 / 24 | 19 / 24 | 15 / 24 | 1,751 / 3,068 |
| 深さ3 | 73 / 88 | 48 / 88 | 37 / 88 | 5,887 / 6,924 |
| 深さ10 | 906 / 312 | 327 / 312 | 257 / 312 | 22,653 / 23,536 |

[.NET 10 生データ](results/runtime-10.csv)・[.NET 11 生データ](results/runtime-11.csv)・[両環境の中央値と最小・最大](results/summary.csv)。設定一括の C は .NET 10 で 278〜3,597 ns、D は 7,179〜133,073 ns。.NET 11 の同じ操作は C 387 ns / 656 B、D 15,315 ns / 11,944 B。各組の D/C 時間比の中央値（最小〜最大）は .NET 10 で 38.4倍（2.0〜399.1）、11 で 24.8倍（0.8〜77.5）。配送は A/B/C が各64 B、深さ10は各312 B、.NET 11 の時間は深さ10で A 1,250 ns、B 427 ns、C 314 ns。A はネストした変更構造体をコピーする。深い参照の繰返しと各祖先の葉の読取りも含むため、実行時間の線形性や小差の有意性は主張しない。

- **段階別**　.NET 10 の設定一括で用意済み下書きの更新だけなら A/B/C/D は 152 / 137 / 121 / 10,998 ns、検証付き確定だけなら 85 / 84 / 87 / 84 ns（各296 B）。受注の確定だけでは4方式とも1,152 B。独立した反復の中央値は足し合わせられない。純粋な規則の CPU 時間、JSON 解析、UI 描画、DB 書込みは切り出して計時していない。
- **対話費**　D は新規セッション、Batch、TryBuild、最終判定。Interactive で履歴20、スキーマ検証、DraftRules、Problems の列挙を追加すると設定一括は62,213 ns / 42,752 B。実際の画面で継続利用するセッションを毎操作作る必要はない。履歴単独の増分とは解釈できない。
- **保持量**　各方式で4,096結果（広幅は128）を保持し、GC.GetTotalMemory(true) の差を件数で割り3組の中央値を求めた。設定一括は 208 / 208 / 208 / 248 B、配送は 64 / 64 / 64 / 144 B。プロセス全体の差に他の回収やキャッシュが混じる。負の標本や null でも正になる例を生データに残した。正確なオブジェクトサイズやリークの判定には使えない。
- **最小再構築量**　木で異なる値を持つ葉からルートまでの経路の和集合が必要な新規ノード数の下限。親・明細の参照を数え、配列・辞書内部や DTO を除く。設定の単一/一括/32行は行+Budget+Settings で3/4/34、受注は2行+Order+Book で4、配送は2、深さ1/3/10は1/3/10。各方式とも成功結果で下限に一致。変更なしは下限0に対し Accept が2個作る。4,096行の例は2個で未変更の4,095/4,095行を共有するが、連続配列は全参照のコピーと全件検証が必要。単発更新だけで32,880 B（A/B/C）、確定でさらに77,896 B。配列の更新は O(n)、小さい集合の k 回のキー検索は最悪 O(nk)。大きい集合の複数更新用索引の効用は未測定。
- **呼出し**　[別ビルドの集計](results/counts.csv)は .NET 10。製品ソースの一時コピーで明示規則とルート検査にカウンターを挿入。全引数のある入力で Budget は2規則、他は1規則が必ず走るため、ファクトリ回数は規則実測から換算した。Range や生成された null 判定は別カウントしていない。配送は子1回と親1回で Shipment の再判定なし。設定は成功時 Budget 1回、拒否理由の取得で計2回、対話診断を読むと各1回増える。受注は同一 SKU につき1回。成功結果の新規参照と規則から換算した個数に、中間 Book、検査用 Allocation、失敗で破棄した値は含めない。合成階層の1型1規則のカウンターは時間測定でも有効。

## 依存と生成の費用

実線は実行時、点線はコンパイル時。試作の方式を同時に比較する Run は全経路を参照する。各方式の必須依存の確認には**独立した A と B** を使った。

```mermaid
graph LR
  A[単独利用 A] --> I[Invariants]
  A -.-> AG[選択生成 + Factory + Guard]
  B[単独利用 B] -.-> BG[独立生成器]
  BA[B の配送連携] --> I
  BA -.-> BG
  BA -.-> IG[Factory + Guard]
  C[手書きの配送] --> I
  D[現行編集 D] --> E[StructuralView.Editing]
  D -.-> SG[StructuralView.Generator]
  E --> SV[StructuralView]
  E --> V[StructuralView.Validation]
  V --> I
  App[設定・注文アプリ] --> E
  App --> VC[ValueCollections]
  App -.-> IM[Immutability]
```

- A/B とも StructuralView の属性・パッケージ、実行時の構造記述、式解析、Reflection による探索、文字列の更新パスは不要。A は Invariants 宣言と AssemblyMetadata の選択型名、B は Build の引数と属性が必要。両者ともコンパイル時の型情報を使い、業務規則・構築経路の定義が必要。エラーを表す文字列はパスによる書込みには使わない。
- 配布製品を使うなら A は Invariants 1件、B 単独は既存製品0件、B 連携と C の配送は Invariants 1件。D は Editing から Core と Validation、さらに Invariants に到達し、生成も使う。試作の B には追加のビルド用生成器が1つ必要。両試作は ProjectReference で、利用側に新規 NuGet をインストールしていない。A.deps.json は自分自身と Invariants のみ、B は自分自身のみ。生成器が参照する Microsoft.CodeAnalysis.CSharp 4.14.0 はビルド側の PrivateAssets。SQLite と JSON はアプリの関心事。
- [A の生成器](AGenerator/AGenerator.csproj)には既存の Factory/FactoryResources/FactorySource/Guard 4ファイル計439行と共通入力2ファイル103行をリンク。規則解析・診断・ファクトリ生成をそのまま実行し、更新側から RuntimeMarker、IsMarked、IsRequiredReference を直接使用。選択、プロパティ抽出・並び順、型の表記、更新コードは追加131行。[B](BGenerator/Generator.cs) は129行。B の単独時の既存生成器直接利用0、連携時は既存ファクトリを呼ぶ。どちらも StructuralView 生成器の直接利用0。D は従来の生成器をそのまま使う。
- 行数は改行を含むファイルの物理行（wc -l）。A/B 共通の行操作は84行を1か所で使用。B の両アプリの委譲は追加19行。既存アプリから実際に削除した行は0。A のプロパティ列挙・順序決定は既存 Factory の同様の3行と重なる。両者の型表示・コード出力は似ているだけで共用実績に含めない。部分重複を全体の再利用率に換算しない。設定の失敗理由の再取得は余分な Budget 呼出し1回を削減できる候補だが、全件の最終検査を外さない。
- [生成器の追跡](Probe/notes.ja.md)では無関係な変更で更新ソースの内容差は A/B とも0。A は3出力が Cached でも解析と文字列組立てを再実行、B は3出力が Modified。既存 Factory の内部記号を使う A は本体と一緒に変更を検査する必要がある。B はファクトリ引数とアダプターの整合、個別の配布・診断・版管理が増える。両生成器は元の宣言から独立に出力し、生成後にコンパイラーが参照を解決する。
- 将来の共有候補は、プロパティ、必須性、構築引数、対応不能理由を扱う**ビルド時**の処理。StructuralView は外部型・明示ファクトリ・キー・比較も扱い、[現行の構築選択](../../../products/StructuralView/src/StructuralView.Generator/StructureSchemaGenerator.Editing.cs)を Invariants の許容型と一律に統合できない。別の共通実行時ライブラリに履歴・翻訳・編集状態を持たせる根拠は得られなかった。

### 同じ配送モデルのビルド

[入力と実行方法](build_probe.py)・[全反復](results/build.csv)。依存を事前ビルドし、同じ配送3型を net10.0 の利用 DLL にコンパイル。準備1組の後、正逆を交互に3組。MSBuild の Rebuild と無関係な1ファイルを書き換えた増分 build。単一ノード、復元なし、サーバー無効。増分でも新規プロセスの起動とコンパイルを含む。生成量は生成器が出力した cs の総バイト、DLL は依存・PDB を除く利用側ファイル。テストを除く Move と登録部分の物理行に空行・using を含む。B は配送3型を登録し、Move だけなら ShipmentChange 1型を省ける。

| 利用側 | 手書き行 | 生成 B | DLL B | 再ビルド ms 中央値（範囲） | 増分 ms 中央値（範囲） |
|---|---:|---:|---:|---:|---:|
| 現行 Factory | 0 | 6,503 | 15,360 | 5,019 (4,535–5,632) | 5,353 (4,815–6,288) |
| A 未選択 | 0 | 6,503 | 15,360 | 4,974 (4,176–5,887) | 5,042 (4,547–5,742) |
| A | 17 | 13,401 | 25,088 | 4,836 (4,596–5,666) | 4,915 (4,192–6,326) |
| B | 50 | 11,111 | 18,944 | 5,227 (5,140–6,037) | 5,779 (5,132–7,634) |
| C | 16 | 6,503 | 15,360 | 5,485 (5,375–5,859) | 5,156 (4,866–5,209) |
| D | 32 | 25,616 | 29,696 | 5,640 (5,561–5,894) | 5,551 (5,399–6,349) |

未選択の追加生成は0、選択すると A は+6,898 B、B は+4,608 B。通常利用者のビルド時間への影響ゼロを意味しない。時間の分布が重なるため短縮を主張しない。旧40型の試作、IDE、配布パッケージのサイズに外挿しない。

## 採否と次の製品開発

1. **P1 を優先**　[#15](https://github.com/Immutive/Immutive/issues/15) で、既に検証した子・要素の不変性をどう確認し、集合違反を親のメンバー・行キーにどう対応させるかを [#54](https://github.com/Immutive/Immutive/issues/54) の全件反例と比較する。生成保証の延長として自然なのはこの部分。任意生成 A は同じ型を繰り返し組み替える実例が増え、生成費・衝突・多重違反を解消し、手書きより純減するときに再評価する。
2. **P2 は並行**　[#11](https://github.com/Immutive/Immutive/issues/11) で親変更後の違反行への復帰、複数行修正・取消・保存失敗を照合する。最小の共通責務は型付き変更の蓄積、変更のある枝の組立て、最終判定への引渡し。Editing は未変換入力、比較、表示、履歴、保存を維持する。現時点では切り出さず、全行走査と診断の重複が実際の継続セッションで問題になる場合だけ内部改善する。
3. **P3 と4製品**　ValueCollections は連続領域のコピーと行共有を別に測る。Immutability は要素と参照経路の検査を担う。操作の正当性は Invariants、編集体験は StructuralView とし、既存4製品間の必須依存は維持する。解析だけの共通化も、同じ対応集合・失敗契約を二つ以上の生成器で保守できるまで保留する。
4. **P4b・P5・P6**　UI 外で必要だったのは一回の確定で、セッション履歴の独立需要は未確認。B は通常の record と System.Version を扱えたが、独立製品を支える二つの非 Invariants 実用途は確認できない。Optics には値の読出し・変換・別ルートへの経路の再利用という固有の価値が残る。複数用途で既存 Fields や A の変更値の再適用以上の重複削減を示せたときに P5 を進める。Draft と Optics は個別に保留。既存製品のリリース条件にはしない。

## 追試

このディレクトリで `bash verify.sh` を実行する。先に [fixtures.py](fixtures.py) が合成モデルと計数専用の一時コピーを obj に用意する。対照実験と集計を含み results を更新する。既存の製品 CI は研究の全計測を実行しない。独立レビューで指摘された新規行の削除・同キー再追加、診断の登録だけで未評価だった経路に検査を追加した。手書きの無変更時にも編集用ラムダのキャプチャが32 B 混入したため、編集の呼出しを別メソッドへ移し、無変更の更新単体で A/B/C が0 B になることを両環境の全反復で検査した。登録だけでは設定一括で明示規則が2回のまま、Problems を読むと4回になることを[集計時にも検査](summarize.py)する。

A、B 単独の .NET 10 Linux x64 で Native AOT とトリミング版をビルドし実行した。別のテスト内容のため生成バイナリ同士のサイズは比較しない。B の型違い・入力漏れ・作業値のボックス化などの拒否手順は [B の記録](B/notes.ja.md)にある。

```sh
export DOTNET_PROCESSOR_COUNT=2
for m in true false; do
  for p in B A; do
    dotnet publish "$p/$p.csproj" -c Release -f net10.0 -r linux-x64 --self-contained true \
      -m:1 --disable-build-servers --artifacts-path "$PWD/artifacts/compiled-$m" \
      -o "$PWD/artifacts/$p-$m" -p:EnableNative="$m" \
      -p:CustomBeforeDirectoryBuildProps="$PWD/Publish.props" &&
      "artifacts/$p-$m/$p"
  done
done
```

未検証は統合アプリ・B の配送連携の AOT、Windows での試作、実画面の操作・支援技術、IDE 補完の実測、任意の型グラフ、第三者ファクトリの純粋性、外部在庫の再取得や分散トランザクション。再現した反例と有限入力の一致を一般の生成保証に拡張しない。
