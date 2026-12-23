# Invariants quality reports / Invariants の品質報告

[Development version](https://immutive.github.io/Immutive/StructuralView/next/invariants/#quality) · [開発版](https://immutive.github.io/Immutive/StructuralView/next/ja/invariants/#quality) · [Distribution](../../docs/distribution.md) · [配布手順](../../docs/distribution.ja.md)

Select the exact version on the site. The report measures the package before signing. A development build never supplies evidence for a release. Versioned Pages checks the release digest and NuGet signature, owner and contents before rendering a release record. Release approval remains separate.

対象の版を選んでください。報告書の SHA-256 は署名前の検査パッケージの値です。開発版の結果で公開版を保証しません。正式版のページは GitHub の添付物、NuGet の署名、所有者と署名以外の内容を照合後に生成します。公開には別途承認が必要です。

## Repeat / 再現

From a clean checkout with Python 3.10+, the SDK in global.json and the .NET 10 SDK, run these commands. On a PR use the checked-out merge commit. The isolated coverage run restores coverlet.console 6.0.4 from nuget.org. A successful PR retains the input, samples, package, reports and static site in `artifacts/quality/invariants` for seven days.

クリーンな対象コミットで Python 3.10 以上、global.json の SDK と .NET 10 SDK を使います。PR は検証したマージ候補を使います。カバレッジ収集時に coverlet.console 6.0.4 を別フォルダーへ復元します。PR の成果物は7日間保存されます。

For next, follow the report’s CI link to the `invariants-quality-next` artifact in Versioned Pages. The original package stays available for seven days. After that, only the static evidence remains. The release record includes all 24 pairs, whose summaries are rechecked before publication.

開発版の元ファイルは報告書から Versioned Pages の実行に移動し、`invariants-quality-next` を取得してください。保持期間は7日です。その後はページの記録のみ残ります。配布版の記録には全24対の測定値も保存し、公開前に集計を再検査します。

```sh
python3 -m unittest discover -s eng/quality -v
python3 eng/dev.py check invariants-quality
```

For release packaging, use the tag checkout and add `--feed DIR` to the second command. DIR must contain the verified nupkg with the exact tag version. The workflow attaches `Immutive.Invariants.VERSION.quality.json` with the report, comparison, run and reproduction guide. Record both checksum lines in the release notes. The NuGet preflight rebuilds the record from the tagged policy, history and original package and rejects any mismatch.

配布時はタグのソースで2行目に `--feed DIR` を指定し、検証済みの実パッケージをそのまま使います。下書きに追加する JSON には実行先、報告、比較、再現手順を記録します。リリースノートに2種類のハッシュを残します。NuGet への送信前に、タグの条件と履歴、元のパッケージから記録を再生成して相違を検出します。

To verify a downloaded report, save the files from its directory, including `source.json`, and set VERSION and SHA independently from the run or tag. Use the exact GitHub package, never a new pack or the signed NuGet file. No measurements are rerun.

照合だけを行う場合は、ページの同じディレクトリから `quality.json`、`quality.md`、`source.json` を保存し、元の GitHub パッケージを同じ場所に置きます。VERSION と SHA は独立に確認した実行またはタグの値、ROOT はチェックアウトしたソースの場所です。

```sh
python3 "$ROOT/eng/quality/report.py" verify source.json "Immutive.Invariants.$VERSION.nupkg" . \
  --id Immutive.Invariants --version "$VERSION" --commit "$SHA"
```

## Scope / 対象

- Standalone contracts run on .NET 10 and 11. Coverage counts only the matching runtime DLL per target. It excludes the analyzer, generator and emitted code. Do not add the two percentages together.
- The .NET 10 Release comparison uses 40 models with three integer properties and one rule. Both programs check the same valid, boundary and rejected cases. The control excludes the analyzer. IL is part of the consumer DLL. Generated factory files come from a separate build.
- Each build mode has six pairs with alternating order. Compare the median ratio per pair, excluding restore, edits, file emission and execution checks. Incremental cases keep files unchanged, rename a property on one model or change an unrelated enum. Absolute times and paired ratios measure this fixture, with no theoretical time guarantee. See `timing.json` for the samples.

ランタイム DLL の行・分岐は単独利用テストの対象別に確認します。生成器・Analyzer・生成先の実行範囲は含みません。異なる対象の割合は合算しません。.NET 10 Release で整数3項目と1制約の40型を使い、アナライザーなしの手書き対照と生成版で正常・境界・拒否の結果を確認します。IL は利用側 DLL の内数です。生成ファイルを別ビルドで保存します。

再ビルド、無変更、1型のプロパティ名変更、無関係な列挙値の編集を各6対、交互順で測ります。復元、ファイル変更、生成物の保存、検証実行の時間を除きます。各対の生成版時間を手書き版時間で割った値の中央値を使います。理論上の最短時間を表す値ではありません。

## History / 履歴

For PRs changing Invariants, the fixture or the quality workflow, CI checks that the base history is a prefix of the new history. Review and commit the new site/history.json to eng/quality/history.json to accept a run. For a correction, append a new entry with `supersedes` pointing to the prior run URL and a nonempty `reason`. Keep the version and profile unchanged. For a changed fixture, change the profile. Do not replace existing entries.

[履歴](history.json)の初期記録は [#276 の3回目](https://github.com/Immutive/StructuralView/actions/runs/50813756543/attempts/3) と [#277](https://github.com/Immutive/StructuralView/actions/runs/50818103070) の検証済みの開発候補です。以後は成果物の site/history.json の追記分をレビューし、採用した場合にだけコミットします。訂正は元の実行 URL を `supersedes`、理由を `reason` に指定して同じ版と条件で追記します。比較条件が変われば profile を更新します。

[比較条件](policy.json)は同じ OS、CPU アーキテクチャ、SDK、対象と profile の直近の採用記録を使います。比較基準がなければ no-baseline。生成量、利用側 DLL・IL の増加、再ビルド・各増分ビルドの時間比の15%超の増加を review として再測定します。初期履歴にない増分ビルドの3条件は初回に no-baseline と表示されます。15% は調査を始める暫定値です。実測時間だけでリリースを止めません。欠測・配布物の不一致は検査失敗になります。

An increase in generated, DLL or IL bytes or a rise of more than 15% in a paired rebuild or incremental ratio requests review against the latest matching profile and environment. This provisional threshold triggers a new measurement. Missing required measurements or package mismatches fail validation.
