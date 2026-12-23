# Invariants の品質報告

[English](README.md) · [開発版](https://immutive.github.io/Immutive/Invariants/next/ja/#quality) · [配布手順](../../docs/distribution.ja.md)

パッケージの生成量、ビルド時間、テスト範囲を確認できます。報告書の SHA-256 は検査した署名前のパッケージを識別します。開発版の測定値で公開版を保証することはできません。

## 測定を再現する

モノレポを対象コミットで取得し、ルートの `assurance/v1/` を含めてください。`eng/quality/report.py` はこの共通実装を利用します。v1 の実行 URL は旧 StructuralView の履歴専用です。手元での再現には GitHub Actions の環境変数を設定せず、モノレポの実行に旧リポジトリの URL を割り当てないでください。

`products/StructuralView/` で実行してください。Python 3.10 以上、global.json の SDK と .NET 10 SDK を使います。カバレッジ収集時に coverlet.console 6.0.4 を一時フォルダーへ復元します。

```sh
python3 -m unittest discover -s eng/quality -v
python3 eng/dev.py check invariants-quality
```

実行後に `artifacts/quality/invariants/` の `quality.md` と `timing.json` を開きます。測定対象のパッケージと、実行順を入れ替えた全24組の記録も同じ場所に保存します。

特定の配布候補を測る場合はタグのソースを使い、2行目に `--feed DIR` を追加して検証済みのパッケージを指定します。ローカルの評価記録 `Immutive.Invariants.VERSION.quality.json` は公開承認を意味しません。[配布候補の照合手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md)で原本とハッシュを確認します。

既存の記録を再計測せず照合するには、`quality.json`、`quality.md`、`source.json` と検査時の nupkg を同じ場所に置き、そこで次を実行します。VERSION と SHA は元の実行またはタグから独立に確認し、ROOT は `products/StructuralView` の絶対パスに設定します。

```sh
python3 "$ROOT/eng/quality/report.py" verify source.json "Immutive.Invariants.$VERSION.nupkg" . \
  --id Immutive.Invariants --version "$VERSION" --commit "$SHA"
```

## 対象

ランタイム DLL の行・分岐は単独利用テストの .NET 10 と 11 の対象別に確認します。生成器・Analyzer・生成先の実行範囲は含みません。異なる対象の割合は合算しません。.NET 10 Release で整数3項目と1制約の40型を使い、アナライザーなしの手書き対照と生成版で正常・境界・拒否の結果を確認します。IL は利用側 DLL の内数です。生成ファイルを別ビルドで保存します。

再ビルド、無変更、1型のプロパティ名変更、無関係な列挙値の編集を各6対、交互順で測ります。復元、ファイル変更、生成物の保存、検証実行の時間を除きます。各対の生成版時間を手書き版時間で割った値の中央値を使います。理論上の最短時間を表す値ではありません。測定値は `timing.json` を確認してください。

## 履歴

Invariants、検証用の例、品質検査のワークフローを変更する PR では、CI で変更前の履歴がそのまま先頭に残っていることを確認します。[履歴](history.json)の初期記録は [#276 の3回目](https://github.com/Immutive/StructuralView/actions/runs/50813756543/attempts/3) と [#277](https://github.com/Immutive/StructuralView/actions/runs/50818103070) の検証済みの開発候補です。以後は成果物の site/history.json の追記分をレビューし、採用した場合にだけコミットします。訂正は元の実行 URL を `supersedes`、理由を `reason` に指定して同じ版と条件で追記します。比較条件が変われば profile を更新します。

[比較条件](policy.json)は同じ OS、CPU アーキテクチャ、SDK、対象と profile の直近の採用記録を使います。比較基準がなければ no-baseline。生成量、利用側 DLL・IL の増加、再ビルド・各増分ビルドの時間比の15%超の増加を review として再測定します。初期履歴にない増分ビルドの3条件は初回に no-baseline と表示されます。15% は調査を始める暫定値です。実測時間だけでリリースを止めません。欠測・配布物の不一致は検査失敗になります。
