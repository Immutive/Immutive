# 開発候補の品質台帳 / Candidate quality reports

[組織の品質方針と展開計画](https://github.com/Immutive/.github/issues/8) の E0・E4・E6 に関する試行。既存8パッケージと Immutability の開発候補を扱う。製品ごとの既存検査、公開済みレポート、配布承認の条件は維持する。

## 再現 / Reproduce

リポジトリのルートで実行する。既に同じコミットの9個の nupkg があれば最初の pack は省略できる。比較対象には元のファイルを使う。再パックするとバイト列が変わる場合がある。

Run from the repository root. Use a new directory. Skip the integration build when checking an existing local feed. Keep the exact original bytes to repeat a hash comparison.

```sh
work=$(mktemp -d)
python3 eng/integrate.py --feed "$work/feed"
python3 assurance/report.py build --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 assurance/report.py verify --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 -m unittest discover -s assurance -v
```

Open `quality/index.html` or `quality/index.json`. Each package has `<ID>/<version>/candidate/<commit>/index.html` and `report.json`. No upload or promotion. Tests use synthetic archives.

## 記録の読み方

- [配布単位](../eng/products.json) と [製品別の検査](../eng/route.py) に従い、製品ごとの版、ファイル集合、nuspec の ID・版・リポジトリ・コミット・内部依存、DLL の存在と先頭バイトを照合する。ライセンス表記、同梱 DLL、依存、バイト数、SHA-256 を記録する。DLL の存在だけで実行可能性や互換性は保証しない。
- [評価範囲](profiles.json) はパッケージごとの参照先、契約、未確認事項の順。テストや実機向けのサンプルの所在を示す。実行証拠を取り込んでいない契約、カバレッジ、性能、互換性、導入負担は `unverified`。同梱生成器・Analyzer の個別評価、UI 操作・実機試験、性能推移の自動集約は残る。配布前のため公開後の署名検査は `not-applicable`。
- [過去の記録](history.json) は別ビルドとして出所を固定。ValueCollections 1.0.2 の SHA-256 は GitHub Release 添付物を指す。NuGet.org の署名済みアーカイブには転用しない。Invariants と Immutability は候補の記録。同じ版番号でも新たなビルドの検査実績には加算しない。
- `verify` は指定されたフィードと同一コミットの定義から全ファイルを再生成し、欠落、追加、バイト単位の差異を検出する。信頼の起点はレビュー済みの定義と元のフィード。履歴のリンク先は外部依存のため都度再取得しない。実際の配布先との照合、署名確認、配布物からの導線の最終確認は公開承認後に実施する。
