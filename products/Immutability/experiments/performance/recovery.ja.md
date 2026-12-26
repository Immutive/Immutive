# 親文書に古い IMM001 が残る条件と回復操作

[#73](https://github.com/Immutive/Immutive/issues/73) の[前回の観測](documents.ja.md)を C# 拡張の別の版でも検査した。**子を修正するときは、その文書を前面にする。** 修正後に親だけに警告が残った場合は、未編集の親タブをいったん閉じて開き直すと解消した。変更を保存する場合は、[子だけを保存したときの結果](#保存と編集-api-の違い)も参照。最終確認では変更を保存し、プロジェクト全体をビルドして警告を調べる。

## 実験

[保存ビルド](../hosts/vscode/build.py)で次の2型を含む計1,000型の期待値を検査した。子と同じファイルに無関係な49型、別のファイルに949型がある。[VS Code 拡張ホスト](../hosts/vscode/test.js)では、自動保存を止めたまま子だけを編集した。

**Models.cs**

```csharp
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
[Immutable] sealed record Sample(ImmutableArray<int> Values);
```

**Owner.cs**

```csharp
using Immutive.Immutability;
[Immutable] sealed record Owner(Sample Child);
```

1. 親を開かず、`Sample.Values` を `int[]`、`IReadOnlyList<int>`、`ImmutableArray<int>` の順に4周切り替える。保存ビルドでは順に親子とも IMM001、IMM002、警告なし。子の通知は ID、重大度、範囲、全文まで一致した。親の通知は各編集から最低2秒間観測しても届かず、解消したかは判定できない。
2. `Sample.Values` をもう一度 `int[]` にし、別ペインで親を開く。親の `Owner.Child.Values` を原因とする IMM001 が出たことを確認する。
3. 子を選んでから、または親を選んだまま、同じ `editor.edit` で `Sample.Values` を `ImmutableArray<int>` に戻す。15秒以内に両文書の更新通知を受け、警告・エラーなしが500 ms 続くことを要求する。
4. 子だけで警告が消え、親に以前と同じ IMM001 が残る場合は、子を選択、親を選択、未編集の親だけを閉じて開き直す順に試す。各操作から5.5秒観測し、親の更新通知があって警告なしが最後まで500 ms 以上続いた時点で、次の操作を省く。**回復しても手順3の失敗は維持する。**

## 比較結果

| C# 拡張 | パッケージ | 子が前面・親警告の消失 ms | 親が前面・15秒後 | 親タブを開き直して消失 ms |
|---|---|---:|---|---:|
| 11.10.7 | 公開版 | 1,626.06 | IMM001 残存 | 347.15 |
| 11.10.7 | 変更版 | 1,670.07 | IMM001 残存 | 616.20 |
| 11.17.17 | 公開版 | 1,368.35 | IMM001 残存 | 345.69 |
| 11.17.17 | 変更版 | 1,610.41 | IMM001 残存 | 420.10 |

各条件1回。時間は操作から診断 API で一致した状態の始まりまでの観測値で、約15 ms 間隔で確認した。再表示の計時はタブを閉じる直前から、通知数（`reopenEvents`）は文書を開いた後の `showTextDocument` の直前から。画面描画や再解析だけの時間は測っていない。子が前面のときは手順3で合格してその時点で観測を終了した。子が背面のときはすべて手順3で失敗した。失敗時には子を選び直しても親に戻っても、親の更新通知はなく古い警告が残った。

[8試行の観測値](recovery.csv)では、最後の修正から合格または15秒の期限までの `textDocument/diagnostic` 要求はどの条件でも18件。子が前面なら子と親に9件ずつ、親が前面なら18件すべてが子に向いていた。後者で親への診断要求を再び観測したのは、親タブの再表示時だった（4試行で各12件）。件数は複数の診断カテゴリを含み、解析器の実行回数とは異なる。

両方の拡張で同じ現象を再現し、パッケージを替えても合否は同じだった。今回、解析器が親の古い診断を再生成した証拠は得られなかった。VS Code 本体や言語サーバーのどの処理に原因があるかは未確定。別の IDE、通常の手入力、負荷の異なる環境での結果は不明。

11.17.17 と公開版で記録した、背面での修正と親の再表示のログを抜粋した。間の2回のフォーカス移動では、いずれも親の更新通知は0件だった。

```text
Stale after repair {"type":"ImmutableArray<int>","expected":[],"actual":[],"events":2,"parent":[{"id":"IMM001","message":"Owner contains mutable state at Owner.Child.Values (array int[])","span":[2,27,2,32],"severity":1}],"parentEvents":0}
Recovery {"step":"reopen-parent","events":2,"parent":[],"clearedAfterMs":345.69}
```

## 手動での追試

Linux x64、VS Code 1.151.1、.NET Install Tool 3.2.0、SDK 10.0.405、.NET 10.0.16、C# 13、Xvfb。既定の `openFiles`。公開版は 1.0.0、変更版は同じ版番号のローカル用 `5feebf8` で、[前回の SHA-256](dependent.ja.md) に照合した。公式 C# 拡張 11.10.7 と 11.17.17（プレリリース）を使用した。

| C# 拡張 | 言語サーバー | Linux x64 VSIX の SHA-256 |
|---|---|---|
| 11.10.7 | 5.14.0-1.26561.8 | `64aefac89df3ac69a12916266022d797aa6851adc1d4d02761e9b38ee29bb8df` |
| 11.17.17 | 5.15.0-1.26615.14 | `d7c940d350b9351b6e67c4664d9b400ac587c5673aaa45186895296c0199f768` |

製品ディレクトリで、`package` に nupkg の絶対パスを設定する。[通常の手順](../hosts/vscode/results.ja.md)で必要なものを用意し、以下を版ごとに実行する。11.10.7 の試験では `IMM_EDITOR_CSHARP_VERSION` を差し替える。背面の再現には拡張 API での修正が必要で、キーボードだけで同じ状態を作れるかは未検証。

```sh
export IMM_EDITOR_CODE_VERSION=1.151.1 IMM_EDITOR_CSHARP_VERSION=11.17.17
export IMM_EDITOR_CLOSED=1 DOTNET_PROCESSOR_COUNT=1
export RUNNER_TEMP="$(mktemp -d)"
IMM_EDITOR_BACKGROUND_REPAIR=0 bash experiments/hosts/vscode/run.sh "$package"
export RUNNER_TEMP="$(mktemp -d)"
IMM_EDITOR_BACKGROUND_REPAIR=1 bash experiments/hosts/vscode/run.sh "$package"
```

[実行スクリプト](../hosts/vscode/run.sh)は1型の検査後に1,000型を試す。実測は1,000型だけを対象に、保存した公式 VSIX をローカルに展開し、パッケージ別の空の NuGet キャッシュに復元した。実行ごとに新しいプロファイルを使い、公開版と変更版は CPU 1 と CPU 0 に固定して並行実行した。共有環境で他の開発作業も進行した。拡張 11.17.17 の前面条件は、予備実行時に初期キャッシュ作成の競合が記録されたため、作成後に両版とも再実行した値を掲載した。

- `$RUNNER_TEMP/immutability-editor/editor-1000.log` の `IDE` 行で実際の拡張の版を確認する。前面では `PASS editor` の `repair.parentMs`、背面では `Stale after repair` と `Recovery` の順序、親の診断、`clearedAfterMs` を調べる。背面の期限超過は非ゼロ終了で、成功用 JSON を出力しない。
- `1000/logs/*/window1/exthost/ms-dotnettools.csharp/` で、[前回と同じ方法](documents.ja.md)で最後の `didChange` 以後の診断要求数と文書別の処理件数を数える。合格または15秒の期限までと、その後をログの時刻で分ける。ここでいう再表示はタブ操作で、言語サーバーに必ず `didClose` が届くとは限らない。

## 保存と編集 API の違い

**背面で修正した子を保存すると、親を開き直さずに古い診断が消えた。** 編集 API を変えるだけでは15秒後にも残った。保存はファイルを書き換えるので、変更をまだ保存したくないときは前述の未編集の親タブを開き直す。

[標準コンパイラーの最小例](https://github.com/Immutive/Immutive/issues/73#issuecomment-8085186136)と公開 1.0.0 の両方で、子を背面に置いたまま修正した。表は各条件1回。即時保存は編集開始から、15秒後の保存は保存操作の開始から、親子とも診断なしになるまでを示す。未保存時の失敗は保存で回復しても残した。

| 対象 | 編集 API | 未保存で15秒後の親 | その後に保存 ms | 別試行で即時保存 ms |
|---|---|---|---:|---:|
| 標準・2型 | `TextEditor.edit` | CS0029 | 5,116.58 | 2,354.61 |
| 標準・2型 | `workspace.applyEdit` | CS0029 | 4,531.13 | 2,629.12 |
| 公開版・1,000型 | `TextEditor.edit` | IMM001 | 4,188.11 | 3,929.59 |
| 公開版・1,000型 | `workspace.applyEdit` | IMM001 | 4,266.60 | 3,085.12 |

[試行別の記録](save.csv)では、上表の4条件とも未保存の15秒間に親への通知は0件。`textDocument/diagnostic` に対する文書解決は子18件・親0件だった。背面修正の後に保存した8試行ではすべて `textDocument/didSave` に続いて `workspace/diagnostic/refresh` を1件観測した。後から保存した場合、保存後の15秒間に子と親で各9件を解決した。即時保存では編集開始からの15秒間で子27件・親9件だった。診断 API への反映を観測したもので、原因となる実装や他の IDE での挙動は未確定。

保存せずに30秒待つ別の対照では、4条件すべてで親に元の診断が残った。後半15秒間には親子いずれにも文書別の診断要求がなかった。

比較のため、公開版で子を前面にして同じ操作を行うと、保存前に親子の警告が消えた（`TextEditor.edit` 1,488.30 ms、`workspace.applyEdit` 1,532.25 ms）。この2試行も含め、保存した10件を個別に `dotnet build --no-incremental --no-restore -warnaserror` で再検査し、すべて警告・エラー0件だった。

### 再現条件

上記と同じ Linux、SDK、VS Code、C# 拡張 11.10.7。`files.autoSave=off`。自動保存や既存の設定で結果が変わらないように、新しいプロファイルと試験専用プロジェクトで実施した。CPU 0 と 1 に1プロセスずつ固定して2条件を並行実行した。共有環境の単発の観測で、編集 API の速度の優劣は判断しない。初期の試行は言語サーバーが `dotnet` を見つけられず、診断の前提条件が成立しなかったため除外した。`VSCODE_CLI=1` と SDK への `PATH` を設定し直し、プロジェクトの読み込みと C# 言語サーバーのログにエラーがないことを確認した。

1. 標準の2型は上の最小例のとおりに作る。公開版は [build.py](../hosts/vscode/build.py) の `IMM_EDITOR_CLOSED=1`、1,000型の配置で、`Models.cs` の `Sample.Values` を `int[]` にしたものを使う。どちらも保存ビルドで修正前後の SARIF を照合してから、修正前のファイルで開始する。標準は親に CS0029 が1件、公開版は親子に IMM001 が各1件。修正後はどちらも0件。
2. 子を開いたエディターを `editor` に保持してから隣のペインで親を開き、診断が保存ビルドと ID・重大度・位置・文言まで1.5秒以上一致することを確かめる。前面にする文書を決めて900 ms 後も一致している状態で、拡張ホスト内で次の操作を行う。

```js
const vscode = require('vscode');

async function repair(editor, useWorkspace) {
  const child = editor.document;
  const start = child.getText().indexOf("int[] Values");
  if (start < 0) throw Error("Expected the array declaration");
  const range = new vscode.Range(child.positionAt(start), child.positionAt(start + 5));
  if (useWorkspace) {
    const change = new vscode.WorkspaceEdit();
    change.replace(child.uri, range, "ImmutableArray<int>");
    return vscode.workspace.applyEdit(change);
  }
  return editor.edit(edit => edit.replace(range, "ImmutableArray<int>"));
}
```

3. `await repair(editor, useWorkspace)` が成功し、子だけが未保存であることを確認する。即時保存では直後に `await editor.document.save()`、遅延保存では15秒の観測後に同じ操作を行う。保存しない対照ではさらに15秒待つ。前面文書が変わらず、保存時だけ子のディスク内容が変わることも照合する。
4. `onDidChangeDiagnostics` の通知を編集前から記録し、`languages.getDiagnostics` を約15 ms 間隔で照合する。各区間は15秒。親の通知が1件以上あり、両方の診断なしが区間の終わりまで500 ms 以上続くことを要求する。`cleanMs` はその状態が始まるまでの時間で、残存時と保存前に解消済みの保存区間は空欄。CSV の同じ `trial` の `unsaved` とその直後の `save` または `wait` は同じ試行の前半と後半で、`immediate` は独立した試行。
