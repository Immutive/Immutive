# 開発候補の検証記録

[English](candidate-quality.md) · [配布手順](../docs/distribution.ja.md) · [Invariants](quality/README.ja.md) · [Actions](https://github.com/Immutive/StructuralView/actions/workflows/candidate.yml)

成功した実行のコミットと試行番号を照合し、同じ実行から 検証記録 `candidate-quality-<sha>` と元のパッケージ一式 `unpublished-candidate-<sha>`を別々に展開します。`index.html` でパッケージ名と版を選ぶと、容量、直接依存の指定、対象、検査範囲、個別・一式の SHA-256 と実行先を HTML と JSON で確認できます。依存の指定値と実際の復元版は区別してください。

7ファイルを一度に作成する未公開候補について、Linux の利用例、Windows のデスクトップ、サイトの検証結果を6件の記録で共有します。Invariants も一式の照合に含みます。[Invariants の独自計測](quality/README.ja.md)はその計測対象に限ります。同じ版でも別ビルドの結果は流用できません。

## 再照合

検査したコミットで、`feed/` に元の nupkg 7個だけを、`reports/` に検証記録を置きます。一式のハッシュとコミットは pack ジョブのサマリー、実行 ID と試行番号は Actions から取得します。3種類の検証ジョブが成功したことを確認してから `success` を指定します。次のコマンドは記録を再生成して全ファイルの内容を照合します。実行元の認証、テストの再実行、公開可否の判定は行いません。

```sh
python3 eng/release_quality.py verify feed reports \
  --sha256 "$DIGEST" --commit "$COMMIT" --result success --run "$RUN" --attempt "$ATTEMPT"
```

個別のテスト数、行・分岐カバレッジ、性能上限、公開版の検証は対象外です。再照合が必要な場合は、成果物の保持期限までに原本を保存してください。再ビルドした正式版に開発候補の結果を転用しないでください。
