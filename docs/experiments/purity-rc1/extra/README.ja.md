# [#525](https://github.com/Immutive/Immutive/issues/525)　Optimize と StateMachines の追加測定

1.0.0-beta.9 と 1.0.0-rc.1 の結果は、133件とも主診断、理由、メッセージが一致した。診断なしはどちらも0件。未確認117件はそのままで、今回の変更による検査範囲の拡大はここでは確認できない。4製品の通常メソッドと選定17件には合算しない。

| ライブラリ | ファイル | メソッド | 診断なし | PURE001 効果 | PURE002 例外の可能性 | PURE003 未確認 |
|---|---:|---:|---:|---:|---:|---:|
| Immutive.Optimize | 3 | 16 | 0 | 6 | 0 | 10 |
| Immutive.StateMachines | 14 | 117 | 0 | 1 | 9 | 107 |
| 計 | 17 | 133 | 0 | 7 | 9 | 117 |

スカラー条件で選定されたのは `IndexedPair.Reserved` だけ。時計、GUID 生成、可変状態の直接読み取り、間接読み取りを別々に挿入すると、全4回の測定で各4件とも挿入位置に PURE001 が出た。この試験は残り132件の見逃し率を測定していない。

## 条件と限界

[prepare.py](prepare.py) で rc.1 の `products/Purity/tests/Field` から一時実行用のプロジェクトを作る。対象は `products/Optimize/src/Immutive.Optimize` と `products/StateMachines/src/Immutive.StateMachines` の全 C# ファイルで、bin と obj を除く。製品ソースは変更しない。既存のファイル選択、Roslyn でのコンパイル、メソッド判定、診断位置との対応付け、効果の注入を再利用する。外部 DLL の対照実験、別のサンプル群、4製品固有の検査は実行対象から外す。

各ライブラリにメモリ上の別ファイルで `[assembly: PureByDefault]` と共通の暗黙の using を加える。パッケージ内の Purity 属性ジェネレーターと解析器だけを使う。Optimize のインターセプタージェネレーター、利用側のクエリ、テストやサンプルは含めない。コンストラクター、プロパティ、ローカル関数、外部関数宣言などは集計外。本体がある `MethodKind.Ordinary` のメソッドを数える。

.NET 11.0.1 の実行時参照、Roslyn 5.12.0.0、C# 14、.NET 10 条件分岐を使った調査。通常の MSBuild で .NET 10 の参照アセンブリを使った結果とは異なり得る。StateMachines の `CheckForOverflowUnderflow=true` を反映して再検査しても、各版で通常設定との比較は全133件とも診断の理由・メッセージを含めて一致した。性能や DLL の検証能力は測定していない。

## 再現手順

.NET 11 SDK、Python 3、Bash を使用する。`repo` は rc.1 の Field を含む入力チェックアウトの絶対パス、`baseline` と `candidate` は信頼できるローカルの `Immutive.Purity.1.0.0-beta.9.nupkg` と `Immutive.Purity.1.0.0-rc.1.nupkg` の絶対パスとする。以下をこの資料のディレクトリで実行する。

```bash
set -euo pipefail
work=$(mktemp -d)
python3 -B prepare.py "$repo" "$work/runner"
python3 -B prepare.py "$repo" "$work/checked" --checked
for variant in runner checked; do
    dotnet build "$work/$variant" -m:1 -c Release --disable-build-servers
    prefix=""
    if [[ "$variant" == checked ]]; then
        prefix=checked-
    fi
    for package in "$baseline" "$candidate"; do
        output="$work/$prefix$(basename "$package" .nupkg)"
        (cd "$repo" && dotnet "$work/$variant/bin/Release/net11.0/Field.dll" \
            --census "$output.json" --package "$package") | tee "$output.log"
    done
done
python3 -B compare.py "$work" "$baseline" "$candidate" > "$work/summary.json"
diff -u summary.json "$work/summary.json"
```

[compare.py](compare.py) は全4回のソースハッシュ、処理系、宣言位置と署名を照合し、各回の効果注入の結果を検査する。[summary.json](summary.json) の `Changes` は標準設定での版間の差、`CheckedChanges` は各版におけるオーバーフロー検査の有無による差。診断 ID が同じでも理由やメッセージに差があれば記録する。入力パッケージの SHA256 とプロジェクト別のソースハッシュ一覧、診断メッセージを含めたメソッド行の SHA256 も記録した。メソッド行をプロジェクト、ファイル、宣言位置で整列し、オブジェクトのキーも整列して空白を除いた UTF-8 JSON でダイジェストを計算する。
