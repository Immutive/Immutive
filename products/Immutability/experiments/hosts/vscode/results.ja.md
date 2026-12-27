# VS Code での未保存の編集と診断の反映時間

## 2026-12-27　未保存の変更を親と子で追う

[測定値と実行記録](https://github.com/Immutive/Immutive/pull/158) · [#73](https://github.com/Immutive/Immutive/issues/73)

Linux x64、VS Code 1.151.1、C# 拡張 11.10.7、SDK 10.0.405。編集対象の Sample、Sample を保持する Owner、別文書の998型で計1,000型。自動保存を切り、子を前面にした。時間は編集開始から診断 API で正しい状態を最初に確認するまで。後続の安定確認時間と描画は含まない。1起動につき36編集、各条件2起動。p50 / p95 は ms。共有環境なので別の実行との絶対値比較には使わない。

| 別文書の親子 | 子 | 親 | 子 / 親の診断要求を処理した時刻の中央値 |
|---|---:|---:|---:|
| 現行実装 | 64.83 / 95.66 | 572.06 / 655.07 | 1 / 505 |
| コレクション型の解決を遅延 | 64.11 / 97.23 | 571.65 / 656.49 | 1 / 505 |
| 別試行の標準 CS0029（パッケージなし） | 62.91 / 67.04 | 565.06 / 571.96 | 1 / 504 |

現行、変更、変更、現行の順。親子の警告 ID、位置、重大度、文言、修正後の消失を保存ビルドと照合した。変更案の差は約15 ms の観測間隔より小さく、p95 も改善せず、採用しなかった。標準診断では string 型で受け取る値を int、bool、string の順に変更。同じ型数で通知の時期を調べた別の例であり、両者の差を解析器の実行時間とはみなせない。

要求の時刻は C# 拡張の `C#.log` で `textDocument/didChange` の処理開始から、各文書について最初に `textDocument/diagnostic` で `found in workspace` と記録されるまで。複数の診断カテゴリを含む。親の要求前に約0.5秒が経過する傾向は標準診断でも再現した。IDE の固定仕様や全環境の下限とはみなさない。

### 親と子を同じファイルに置く場合

別の実行で同じ nupkg を使い、同一、別、別、同一の順でファイル配置を比較した。別文書の親は開いたまま。親子の結果が揃うまでの p50 / p95 は別文書 612.70 / 752.51、同一文書 142.03 / 185.88。子だけなら別文書 78.14 / 143.21。同一文書では2件をまとめて確認した。小さく密接な親子を同時に確認したい場合の選択肢で、既存コードの一括再配置は推奨しない。閉じた親や背面編集後の回復は[別の検証](../../performance/recovery.ja.md)を参照。

以下の指定を後述の実行コマンドに追加する。ログは実行ごとに別の出力先に保存する。

- 別文書で親も開く場合は `IMM_EDITOR_DEPENDENTS=1`。
- 親子を同じ文書で検査する場合は `IMM_EDITOR_SAME_FILE=1`。親を閉じる設定とは併用しない。
- 診断要求を照合する場合は `IMM_EDITOR_TRACE=1`。テスト専用プロジェクトのログを使う。

## 2026-12-24　単一の編集対象

2026-12-24 の [GitHub Actions 実行記録](https://github.com/Immutive/Immutive/actions/runs/51556494623/job/159340879676) では、次の4状態すべてで VS Code の診断と保存してビルドした結果が一致した。Ubuntu x64、VS Code 1.151.1、公式 C# 拡張 `ms-dotnettools.csharp` 11.10.7、SDK 10.0.405、net10.0、C# 13、`Immutive.Immutability` 1.0.0-alpha.1 を使用した。

| 編集順 | `Sample.Values` の型 | 開いている文書の警告とエラー |
|---|---|---|
| 1 | `ImmutableArray<int>` | なし |
| 2 | `int[]` | IMM001 が1件。原因は `Sample.Values (array int[])` |
| 3 | `IReadOnlyList<int>` | IMM002 が1件。原因は `Sample.Values (unverified type IReadOnlyList<int>)` |
| 4 | `ImmutableArray<int>` | なし |

両警告とも `Models.cs` の4行27列から型名 `Sample` の6文字を指し、メッセージ全文が一致した。IMM002 への切り替え時に IMM001 が消え、修正後にはどちらも残らなかった。

[画面撮影を有効にした実行](https://github.com/Immutive/Immutive/actions/runs/51557038861/job/159342687369) で取得した1型のプロジェクトの画像4枚も確認した。警告時は型名 `Sample` に黄色の波線が付き、Problems には該当する ID と `[Ln 4, Col 27]` が1件だけ表示された。最初と最後の `ImmutableArray<int>` では波線がなく、Problems は両方とも `No problems have been detected in the workspace.` と表示された。画面幅の都合で IMM002 の理由の末尾は省略されており、全文の一致は診断 API で確認した。

## 診断の反映時間

冒頭の実行で、画面撮影を無効にして測定した。

| プロジェクト内の対象型数 | 起動・動作確認後の編集回数 | p50 | p95 |
|---:|---:|---:|---:|
| 1 | 36 | 63.62 ms | 96.49 ms |
| 1,000 | 36 | 78.73 ms | 113.01 ms |

## 測定範囲

[ビルド用スクリプト](build.py) がローカルフィードから nupkg を復元し、各状態を個別に保存・ビルドして、SARIF から期待値を取得する。警告 ID、原因への経路、位置と重大度をここでも検査する。1型のプロジェクトに加え、別ファイルに無関係な `[Immutable]` レコードを999型追加したプロジェクトでも検査する。

[テスト](test.js) は VS Code の拡張ホストで `Models.cs` を開き、自動保存を無効にして `Values` の型だけを書き換える。起動直後はまず IMM001 を発生させ、プロジェクトの読み込み前に警告がない状態を成功と誤認するのを防ぐ。各編集後、対象文書の診断更新通知を待ち、`vscode.languages.getDiagnostics` の警告・エラーを確認する。ディスク上の原文が不変であることも照合する。

動作確認後、警告の発生・切り替え・解消を12回ずつ繰り返す。時間は `editor.edit` の直前から診断が期待値に一致するまで。約15ミリ秒間隔で観測し、一致が警告時150ミリ秒、解消時500ミリ秒続くことを確認する。この確認時間は測定値に含めない。パーセンタイルには昇順の `⌈件数 × 割合⌉` 番目を用いる。

測定対象には VS Code と C# 拡張の処理、通知待ちが含まれる。IDE の起動時間、画面上の波線や問題一覧の描画、Analyzer 単体の実行時間は対象外。1,000型の条件でも編集対象は1型で、全型が依存する定義を変更した場合の性能は分からない。

## 再実行

使い捨ての Linux x64 環境で SDK 10.0.405、Python 3、curl、tar、Xvfb、xauth と VS Code の実行に必要な共有ライブラリを用意する。検証済みの nupkg の絶対パスを `package` に設定し、製品ディレクトリで次を実行する。

```sh
export RUNNER_TEMP="$(mktemp -d)"
bash experiments/hosts/vscode/run.sh "$package"
```

[実行スクリプト](run.sh) は既定で実行時の VS Code 安定版と公式 C# 拡張を取得する。特定の版が配布されている場合は、次のようにそれぞれのバージョンを指定できる。指定した版と実際に読み込まれた版が異なれば検査に失敗する。

```sh
IMM_EDITOR_CODE_VERSION=1.151.1 IMM_EDITOR_CSHARP_VERSION=11.10.7 \
  bash experiments/hosts/vscode/run.sh "$package"
```

1型と1,000型のそれぞれで空の NuGet キャッシュと新しいユーザープロファイルを使い、Xvfb 上で Electron を直接起動する。再実行時は nupkg 内の ID とバージョン（`Immutive.Immutability` の 1.0.0、1.0.1 および対応する alpha.N、beta.N、rc.N）を検査し、完全一致のバージョン指定で復元する。復元した nupkg と入力ファイルの全バイトを比較する。

`$RUNNER_TEMP/immutability-editor/` に、VS Code と拡張の版（`version.txt`、`extensions.txt`）、VS Code の配布アーカイブと同梱されている場合は Language Server DLL の SHA-256（`host.sha256`）、入力・復元後の nupkg の SHA-256（`build-1.txt`、`build-1000.txt`）、各編集の結果と時間（`1.json`、`1000.json`）を記録する。

画面も検査する場合は `scrot` を用意し、実行時に `IMM_EDITOR_CAPTURE=1` を指定する。1型の条件で Problems パネルを開き、上表の4状態を同じ出力先の `visual/` に PNG 形式で保存する。画面の確認は手動で行う。
