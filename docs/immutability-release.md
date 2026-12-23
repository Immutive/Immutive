# Immutive.Immutability の初回配布に向けた確認

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) ・ [診断の使い方](../products/Immutability/README.md) ・ [配布手順](release-route.md)

**現在の検証対象は非公開の `1.0.0-rc.2`。** コレクションと利用者の宣言に対応した候補を `--destination rehearsal` で検査する。初回の `1.0.0-preview.1` はこの変更を含まないため、以前の原本を上書き・公開しない。以下の下書き手順は旧候補の記録。新しいプレビューの採番と配布対象の更新は別途判断する。GitHub Packages、NuGet.org、Pages は対象外。非公開 RC は転用しない。

## 旧候補の原本と下書き

1. [組織の配布方針](https://github.com/Immutive/.github/blob/main/docs/releases.md)を確認する。対象は Linux と Windows の製品検証が成功した main 先端。リモートに同じタグや Release がないことを調べる。
2. [配布手順](release-route.md)に従い、アクセスを管理した環境で統合試験済みのフィードから `--destination github-release --check-main` で1製品を取り出す。原本を公開 Actions 成果物にしない。
3. 下書きはタグ案 `immutability/v1.0.0-preview.1`、対象は完全なコミット SHA、`draft=true`、`prerelease=true`。Latest にしない。日英で対象・試し方・制約・検査範囲を示し、同じコミットの README を参照する。
4. `release.json`、`Immutive.Immutability.1.0.0-preview.1.nupkg`、`Immutive.Immutability.json` を添付する。添付前後に下書きを照合し、再取得した全ファイルの SHA-256、空のキャッシュでの復元と診断を確認する。原本の再作成や添付の上書きは行わない。
5. 公開の承認が得られた場合に限り、対象 SHA、タグ案と添付物を再照合し、タグを作成して同じ下書きをプレリリースとして公開する。外部から再取得・復元した検証結果を #16 に記録する。プレビューの品質 JSON は候補の検査記録で、公開済み版の品質報告や IDE 対応の証明には使わない。

## 初回候補の検査

| 観点 | 確認の基準 |
|---|---|
| 検査対象 | `[Immutable]` のインスタンス状態を検査。可変は IMM001、未確認は IMM002、可変を優先。`[AssumeImmutable]` は利用者が引き受ける前提。全型引数・配列・既知の可変型の検査は残す。論理値の不変性の証明、所有権、任意の getter、スレッド安全性は対象外 |
| ホスト | Linux と Windows のコマンドラインで SDK 10.0.405 と 11.0.101 を個別に検査。C# 14 を使う。実 IDE と古いホストの対応は推定しない |
| 検出 | 既存の36型に加え、コレクション、外部型、前提の適用範囲、循環、深さと型数の境界を検査。各 SDK で単独導入と ValueCollections 同時導入の SARIF を照合し、見逃し・誤検出・規則違い・重複・診断位置の相違を許さない。検査例以外の検出率は未評価 |
| 原本 | 原本から選んだ nupkg を空のキャッシュに復元。ID、版、コミット、SHA-256、同梱ファイル、依存、診断結果を照合。Windows の独立ビルドと配布候補を区別する |
| ビルド負荷 | SDK 10.0.405 の Linux で40型、手書き属性を対照に順序を交替。再ビルド、無変更、対象編集、無関係な編集を各4組測定する。生成量、DLL と IL、時間と最大 RSS を比較。結果の不一致や欠測は調査し、ばらつきから一律の上限を推定しない |

[配布手順](release-route.md)で作った候補の `quality/Immutive.Immutability.json` 内の `package_diagnostics` を確認する。元の `release.json` のハッシュを照合してから、製品ディレクトリで追加計測する。計測結果の保存先は原本の外に置く。

```sh
python3 -B eng/measure_build.py "$review/packages/Immutive.Immutability.1.0.0-rc.2.nupkg" > build.json
```

最大 RSS は Linux 上の個々のプロセスの最大常駐メモリ。プロセス群の合計や .NET の割当量には換算しない。
