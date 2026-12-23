# Immutive.Immutability の初回配布に向けた確認

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) ・ [診断の使い方](../products/Immutability/README.md) ・ [配布手順](release-route.md)

**一般利用者向けの GitHub Packages 配布を目標にする。** `1.0.0-rc.1` はローカル検証用の版。公開版の採番、登録手順と公開可否は未決定。既存の非公開 RC 登録と直近10世代を残す自動削除の経路には載せない。NuGet.org は十分に安定した後に別途判断する。旧リポジトリ、GitHub Release、Pages の設定も変更しない。

## 利用者が復元できる条件

GitHub の [NuGet レジストリ](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry) では、公開パッケージのインストールにも認証が必要になる。組織のフィードは `https://nuget.pkg.github.com/Immutive/index.json`。ローカルでは読み取り専用の `read:packages` を持つ personal access token (classic)、Actions では読み取りを許可された `GITHUB_TOKEN` を使う。トークンをリポジトリやログに残さない。

初回の登録は既定で非公開。管理者が[パッケージの公開範囲](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility)を公開にすると非公開には戻せない。同一 ID の全バージョンに影響するため、非公開の試験版と公開用の版を混在させない。登録と可視性の変更は別々に扱う。

## 初回候補の検査

| 観点 | 確認の基準 |
|---|---|
| 検査対象 | 明示的に属性を付けた C# の型。既知の可変状態は IMM001、信頼できない外部型は IMM002。両方がある場合は IMM001 を優先。所有権・任意の getter・スレッド安全性は対象外 |
| ホスト | Linux と Windows のコマンドラインで SDK 10.0.405 と 11.0.101 を個別に検査。C# 14 を使う。実 IDE と古いホストの対応は推定しない |
| 検出 | 契約テストの合成15型と実モデル由来16型を継承。各 SDK で隔離した利用側の SARIF を照合し、見逃し・誤検出・規則違い・重複・診断位置の相違を許さない。検査例以外の検出率は未評価 |
| 原本 | リハーサルで選んだ nupkg を空のキャッシュに復元。ID、版、コミット、SHA-256、同梱ファイル、依存、診断結果を照合。Windows の独立ビルドと配布候補を区別する |
| ビルド負荷 | SDK 10.0.405 の Linux で40型、手書き属性を対照に順序を交替。再ビルド、無変更、対象編集、無関係な編集を各4組測定する。生成量、DLL と IL、時間と最大 RSS を比較。結果の不一致や欠測は調査し、ばらつきから一律の上限を推定しない |

[リハーサルの手順](release-route.md)で作った候補の `quality/Immutive.Immutability.json` 内の `package_diagnostics` を確認する。元の `release.json` のハッシュを照合してから、製品ディレクトリで追加計測する。計測結果の保存先は原本の外に置く。

```sh
python3 -B eng/measure_build.py "$review/packages/Immutive.Immutability.1.0.0-rc.1.nupkg" > build.json
```

最大 RSS は Linux 上の個々のプロセスの最大常駐メモリ。プロセス群の合計や .NET の割当量には換算しない。

## 公開方法の決定時に確認すること

1. [組織の配布方針](https://github.com/Immutive/.github/blob/main/docs/releases.md)と品質スキーマ、保証するホスト、互換性の起点を確定する。旧試作の属性は置き換える。旧版の候補記録やリハーサル原本を公開実績に流用しない。
2. 同名パッケージ・版の有無と公開範囲、所有者、関連リポジトリ、利用枠、権限、保持方法を管理者が確認する。権限不足の応答から未登録とは判断しない。
3. 製品 CI が成功した main のコミット、版、検証済み原本とハッシュ、公開先を指定して承認する。書き込み権限は承認された配布処理に限定する。登録後のファイルを再取得し、ハッシュ・復元・診断を再照合する。
4. 一般公開の承認後、組織外の読み取り利用者で新しいプロジェクトに導入し、公開範囲、認証と診断を確認してから導入案内を出す。
