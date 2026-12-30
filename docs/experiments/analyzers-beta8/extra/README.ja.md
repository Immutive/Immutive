# [#485](https://github.com/Immutive/Immutive/issues/485)　Optimize と StateMachines の追加測定

Purity beta.7 と beta.8 を同じ入力に適用した。追加した2製品のランタイムライブラリでは、**133件中4件で副作用がないことを確認し、その4件すべてに例外の可能性が残った**。版間の変化はなかった。従来の4製品、17件の選定例、外部参照先の調査とは分けて集計する。

| ライブラリ | ファイル | メソッド | 診断なし | PURE001 効果 | PURE002 例外の可能性 | PURE003 未確認 |
|---|---:|---:|---:|---:|---:|---:|
| Immutive.Optimize | 3 | 16 | 0 | 6 | 0 | 10 |
| Immutive.StateMachines | 14 | 117 | 0 | 1 | 4 | 112 |
| 計 | 17 | 133 | 0 | 7 | 4 | 122 |

- Optimize の6件は、診断用のスレッド固有カウンターへの書き込み4件と、そこに至る呼び出し2件。StateMachines の1件は `IndexedStore.Commit` による `IndexedFaults.OnPhase` の読み取り。計7件は効果を検出した呼び出し元の数で、7か所の独立した不具合を表すものではない。
- PURE002 は StateMachines の `ReceiverContract.Validate`、`Assumptions.Validate`、`Assumptions.Analyze`、`IndexedPair.Reserved`。先頭3件は明示的な例外とその呼び出しで、最後は文字列が null の場合の例外。
- PURE003 の最初の理由は、署名・呼び出し形態83件、型初期化37件、再帰パターン1件、using 宣言1件。署名関連では引数44件、読み取り専用と確認できない受け手23件が多い。型初期化は `Sqlite.cs` 16件、`IndexedStore.cs` 15件、`FileJournal.cs` 6件。入出力や共有状態を伴うメソッドもあり、最初の理由を解消しても検証できるとは限らない。
- 既存のスカラー条件で事前選定されたのは `IndexedPair.Reserved` だけ。時計、GUID 生成、可変状態の直接読み取り、間接読み取りを別々に挿入すると、両版とも4回すべてで挿入位置に PURE001 が出た。残る132件の見逃し率は測定していない。

## 条件と限界

[prepare.py](prepare.py) で beta.8 の `products/Purity/tests/Field` から一時実行用のプロジェクトを作る。対象は `products/Optimize/src/Immutive.Optimize` と `products/StateMachines/src/Immutive.StateMachines` の全 C# ファイルで、bin と obj を除く。製品ソースは変更しない。既存のファイル選択、Roslyn でのコンパイル、メソッド判定、診断位置との対応付け、効果の注入を再利用する。外部 DLL の対照実験、別のサンプル群、4製品固有の検査は実行対象から外す。

各ライブラリにメモリ上の別ファイルで `[assembly: PureByDefault]` と共通の暗黙の using を加える。パッケージ内の Purity 属性ジェネレーターと解析器だけを使う。Optimize のインターセプタージェネレーター、利用側のクエリ、テストやサンプルは含めない。コンストラクター、プロパティ、ローカル関数、外部関数宣言などは集計外。本体がある `MethodKind.Ordinary` のメソッドを数える。

.NET 11.0.1 の実行時参照、Roslyn 5.12.0.0、C# 14、.NET 10 条件分岐を使った調査。通常の MSBuild で .NET 10 の参照アセンブリを使った結果とは異なり得る。追加で StateMachines の `CheckForOverflowUnderflow=true` を反映したときも、2版×2設定でソースハッシュ、宣言位置、診断 ID、理由、メッセージを含む全133行が一致した。性能や DLL の検証能力は測定していない。

## 再現手順

.NET 11 SDK、Python 3、Bash を使用する。`repo` は beta.8 の Field を含む入力チェックアウトの絶対パス、`baseline` と `candidate` は信頼できるローカルの `Immutive.Purity.1.0.0-beta.7.nupkg` と `Immutive.Purity.1.0.0-beta.8.nupkg` の絶対パスとする。以下をこの資料のディレクトリで実行する。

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

[compare.py](compare.py) は全4回のメソッド行をプロジェクト、相対パス、行、列で整列して照合し、効果注入の結果も検査する。差があれば一時ディレクトリ内の JSON とログで確認する。[summary.json](summary.json) は使用したパッケージの SHA256 と、プロジェクト別のソースハッシュ一覧およびメソッド行から計算した SHA256 を記録する。各ダイジェストはオブジェクトのキーを整列し空白を除いた UTF-8 JSON で計算する。
