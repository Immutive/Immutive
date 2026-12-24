# VS Code での未保存の編集と診断の反映時間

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

1型と1,000型のそれぞれで空の NuGet キャッシュと新しいユーザープロファイルを使い、Xvfb 上で Electron を直接起動する。再実行時は nupkg 内の ID とバージョン（`Immutive.Immutability` の `1.0.0-alpha.N` または `1.0.0-beta.N`）を検査し、完全一致のバージョン指定で復元する。復元した nupkg と入力ファイルの全バイトを比較する。

`$RUNNER_TEMP/immutability-editor/` に、VS Code と拡張の版（`version.txt`、`extensions.txt`）、VS Code の配布アーカイブと同梱されている場合は Language Server DLL の SHA-256（`host.sha256`）、入力・復元後の nupkg の SHA-256（`build-1.txt`、`build-1000.txt`）、各編集の結果と時間（`1.json`、`1000.json`）を記録する。

画面も検査する場合は `scrot` を用意し、実行時に `IMM_EDITOR_CAPTURE=1` を指定する。1型の条件で Problems パネルを開き、上表の4状態を同じ出力先の `visual/` に PNG 形式で保存する。画面の確認は手動で行う。
