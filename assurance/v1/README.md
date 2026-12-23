# 旧共通品質報告 v1 の移管候補

このディレクトリは [集約計画](../../docs/organization-consolidation.md) の並行検証用。現在の製品側の採用先や公開判定は変更しない。

原典は [Immutive/.github の品質実装 a8161f2](https://github.com/Immutive/.github/tree/a8161f2d26b0a1a5a3b1d6e2ab8e0e3431b27385/quality)。4ファイルは原典と採用済み2組の内容が一致し、origin.json のハッシュに一致することを確認した。現行の `assurance/report.py` は9パッケージの候補インベントリ、v1は2パッケージの実行証拠・比較・訂正履歴を検証する。片方をもう片方の代替と扱わない。

```sh
python3 -B -m unittest discover -s assurance/v1
```

次の変更で実製品の呼び出しを共通実装へ切り替える。既存のコマンド・報告形式・実パッケージ検証・必須の負例を確認してから旧コピーを除去する。版別公開とE0〜E7の未完了条件は別途維持する。
