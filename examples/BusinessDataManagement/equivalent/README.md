# 受注の編集と初回グループ化で省ける費用

[共通設計 #411](https://github.com/Immutive/Immutive/issues/411) の比較。手書きでも同じ不変値にするための内部アクセスはこの調査ブランチにだけ置く。製品の公開 API、配布物、CI には含めない。

## 比較方法

基準は main `6bfeeb27d2528e8b82a3813e7e29f846f11c4328a02ec5a5dd1c70b26dd356a4`。同じ対照を足した [旧版](https://github.com/Immutive/Immutive/commit/4bf63ff5420b030be30d620ccac9bb457f951073648b95012b2d0636980e1ba9) と、製品ソース3本を変更した [新版](https://github.com/Immutive/Immutive/commit/e2964c71b45b839e1d8af501dd545bdac7f0f5d06267e57319078381567aa62b) を比較した。測定時のソースを固定したもので、製品の差分は開発ブランチ fc37472 と同じ。Debian 13 x64、Xeon Platinum 8573C、CPU 上限4、SDK 11.0.101、.NET 10.0.16 Release。共有環境のためプロセスを1本ずつ CPU 3 に固定。絶対時間にはばらつきがある。

1. 上記2コミットのルートでそれぞれ `dotnet build examples/BusinessDataManagement -c Release -o <出力先> -p:EmitCompilerGeneratedFiles=true`。出力先を old と new に分ける。runtime は old のコピーで Immutive.StructuralView.Editing.dll だけを new から置換した切り分け用。実測時は同じ出力先を保存し、新版アプリのコンパイルだけ既にビルドした参照を用いて単独で再実行した。
2. [同じ契約の対照](../Equivalent.cs) を `DOTNET_TieredCompilation=0 taskset -c 3 dotnet <出力先>/BusinessDataManagement.dll --compare equivalent product` で実行。old1、new1、runtime1、new2、old2 の順。末尾2では最後の引数を hand にする。round 24 は各ケース最初の1回で、後続ケースは既に共通処理を実行済み。7回の予熱後、0〜23 は各回の先行方式を交替し、編集は1,024回、構築は8回、append は各回1件。append だけは製品側のみ、予熱5回で round 24 なし。時間と同一スレッドの管理割当は CSV の ns と bytes を各回の件数で割る。検証は測定の外。製品側の初回観測は先行順で変わり、10行1変更では旧1.56〜12.56 ms、新1.55〜6.25 ms。プロセス起動は含まず、初回の優劣は判定しない。
3. 通常の JIT 設定で old1、new1、new2、old2 の順に、各回 `taskset -c 3 dotnet <出力先>/BusinessDataManagement.dll --compare collections`、続けて `--compare snapshots`。既存の [注文索引](../OrderIndexes.cs) と [編集例](../Comparison.cs) の全行を収録した。snapshots は1操作あたり、collections は1回の構築または照合あたり。SQLite 保存・再読込は入力準備で、画面・保存全体の短縮を示すものではない。
4. [モデルのコンパイル](../compile_draft.py) は `taskset -c 3 python3 examples/BusinessDataManagement/compile_draft.py <old> <new>`。既存の [設定アプリの測定](../../ConfigurationEditor/build_probe.py) と同様、SDK の csc 起動からモデル DLL 出力まで。Model.cs の全属性を残し、生成器と Analyzer を使う。復元、Razor、全体ビルド、IDE 応答は含まない。compile.csv の version 0 が旧、1 が新。0 組目を除外する。

## 同一契約の定常時

旧・新・手書きは各48回の中央値（時間 ns / 割当 B）。手書きは新版と同じライブラリを使用。版間の時間比は各プロセスの中央値を1組目、2組目の順で新÷旧とした。最後の列は各回の新÷手書きの中央値と四分位範囲。未変更行は同じ参照で、未変更の注文は原本そのものを返した。

| 行数・変更数 | 旧 | 新 | 手書き | 版間の時間比 | 対手書き |
|---|---:|---:|---:|---:|---:|
| 10・0 | 7.7 / 0 | 7.3 / 0 | 7.5 / 0 | — | — |
| 10・1 | 4,116 / 1,704 | 2,006 / 1,160 | 1,742 / 1,112 | 0.35、0.64 | 1.06（0.88〜1.23） |
| 10・8 | 4,526 / 3,496 | 3,114 / 2,952 | 3,145 / 2,736 | 0.56、0.89 | 1.09（0.78〜1.33） |
| 100・0 | 7.7 / 0 | 7.6 / 0 | 7.6 / 0 | — | — |
| 100・1 | 7,911 / 3,960 | 6,713 / 3,416 | 6,953 / 3,368 | 0.77、0.96 | 0.96（0.82〜1.14） |
| 100・8 | 10,904 / 5,752 | 8,407 / 5,208 | 8,746 / 4,992 | 0.72、0.89 | 1.02（0.86〜1.19） |
| 1万明細の構築 | 1,334,263 / 1,208,992 | 1,265,806 / 1,181,344 | 1,276,738 / 1,181,216 | 0.96、0.94 | 0.95（0.84〜1.19） |
| 構築直後の1件追記 | 2,600 / 1,400 | 3,600 / 1,504 | — | 1.47、1.36 | — |

### 編集 #413

手書きの再構築にも同じ EditSession、生成された編集用の型、検証設定、TryBuild、キーと重複の検査、未変換入力の拒否と訂正、未変更参照の共有、所有権移管を使う。型固有のスロットとコンストラクターだけを直接記述する。利用側はこれを保守せず、Draft の宣言と BeginEdit で済む。

子ノードを辞書から直接調べるだけで10行1変更は1,704→1,424 B。残る行取得の重複を生成した引数位置で省くと1,160 B。キー検査を含む行数に比例した走査と新規配列は残す。この4条件では変更時にいずれも544 B減。通常設定の snapshots の rebuild でも同じ割当差で、10行1変更の時間中央値は4.28→3.04 µs、10行8変更は7.99→9.08 µs、100行1変更は22.22→22.96 µs、100行8変更は41.49→41.97 µs。4条件とも旧新の四分位範囲は重なる。一律の高速化とは判断しない。手書きとの時間差も分散内だが、型付き Fields の生成を経由する版には変更1行で48 B、8行で216 Bの差が残った。型別にフィールド取得を重複出力する案は、これが支配的な実例が出れば再評価する。

編集の生成ファイルは5,003→5,019 B。比較用アプリ DLL はともに193,024 B、Editing は151,552 B、生成器は137,216 B。モデル単体 DLL は27,648 Bで同じ。6対のコンパイル時間は中央値2,844→3,228 ms、対ごとの比は中央値1.036、範囲0.954〜1.194。再評価が必要な時間差かは断定できない。増分入力や公開型は変更していない。多モデルで差が継続する場合は全体ビルドと IDE で再検証する。AOT の速度とサイズは未測定。

### 商品別明細 #412

明示した両比較器と同じ射影を使用。手書きは .NET 10 の CollectionsMarshal を使い、同じ内部キーと ValueArray を凍結して本物の ValueLookup を返す。商品ごとの順序、重複、欠損、数量合計、追記後の旧値と未変更グループを照合。初回に全グループを凍結するとき、全明細の変更キー登録とグループ再検索を省く。入力件数とグループ数に応じた既存の計算量は変えず、初回の変更集合のバケットとエントリを保持しない。長期保持量は未測定。比較版の製品 DLL は194,048→194,560 B。初回追記に変更集合の容量確保が移る。初回構築と別測定の初回追記の差を合算した推定では27,544 B減る。毎回多数のキーを変更する場合や小さい表での損益は別途確認が必要。

通常設定の collections では保存した1,000注文、900商品、1万明細（数量合計19,900個）と欠損を照合。構築の中央値3.76→3.21 ms、割当は上表と同じ。照合は0.487→0.474 ms、両方50,424 B。新版の LINQ ToLookup は構築0.653 ms / 923,728 B、GroupBy と値辞書の合成は2.97 ms / 1,308,032 B。LINQ は値等価性がなく、合成は欠損と null キーの契約が異なる。単発集計では引き続き LINQ が適切。比較・更新可能な値が必要な経路にだけ今回の改善が効く。入力ごとの生成や専用の単発 API は不要。

## 5製品での選択と再評価条件

以下の既往値は今回の再測定と区別する。基準版の [設計思想](../../../docs/design-principles.md) にある注文の確定・訂正から、利用側が自分で記述する必要がある部分と共通で保証できる部分をたどった。

- **StructuralView 1.0.1**　明示的な Define と From も選べる。型・キー・編集の引数を手で転記しない価値があり、直接アクセスと型付き Fields を生成する。[生成器](../../../products/StructuralView/src/StructuralView.Generator/StructureSchemaGenerator.Editing.cs)から [EditRows.Build](../../../products/StructuralView/src/StructuralView.Editing/EditRows.cs) へ検査を委ね、選択や属性の誤用には SVGEN004/006 を保つ。旧 [生成と Reflection の測定](../../../products/StructuralView/benchmarks/README.ja.md) は時間範囲が重なり、現行版の優劣は示さない。ValueList の操作を型間で共有する案は、生成済みの公開入れ子型と戻り型を維持する転送費がある。多数のルートで IL が問題になるときに見直す。StructurePath の初回展開で親から直接配列を埋める案も、深い経路を初めて読む処理が実アプリで支配的になったら比較する。
- **Invariants 1.0.0**　[受注](../Model.cs)で範囲と Fits を一度定義する。標準属性と通常のヘルパーだけでは private コンストラクター、型付き Create、TryCreate の転記が残る。[FactorySource](../../../products/StructuralView/src/Immutive.Invariants.Generator/FactorySource.cs) の直接比較と宣言ごとの失敗記述子は残し、違反と翻訳、例外はランタイムで共有する。Guard は構築の迂回を、INV004 は成立しない比較を診断する。非ローカライズ時の複数違反の追加処理 Add は共通化候補。ただし別アセンブリからの呼び出し口と初回初期化の費用が生じる。多数の型でサイズに効く場合だけ、順序・全件・リソース取得・単一違反の再利用を維持して試す。[旧40型](../../../products/StructuralView/eng/quality/history.json) の ae24c3c は再ビルド比0.992、生成64,640 B。現行の実行時の根拠にはしない。[旧受注対照](../Comparison.cs) は違反を返さず、同一契約の比較から除外。[#284](https://github.com/Immutive/Immutive/issues/284) は受否だけで済む操作全体に実益がある場合、[#15](https://github.com/Immutive/Immutive/issues/15) は2用途以上で部分更新が必要になった場合に再評価。親や集合の訂正先は [#253](https://github.com/Immutive/Immutive/issues/253) に残す。
- **ValueCollections 1.1.0**　[比較器を含む値等価性](../../../products/ValueCollections/docs/ja/api.md)は型に依存せず、ValueArray の .NET 10 は既に比較器を確認して Span.SequenceEqual を使う。型別生成を加えず、VC001〜003 の比較・破棄の診断は対象シンボルのあるコンパイルに限る。[#326](https://github.com/Immutive/Immutive/issues/326) では1,681組中232組で表示・再読込に差があった。値が等しいことだけで保存を省かない。差分や複数キーの保存負担は [#254](https://github.com/Immutive/Immutive/issues/254) と [#255](https://github.com/Immutive/Immutive/issues/255) で実履歴と照合する。
- **Immutability 1.1.0-alpha.1**　[設定の履歴](../../ConfigurationEditor/Model.cs)で readonly だけでは要素の可変な別名を排除できない。[Analyzer](../../../products/Immutability/src/Immutive.Immutability/ImmutabilityAnalyzer.cs) は型ごとに到達経路を診断する。検査起点別の循環管理と上限を保ち、編集を越えて診断を使い回さない。内部属性の固定注入は各アセンブリの定義とシンボル照合を保って手動複製を省く。[旧 alpha](../../../products/Immutability/experiments/performance/README.ja.md) の属性1ファイル1,022 B は手書きと同じ DLL サイズ。[VS Code](../../../products/Immutability/experiments/hosts/vscode/results.ja.md) で型解決を遅らせても子の p95 は95.66→97.23 ms、親の約500 msの要求待ちは標準診断でも再現。要求後の解析が主因になったら別文書の親・取消と修正後の消失も再検査する。
- **Purity 1.0.0-beta.3**　[制約の例](../../../products/Purity/examples/InvariantRules/Program.cs)では隠れた入力や例外をビルド時に示す。不変な型でも getter が時計を読める。固定の内部属性を注入し、利用コードの書き換えやメモ化は行わない。[Contracts](../../../products/Purity/src/Immutive.Purity/Contracts.cs) は同じコンパイル内の意味モデルを8件まで共有し、判定、呼び出し経路、残り予算は起点別。[#402](https://github.com/Immutive/Immutive/issues/402) は beta.2 比で受注例の再ビルドが7.1%短く、128呼出では6.5%長い。受注1文書の初回277.5 ms、編集時4.91 ms。実コードの未確認理由を [#409](https://github.com/Immutive/Immutive/issues/409) で分類し、参照の再束縛が主因なら、実装変更や参照 DLL のみの場合に誤認しないことを確認して再検討する。

生成器の増分処理では、StructuralView の表示リソースと複数ルートの検証型重複排除、Invariants の型シンボルと Compilation の組が依存範囲を広げ得る。[#318](https://github.com/Immutive/Immutive/issues/318) の前提では再生成を16件から1件に絞っても意味解析は16件のままだった。局所編集だけでなく参照先、共通型、リソース、算術設定を変更し、新規ドライバと出力・診断・位置が一致して待ち時間も減るまで、構文だけに依存する再利用は採らない。診断主体の2製品は PostInitialization の固定ソースだけで、モデル別生成を足す根拠はない。
