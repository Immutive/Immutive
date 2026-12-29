# 契約変更の影響を C# で再現する

[仕様差分と回帰テストの自動生成](diff/README.md) ・ [5製品の追試・診断の採否](followup/README.md) ・ [初回の調査報告書](REPORT.md) ・ [再現手順と実測ファイル](README.ja.md) ・ [契約解析 #54](https://github.com/Immutive/Immutive/issues/54) ・ [開発工程 #13](https://github.com/Immutive/Immutive/issues/13) ・ [訂正先 #253](https://github.com/Immutive/Immutive/issues/253)

2026年12月29日、[Immutive 993fc1a](https://github.com/Immutive/Immutive/commit/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14) で実施した Proof-Driven Development の調査を `spike/54-pdd` に保管した。報告書の main や Issue に関する記述は調査時点のもの。後続の [Purity 更新 #400](https://github.com/Immutive/Immutive/pull/400) は測定対象外。実験で試した規則の変更は製品に適用していない。

## 何を確認したか

- **受否が同じでも、訂正先は変わる。** [設定エディタの実験](paths/Probe.cs) では12,288組の受否が一致したが、割当合計の範囲違反が6,240組で消えた。33＋32枠の編集では訂正先が2か所から0か所に減り、保存の呼び出しも変わった。[原本の保持・修正と既存検査の結果](paths/out.txt)。
- **仕様と実装が同じように誤る場合がある。** [Pulse](pulse/experiment.ja.md) と [Dafny](dafny/README.ja.md) の検証が通っても、上限ちょうどを許す独立例と矛盾した。検証用と Release 用の分岐差は Kit の trust が検出した。
- **一律適用の費用対効果は未確認。** [6変更の比較](evidence/maintenance.json) では境界テストへの追加検出は0件、追加解析は計4.29秒。今後は別業務でも訂正先を説明できるか、既存の検査より調査時間や手戻りを減らせるかを評価する。

## どこから再開するか

このディレクトリで `python3 summary.py` を実行すると保存済みの測定を集計できる。追試ではこのブランチを実験コードの置き場として使い、検査対象の製品は [再現手順](README.ja.md) に従って別に 993fc1a をチェックアウトする。新しい版での結果は対象コミットを明記し、元の測定と分ける。
