# [#525](https://github.com/Immutive/Immutive/issues/525)　同じヘルパーと入力型を何回調べるか

8 または 128 個のメソッドが同じ `Rate.Add(line.Quantity)` を呼ぶ。呼び出し側の構文木を再利用し、別ファイルの `Add` を `n + 1`、`n + System.Environment.TickCount`、`n + 1` の順で差し替えた。各段階で新しいコンパイルを解析した。

## 結果

[ablation.csv](ablation.csv) では候補版の共有結果を使う箇所だけを個別に切り替えた。表の N は呼び出し元の数で、各セルは `Add` の本体を訪れた回数と `Line` のメンバーを走査した回数を順に示す。両方の規模で結果は同じだった。

| ヘルパーの結果を利用 | 型の結果を利用 | 初回 | 時計を読む変更 | 復元 |
|---|---|---|---|---|
| しない | しない | N / N | N / N | N / N |
| しない | する | N / 1 | N / 1 | N / 1 |
| する | しない | 1 / N | N / N | 1 / N |
| する | する | 1 / 1 | N / 1 | 1 / 1 |

全条件で検査の入口に N 回到達した。時計を読む場合だけ PURE001 が N 件出て、診断用の名前を 2N 回整形した。両方無効のときは [beta9.csv](beta9.csv)、両方有効のときは別途測定した [candidate.csv](candidate.csv) と全列が一致した。

## 再現

SDK 11.0.101 と Python 3 を用意し、このディレクトリで実行する。`BETA9` と `CANDIDATE` はそれぞれ次のコミットを展開したリポジトリのルートを指す。

- beta.9　`fe6c2f92666805a117f5f9e5e8b0037570445f3f3f3c801b0583fb8b3acdbe5a`
- 候補版　`7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff`

```sh
export DOTNET_PROCESSOR_COUNT=2
python3 measure.py "$BETA9" --before
python3 measure.py "$CANDIDATE"
python3 measure.py "$CANDIDATE" --isolate
```

計測用の一時コピーにカウンターを挿入し、Roslyn の並行解析を止めて実行する。`--isolate` は同じビルドを 4 条件で起動し、共有結果の書き込み、共有できるかの判定、ほかのキャッシュは残す。成功した短い処理と単純な入力型に絞った実験であり、実際の並行ビルドでは共有結果が入れ替わることもある。走査の重さ、共有に伴う追加費用、メモリ使用量、ビルド時間は測っていない。
