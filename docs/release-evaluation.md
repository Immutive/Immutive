# 公開方式と GitHub Packages の容量評価

[移管前の評価記録](https://github.com/Immutive/.github/blob/598f8925520b1ab4b8652cfa4cc03a8edffb79e9/docs/release-evaluation.md)を保存したもの。金額、容量、パッケージ数と運用条件は当時の値。現行の配布可否には[製品別の公開手順](release-route.md)と最新の契約条件を使う。

2026-12-22。通常の候補検証は期限付き Actions 成果物を隔離したローカルフィードで復元する。複数の利用アプリからリモート復元を試す場合に限り、非公開の GitHub Packages を選べる。NuGet.org への公開は別途承認する。今回、レジストリへの送信は実施していない。

## 容量の実測

GitHub Actions の候補 ZIP の SHA-256 を API の digest と照合し、内包する nupkg のサイズを合計した。各 nuspec の repository commit は当該候補のコミットと一致した。ZIP 自体の圧縮後サイズ、サンプルアプリ、品質報告は除いた。

| 候補 | nupkg のサイズ（バイト） |
|---|---:|
| [StructuralView 6個](https://github.com/Immutive/StructuralView/actions/runs/50911890937/artifacts/17486450132) | 1,078,037 |
| 同じ成果物の Invariants | 48,991 |
| [ValueCollections 1個](https://github.com/Immutive/ValueCollections/actions/runs/50920000179/artifacts/17489661440) | 349,599 |
| 合計 | 1,476,627 |

成果物の有効期限は順に 2027-01-04、2026-12-28（UTC）。ZIP の SHA-256 は順に `23cf326f231035c169cb9785876e6588715737bcd22f6d5c28e07da1e1be35f0`、`2ab071634c0ba19ce09c49037afdddfe532fc732a6926bc7a6c9443100b871ea`。候補には公開済みと同じ版番号の別ビルドもある。サイズの参考にのみ使用し、配布や既存版の差し替えには使わない。

## 80 件のマージ済み PR による再計算

以前の調査と同じ固定標本を使い、各 PR で直接変更した配布対象を現構成に当てはめた。1 PR ごとに、該当する全グループで各 1 回採番し、各グループの全パッケージを配布すると仮定した。容量は上記のサイズを各回に適用した推定。実際の公開回数、請求額、CI 実行時間は測っていない。

| 採番方式 | 採番回数 | nupkg 数 | うち直接変更なし | 異なる採番単位間の検査対象数 | 全件保存時のバイト数 |
|---|---:|---:|---:|---:|---:|
| リポジトリごと | 33 | 153 | 73 | 0 | 27,085,347 |
| 製品ごと | 40 | 135 | 55 | 20 | 25,419,418 |
| パッケージごと | 80 | 80 | 0 | 100 | 15,397,352 |

製品別ではリポジトリ別に比べ 18 個、約 1.67 MB 減る。独立した利用者がいる Invariants の更新を分離できる一方で、Validation との組み合わせ検査を要する。直接変更のないものにも依存更新で再配布が必要な場合がある。検査対象数は各 PR で片端以上を配布するグループ間の直接依存の数。グループ内の互換性検証も必要となる。

再計算用の入力を以下に示す。GitHub の `repos/Immutive/{repo}/pulls/{number}/files` の変更パスを取得し、src のプロジェクトと同梱の生成器・Analyzer は配布先、Desktop は Wpf と WinForms、共通のリンクソースは全コンパイル先、共通ビルド設定とライセンスは当該リポジトリ全体に割り当てた。ValueCollections は標本のうち同梱ドキュメント等の追加 11 件（51、63、71、74、76、78、84、95、99、100、102）も別途確認した。これも単独配布と見なせば各方式で 11 個、3,845,589 バイトずつ増加する。

```python
# C=Core I=Invariants V=Validation E=Editing B=Blazor W=Wpf F=WinForms X=ValueCollections
size = dict(zip("CIVEBWFX", [697994, 48991, 35306, 82546, 123003, 69538, 69650, 349599]))
# StructuralView の対象 PR 番号と直接変更した配布先
changes = {
    227:"BWF", 228:"VEWF", 229:"VE", 230:"CVE", 231:"VE", 233:"CVEBWF",
    237:"CVEBWF", 238:"BWF", 245:"CEBWF", 247:"E", 254:"CIVE", 262:"CIVEBWF",
    263:"EBWF", 264:"WF", 265:"CIV", 266:"IV", 267:"CIV", 268:"CIV", 280:"I", 281:"CIV",
}
# 残り 176 180 235 241 243 244 251 253 257 258 259 260 261 276 277 279 282 283 284 285
vc = [27, 30, 32, 52, 56, 62, 65, 67, 69, 73, 75, 80, 81]
# 残り 41 51 63 64 66 71 74 76 77 78 84 85 86 87 88 89 90 91 92 93 95 96 98 99 100 101 102
for mode in ("CIVEBWF X", "CVEBWF I X", "C I V E B W F X"):
    versions = files = extra = checks = storage = 0
    for direct in [*changes.values(), *("X" for _ in vc)]:
        groups = [set(g) for g in mode.split() if set(g).intersection(direct)]
        shipped = set.union(*groups)
        versions += len(groups)
        files += len(shipped)
        extra += len(shipped.difference(direct))
        checks += sum(1 for pair in "VC VI EC EV BE WE FE".split()
                      if shipped.intersection(pair) and not any(set(pair) <= g for g in groups))
        storage += sum(size[k] for k in shipped)
    print(mode, versions, files, extra, checks, storage)
```

## GitHub Packages を利用する条件

- [GitHub Packages billing](https://docs.github.com/en/billing/concepts/product-billing/github-packages) の原文は “GitHub Packages usage is free for public packages.” 非公開分の GitHub Free for organizations の枠はストレージ 500 MB（Actions 成果物と共有）、転送 1 GB/月。Team は 2 GB と 10 GB/月。ストレージは時間単位で積算し、Actions で GITHUB_TOKEN を使用した取得は転送量の対象外。Immutive の契約、既存使用量、予算は未確認。
- [NuGet registry](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry) の原文は “When you first publish a package, the default visibility is private.” 公開リポジトリでもパッケージごとに公開範囲を確認する。1 個あたり 2.147 GB 未満。公開パッケージの復元にも認証が必要。Actions は対象リポジトリの GITHUB_TOKEN を使い、別リポジトリには必要な読み取り権限を設定する。開発端末では [PAT classic の read:packages](https://docs.github.com/en/packages/learn-github-packages/about-permissions-for-github-packages) が必要。資格情報をコミットしない。
- 実測値と同じサイズなら、8 個を 10 世代残して約 14.77 MB、全件を手元で月 100 回取得して約 147.66 MB（10 進単位）。既存の使用量や他のパッケージは含まない。初回は残枠と予算を確認し、対象製品の明示的に選んだ候補だけを登録する。[直近10世代のRCを保持](release-route.md)し、既存版の上書き・公開範囲変更は行わない。残枠不足や未確認時はローカルで検証を継続する。
- 認証付きフィードでの復元はキャッシュを隔離し、Immutive の候補が別フィードから解決されていないか、版・ハッシュを照合する。RC と正式版で版番号が変わる場合は正式版を改めて検証し、最終確認した同一 nupkg を承認後に送る。
