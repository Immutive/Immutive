# 製品タグで GitHub Release を公開する

**権限を持つ担当者が現在の main 先端に製品タグを作成して push することが、その製品・版の GitHub Release 公開承認になる。** [リリース CI](../.github/workflows/release-route.yml) が検査から公開、再取得までを行う。PR のマージや main の検査成功だけではパッケージを公開しない。タグを試験用に作らない。

タグを push すると、CI は同じファイルを両 OS で検査するために Actions 成果物として1日間保持する。公開リポジトリの成果物は Release 公開前や後続検査の失敗時にも第三者が取得できる。公開可能なファイルだけを対象にする。

[組織の公開方針](https://github.com/Immutive/.github/blob/main/docs/releases.md) ・ [製品台帳](../eng/products.json) ・ [初回プレビューの確認](immutability-release.md)

## タグを付ける前に

1. 製品の設定にある版と変更理由、互換性、依存下限、検査結果を PR で確認する。初回安定版は製品ごとに保証範囲と以後の比較基準を決める。
2. 同じ PR で `releases/<タグ名>.md` をレビューする。[Immutability 初回版](../releases/immutability/v1.0.0-preview.1.md)のように、`## English` と `## 日本語` の各節で対象者、変更点、移行例、必要な依存版、制約、未確認事項、ガイドと品質記録を示す。CI が `__COMMIT__` を対象コミットの完全な SHA、`__CI_URL__` を今回の実行 URL に置き換える。変更の比較元は同じ製品の直前の安定版とする。
3. マージ後に main 先端の SHA、製品、版、同名のタグ・Release の有無を確認する。公開を決めた製品のタグだけを push する。タグ名は台帳の `tagPrefix` と版を連結する。タグを動かしたり、既存版を再利用したりしない。

| 製品 | タグ | 公開単位と条件 |
|---|---|---|
| StructuralView | `structuralview/vX.Y.Z` | 同じ版の6パッケージ。Invariants の最低依存版も安定版が必要 |
| Invariants | `invariants/vX.Y.Z` | 1パッケージ。Invariants を使う StructuralView も検査する |
| ValueCollections | `valuecollections/vX.Y.Z` | 1パッケージ。旧リポジトリの `v` は履歴用 |
| Immutability | `immutability/v1.0.0-preview.1` | 初回プレリリースの1パッケージに限定。安定版は未決定 |

安定版は 1.0.0 以降で、製品別タグと[移行時の記録](../eng/cutover.json)に残る安定版を上回る版にする。旧 StructuralView 0.4.0、ValueCollections 1.0.1 と 1.0.2 は一覧非表示・非推奨。非表示後も採番履歴に含める。

### 公開せずに試す

クリーンな作業ツリーのルートで次を実行する。製品別に検査した候補は予行専用で、配布に使わない。

```sh
work=$(mktemp -d)
python3 -B eng/integrate.py --feed "$work/feed"
python3 -B eng/mixed_trial.py --feed "$work/feed"
python3 -B eng/release_route.py rehearse --commit "$(git rev-parse HEAD)" --feed "$work/feed"
```

## タグの CI で確認すること

- タグが指すコミットと main 先端、製品、版を照合する。新規タグだけを受け付ける。
- 配布ファイルは統合フィードに一度だけ作る。Source Link、隔離した利用側での復元と実行、[最小依存版と混合版](routing.md)を検査する。Immutability は配布する nupkg で SDK 10.0.405 と 11.0.101 の診断を確認する。製品検査用の独立ビルドや混合版試験用のパッケージを配布しない。
- 指定製品の配布ファイルだけを取り出す。`release.json` に製品、版、タグ、コミット、配布先、各 nupkg と[品質 JSON](../assurance/README.ja.md) の SHA-256 を記録する。公開時に再 pack しない。
- 同じファイルを Linux と Windows で照合し、対象製品の検査をこの実行で行う。Invariants では両 OS で StructuralView も検査する。過去の実行 ID の指定や成功履歴の検索は不要。
- 一時的な下書きに `release.json` と各パッケージの `.nupkg`、`<ID>.json` を添付する。合計は StructuralView が13点、他製品は3点。添付を再取得し、全件が検査済みのファイルと一致したら同じ下書きを自動公開する。手動の ZIP 受け渡しや下書きの公開操作は不要。
- 公開後もタグと添付を再確認する。成功後は [Pages](pages-route.ja.md) が公開版一覧から日英の版別ドキュメントを生成し、検査後に配信する。下書き、パッケージ本体、検証中の品質候補はサイトに載せない。

## 失敗時と他の配布先

検査失敗、証拠の欠測、想定外の下書き、添付の過不足・不一致があれば、追加の送信を止める。実行 URL、タグの参照先、Release の公開状態、添付とハッシュを照合する。既存のタグや原本を削除・上書きしない。公開後の不具合は新しい版で訂正する。Pages だけが失敗した場合は[サイトの復旧手順](pages-route.ja.md)を使う。

- **NuGet.org** は製品・版・検証済みハッシュ・送信先を別途承認する。所有権、既発行版、Trusted Publishing の設定を確認し、GitHub Release の配布ファイルを再取得して照合する。送信後に署名、内容と実アプリの復元を確認するまで導入先として案内しない。
- **非公開 RC** は GitHub Packages の[別経路](https://github.com/Immutive/.github/blob/main/tools/rc_delivery.py)で扱う。採番履歴の安定版を上回る 1.x 以降の `X.Y.Z-rc.N` に限り、対象、権限、容量、直近10世代の保持、依存下限と検査対応を確認する。Invariants の混合版試験は安定版形式に限る。必要な試験が RC に対応するまで配布を保留する。公開タグを使わず、公開版への転用や公開 Actions 成果物での共有をしない。
