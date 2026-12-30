# ほかの2製品を使った確認

[最新の入力として選んだ main](https://github.com/Immutive/Immutive/commit/2c6e9dc8a10ea2c8fa9ec0d5280f7ae10c6109d602e3a4fef97666ba32af5b6c) を取り込んだ [開発版](https://github.com/Immutive/Immutive/commit/279c3b6f3d8462f82fbdac0202ffc2d2576189675e8f2b9b428eee26c96157f7) を使った。[rc.1 時点の追加検査](https://github.com/Immutive/Immutive/blob/7636b635d24837306139e25e5311604380864cd1175784ebb4a252131668b3ca/docs/experiments/purity-rc1/extra/README.ja.md) の実行プログラムを同一に保ち、両解析器に同じソースを読ませた。通常4製品や選定17件との合計は求めない。

| 製品 | 通常メソッド | 診断なし | PURE001 | PURE002 | PURE003 |
|---|---:|---:|---:|---:|---:|
| Optimize | 16 | 0 | 6 | 0 | 10 |
| StateMachines | 119 | 0 | 1 | 9 | 109 |

[計測結果](summary.json) では両版の主診断、理由、メッセージに差はなかった。StateMachines のオーバーフロー検査の既定を有効にした追試でも同じ。ここでは製品側の型・入力や初期化の制約が残り、汎用関数の呼び出し条件の改善は診断件数に表れなかった。4種類の副作用を挿入する独立した検査の対象は StateMachines の1件に限られる。

再現には rc1 に [rc.1 の作業ツリー](https://github.com/Immutive/Immutive/commit/7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff)、repo に上記開発版のルートを絶対パスで指定する。baseline と candidate は両版のパッケージ。
```bash
set -euo pipefail
work=$(mktemp -d)
python3 -B prepare.py "$rc1" "$work/runner"
python3 -B prepare.py "$rc1" "$work/checked" --checked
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
