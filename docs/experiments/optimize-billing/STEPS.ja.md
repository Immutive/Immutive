# 拒否した読み値を請求書に反映しない

[English](STEPS.md) · [#470](https://github.com/Immutive/Immutive/issues/470) · [元の請求実験 #478](README.ja.md)

[利用コード](Step.cs) は単価の変更と1行・2行の訂正を同じ `StateMachine<Bill, Edit>.Step` に渡す。[入力処理](Input.cs) が拒否したら直前の請求書を返す。単価を変更した場合は明細を共有する。状態の制約は単価が非負で明細が4,096行あること。

## 結果

[実行記録と実パッケージの SHA-256](steps.txt)。StateMachines 単独と、5製品・Optimize を併用した構成の両方で512操作中64件を拒否。合計1,516,624、単価5.1、請求額7,734,782.4。毎回の金額を [#478 の配列による全件集計](Program.cs) と decimal のビットまで照合した。最後に別の配列に手順を再現し、保存していた全513版の全行と単価が変わっていないことを確認した。拒否した64件に加え、隣の行だけが不正な一括訂正と単価が負になる提案でも元と同じオブジェクトを返した。

併用時には ValueCollections で行を保持し、StructuralView で入力の下書きを作り、Invariants で0〜9,999の範囲を確認。Immutability は Reading、Purity は金額の乗算を検査する。Optimize の説明モードは合計の再利用192回、差分288回、再走査32回、バイパス0回。手順全体の純粋性、任意の業務入力、永続化、実行速度はこの検査から判断できない。

隔離コピーの単独版で、不正な隣の行を拒否する箇所を `Decision<Bill>.Accept(bill with { Rows = rows })` に替え、1行目だけ反映する誤りを入れると、`Partial update leaked` で検査が失敗した。

## 再現

Linux x64、.NET SDK 10.0.405、Python 3、Git、tar と依存パッケージの復元環境を使う。[#481 の固定版](https://github.com/Immutive/Immutive/tree/4df04164d85bd814c40b3ea1b7193d40797cac9af387b91788b475610e8170c9/products/StateMachines) で `dotnet pack src/Immutive.StateMachines -c Release` を実行。この調査ブランチの新しい作業ツリーで docs/experiments/optimize-billing に移る。[準備スクリプト](prepare-steps.sh) の2つのコミットがローカルに必要。

```sh
sh prepare-steps.sh /path/to/Immutive.StateMachines.0.1.0-rc.1.nupkg
```

[検査](check-steps.py) は専用の復元先で2つのパッケージ内容と使用 DLL を照合する。Optimize は #478 が指定したソースから再ビルドした。アーカイブのバイト列が過去の計測版と同じとは仮定しない。

[249108d での初回記録](https://github.com/Immutive/Immutive/blob/f39dea3781a8bcab2119fec6455ec2fdf1b3938728e34b15839a432e814b2302/docs/experiments/optimize-billing/steps.txt) と 4df0416 の確認では、同じ候補版名で別々の復元先を使った。
