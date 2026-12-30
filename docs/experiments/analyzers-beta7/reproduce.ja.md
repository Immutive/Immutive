# 再現手順

[PR #460](https://github.com/Immutive/Immutive/pull/460) の [製品ソース](https://github.com/Immutive/Immutive/tree/7e30336e5983458da2b5f8bc520efbe9466de949e77723baf6a27ac34eb42094) とこの調査ブランチを別のディレクトリに用意する。以下は Linux、Python 3、.NET SDK 10.0.405 / 11.0.101、dotnet-coverage 18.12.0 を使う。アナライザーを実行するので、検証済みのローカル入力を使う。

- `X` はこのディレクトリの絶対パス。以下のコマンドは製品ツリーの `products/Purity` で実行する。`Q` は空の出力先の絶対パス。
- `B5` は Purity [beta.5](https://github.com/Immutive/Immutive/tree/903f3e5529286c4ccb6ac16f1e0ba128e994d1a3cadff8f13ea1599cec6f1d14/products/Purity)、`BASE` は [beta.6](https://github.com/Immutive/Immutive/tree/c3feb1b6030b9968b5c1870c2428cc2eedd0efed3be0ea317700b3cf5734e090/products/Purity) の nupkg。各版のディレクトリで下記と同じ pack を使う。再ビルドしたファイルの SHA-256 は異なる場合がある。
- `SEL` は beta.5 のソースのうち Contracts.cs と PurityAnalyzer.cs を beta.6 に置き換えた DLL。`GEN` は逆に beta.6 でこの 2 ファイルを beta.5 に戻した DLL。[前回と同じ 4 モジュール](https://github.com/Immutive/Immutive/blob/5d07e2a00aabd0f42581086e867736ba2473fa49e13af387c4fc7aff9ac81742/docs/experiments/purity-beta6/isolated.json) の SHA-256 を [今回の記録](isolation.json) に残した。`FIXED` は同じ前回の受注試験で固定した Immutive.Immutability.Analyzers.dll (1.1.0-alpha.1)。旧既定指定を両方が認識できる。
- `DOTNET_ROOT` は SDK を含むインストール先。作業中のコミットを変えず、計測中は他のビルドを実行しない。

```sh
export DOTNET_PROCESSOR_COUNT=4
dotnet pack src/Immutive.Purity -c Release -m:1 -o "$Q" --disable-build-servers
PKG="$Q/Immutive.Purity.1.0.0-beta.7.nupkg"
dotnet pack ../Immutability/src/Immutive.Immutability -c Release -o "$Q/imm" -m:1 --disable-build-servers "-p:DeterministicTimestamp=$(git log -1 --pretty=%ct)"
python3 -B ../Immutability/eng/verify_package.py "$Q/imm" "$(git rev-parse HEAD)" "$Q/imm-diagnostics.json"
python3 -B "$X/partial/replay.py" "$B5" "$BASE" "$PKG" "$Q/packaged.json"
python3 -B eng/quality.py --package "$PKG" --baseline "$BASE" --companion "$FIXED" --out "$Q/verified"
python3 -B "$X/measure.py" "$Q/isolation.json" "$B5" "$SEL" "$GEN" "$BASE"
python3 -B "$X/measure.py" --mode projects "$Q/reference.json" "$B5" "$SEL" "$GEN" "$BASE"
python3 -B "$X/measure.py" "$Q/edits.json" "$BASE" "$PKG"
```

表だけ再生成するときは、上記スクリプトのうち `compare_results.py` と `tables.py` を新しい出力先にコピーする。`python3 -B "$Q/compare_results.py" "$Q/verified"` はビルド結果・同一メソッドの比較と CSV を、`python3 -B "$Q/tables.py"` は編集時の表を生成する。

## 何を比較するか

- [属性の新旧](markers/results.ja.md) と [partial プロパティ](partial/README.ja.md) には個別の反例、手順、判定条件がある。後者の切り分け用 DLL と、[最終 nupkg の再試験](partial/packaged.json) を区別した。
- [計数](edits/README.ja.md) は一時的に測定コードを挿入した実装を使う。処理回数と同期処理内の割り当て量を求めるもので、製品全体の時間を推定しない。
- 編集試験は 128 か所が 1 つの処理を共有。初回と予熱後の 6 編集を分ける。時計あり・なしを交互に再生し、文書と続く全体の位置・関連位置・メッセージ・重大度のハッシュを照合する。時計ありでは同一プロジェクトなら 129 件、参照先変更なら呼び出し側の 128 件。復元後は 0 件。並行要求は別に試す。
- 4 条件では各条件が各位置に 1 回、前後の 2 条件も 12 通りすべて 1 回ずつ現れる。比較する 2 版は 6 組で先発を入れ替える。計測単位はプロセス。同一プロセス内の 6 回を独立標本として数えない。初回と予熱後、文書と続く全体、経過・CPU・割り当てを分ける。
- 実プロジェクトへの適用率は [事前の選定方法](https://github.com/Immutive/Immutive/blob/7e30336e5983458da2b5f8bc520efbe9466de949e77723baf6a27ac34eb42094/products/Purity/tests/Field/README.md) による。通常メソッド全体の探索、別プロジェクトへの転用、外部仮定は選定分に加算しない。
