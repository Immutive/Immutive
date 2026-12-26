# 親文書に古い IMM001 が残る条件と回復操作

[#73](https://github.com/Immutive/Immutive/issues/73) の[前回の観測](documents.ja.md)を C# 拡張の別の版でも検査した。**子を修正するときは、その文書を前面にする。** 修正後に親だけに警告が残った場合は、未編集の親タブをいったん閉じて開き直すと解消した。最終確認では変更を保存し、プロジェクト全体をビルドして警告を調べる。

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

両方の拡張で同じ現象を再現し、パッケージを替えても合否は同じだった。診断を要求する文書の選び方を次に調べる。今回、解析器が親の古い診断を再生成した証拠は得られなかった。VS Code 本体や言語サーバーのどの処理に原因があるかは未確定。別の IDE、通常の手入力、負荷の異なる環境での結果は不明。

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
