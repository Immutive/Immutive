# Immutive.Immutability の初回プレリリース

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) ・ [診断の使い方](../products/Immutability/README.ja.md) ・ [共通の配布手順](release-route.md)

**初回の一般試用候補は `1.0.0-alpha.1`。現在はタグ作成・公開前。** [日英のリリースノート](../releases/immutability/v1.0.0-alpha.1.md)と同じ版のパッケージを検証する。既存の `1.0.0-preview.1` の下書きと旧原本はそのまま保持する。GitHub Packages と NuGet.org には送信しない。

## アルファ版の準備と公開

1. **公開前**　[タグを作らない予行](release-route.md#公開せずに試す)を行う。空のキャッシュから候補を復元し、日英の README の例で `OptedIn.Items` が IMM001、`View.Items` が IMM002 になることを確認する。両方を `ImmutableArray<int>` に直すと警告が消える。ネストした型では `Run.Peaks<T>.Samples` から要素型の配列を特定できることを確認する。予行物は配布しない。
2. **公開時**　[共通手順](release-route.md)に従い、main 先端、製品の版、既存タグ、Release と下書きを再確認する。現在の main 先端への `immutability/v1.0.0-alpha.1` の push がこの版の公開承認になる。CI は同じ配布物を Linux と Windows で検査し、下書きに添付した `release.json`、`Immutive.Immutability.1.0.0-alpha.1.nupkg`、`Immutive.Immutability.json` の3点を再取得・照合してプレリリースとして公開する。
3. **公開後**　公開元から再取得した3点を照合し、利用側での復元と診断の再現、[Pages](pages-route.ja.md) の日英の版別表示を確認する。[#16](https://github.com/Immutive/Immutive/issues/16) に候補の試験と公開後の結果を分けて記録する。初回安定版の保証範囲と互換性基準は別途判断する。

## アルファ版の検査

| 観点 | 確認の基準 |
|---|---|
| 検査対象 | `[Immutable]` のインスタンス状態を検査。可変は IMM001、未確認は IMM002、可変を優先。`[AssumeImmutable]` は利用者が引き受ける前提。全型引数・配列・既知の可変型の検査は残す。論理値の不変性の証明、所有権、任意の getter、スレッド安全性は対象外 |
| ホスト | Linux と Windows のコマンドラインで SDK 10.0.405 と 11.0.101 を個別に検査。C# 14 を使う。実 IDE と古いホストの対応は推定しない |
| 検出 | Roslyn の契約テストでコレクション、外部型、前提の適用範囲、循環、探索の境界を検査。各 SDK で単独導入と ValueCollections 同時導入の SARIF を照合する。双方で規則、行、見逃し、誤検出、重複を確認し、単独導入では識別子の範囲と全警告の経路・理由も照合する。検査例以外の検出率は未評価 |
| 原本 | 配布する nupkg を空のキャッシュに復元。ID、版、コミット、SHA-256、同梱ファイル、依存、診断結果を照合。Windows の独立ビルドと配布候補を区別する |
| ビルド負荷 | SDK 10.0.405 の Linux で40型、手書き属性を対照に順序を交替。再ビルド、無変更、対象編集、無関係な編集を各4組測定する。生成量、DLL と IL、時間と最大 RSS を比較。結果の不一致や欠測は調査し、ばらつきから一律の上限を推定しない |

公開後の追加計測では、Release から再取得した3点を同じディレクトリに置き、絶対パスを `assets` に設定する。CI の記録で `release.json` の SHA-256 を確認してから、そこに記録された品質 JSON と nupkg の SHA-256 を照合し、`Immutive.Immutability.json` の `package_diagnostics` を確認する。製品ディレクトリで次を実行し、計測結果は原本の外に保存する。

```sh
python3 -B eng/measure_build.py "$assets/Immutive.Immutability.1.0.0-alpha.1.nupkg" > build.json
```

最大 RSS は Linux 上の個々のプロセスの最大常駐メモリ。プロセス群の合計や .NET の割当量には換算しない。

## 旧下書きの記録（1.0.0-preview.1）

以下は旧命名の個別例外として準備した当時の手順。アルファ版には適用しない。`preview.1` を先に公開すると、同じ基底版の alpha と beta は版の逆行として拒否される。また、Immutability のタグが既にある場合は旧例外を使えない。

1. [初回版のリリースノート](../releases/immutability/v1.0.0-preview.1.md)を PR でレビューする。日英で対象、試し方、制約、検査範囲を示し、同じコミットの各言語の README にリンクする。
2. タグの CI で Linux と Windows の製品検査、混合版試験、配布ファイルの診断を行う。配布するファイルはタグのコミットから一度だけ作成する。
3. 同じ版名の[旧候補 af07c56](https://github.com/Immutive/Immutive/commit/af07c56def877e44759dd5e735b65621c6f892f462f96b721dcfb9e46d64ce7d) はコレクションと利用者の宣言に未対応。旧本文と検査記録は保存し、旧原本と以前のハッシュを流用しない。既存の下書きは記録した ID、旧対象、タグ名などが一致し、未公開かつ添付なしの場合に限り今回の対象と本文に移行する。想定外の状態では停止する。
4. CI が `release.json`、`Immutive.Immutability.1.0.0-preview.1.nupkg`、`Immutive.Immutability.json` を下書きに添付し、再取得して照合する。一致した下書きをプレリリースとして自動公開し、公開後も再取得する。安定版の Latest にはしない。
5. 成功後、[Pages](pages-route.ja.md) にプレビューの版別ドキュメントが追加される。外部から再取得・復元した結果を #16 に記録する。品質 JSON は候補の検査記録であり、公開元からの復元実績や実 IDE の対応状況は別に確認する。

旧候補の検査基準は Roslyn の契約120型、各 SDK で単独導入131例と ValueCollections 同時導入200例。[当時の検査記録](https://github.com/Immutive/Immutive/issues/16)は旧版の結果として保持する。
