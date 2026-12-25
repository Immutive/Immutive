# デシリアライズと明示的な値共有の測り方

[採否と反例](report.ja.md) ・ [実装](InterningContext.cs) ・ [入力と照合](Workload.cs) ・ [測定](Measurements.cs) ・ [主試験](measure.csv) ・ [別プロセスの追試](repeat.csv)

## 再現

実装 `1515ba6`。実験ディレクトリ `docs/experiments/interning/generic` で実行する。SDK 10.0.405、.NET 10.0.16、Debian 13 linux-x64、Xeon Platinum 8573C、共有環境、CPU 2〜4。Release の同期処理。計測を同時実行しない。ほかの環境では `taskset` を調整する。

```sh
dotnet restore --locked-mode -m:1 -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet build --no-restore -c Release -m:1
app=bin/Release/net10.0/Generic.dll
dotnet "$app"
export DOTNET_TieredCompilation=0 DOTNET_gcServer=0
taskset -c 2-4 dotnet "$app" measure /tmp/measure.csv
taskset -c 2-4 dotnet "$app" measure /tmp/repeat.csv
```

[外部パッケージの固定版とハッシュ](packages.lock.json)は実験用。`InterningContext.cs` 単体の依存は .NET 10 のみ。3形式は [Wire.cs](Wire.cs) で実際に直列化し、各測定でバイト列から読み直す。

- JSON は System.Text.Json。Protocol Buffers は [protobuf-net / Core 3.4.68](https://github.com/protobuf-net/protobuf-net/tree/723398ee84e3dda4c279e056ae31683d399d4cdd)（Apache-2.0、`RuntimeTypeModel.AutoCompile = false`）。
- [MessagePack 4.1.2](https://github.com/Cysharp/MessagePack-CSharp/tree/03a9ced9a7900f403f64e0de2a380c66245a8e9d) と [SerializerFoundation 1.4.2](https://github.com/Cysharp/SerializerFoundation/tree/fb988369344dfe3daa84a0637a6d4c9c74f5f8af) は MIT。パッケージのライセンス表示を確認した。
- シリアライザーの属性は一時 DTO だけに付ける。実験用 [プロジェクト](Generic.csproj) で外部パッケージの生成器を除外した。`-v:diag -p:EmitCompilerGeneratedFiles=true` でコンパイラ引数と生成ファイルを確認した。ランタイムやシリアライザー内部の動的処理まで禁止した試験ではない。ほかの Protocol Buffers / MessagePack 実装への一般化、トリミング、NativeAOT は未検証。

## 入力と比較条件

全件が合成データ。`Random(68)` で並びを混ぜる。各形式・シナリオの中で全方式に同一のバイト列を使う。形式間の保存サイズ、数値表現、内部処理は異なる。ネットワーク、ファイル I/O、圧縮、直列化時間は含めない。

| シナリオ | 入力と確認したい差 |
|---|---|
| unique / dup50 / dup90 / dup99 | 商品1万件、異なる親と子はそれぞれ10,000 / 5,000 / 1,000 / 100個。重複率は 1 − 異なる個数 ÷ 入力件数 |
| children | 親1万種類、子100種類。子の再利用だけで足りる場合 |
| shared / isolated | 2,500種類を含む同一データを4回読み全出力を保持。表を一括で使うか、ファイルごとに破棄するかだけを変える |
| recordUnique / record99 / recordChildren | 上記 unique / dup99 / children と同じ入力。独立した不変 record の組で既定比較を使う |
| blobUnique / blob90 | 16 KiB × 400件、400種類または40種類。先頭4 B に連番を入れた合成バイト列。JSON は Base64。出力は専有コピーを持つ #75 の Asset |

[商品](Projection.cs) は #75 の [Price と Item](../factory/General.cs) をそのまま使う。1行に名称、コード、金額の係数と scale、double の全ビットを記録。出力は正規化後のコード、decimal と有限の double を持つ。価格の全項目を照合し、同じスコープで価格を共有した後に限り親の照合に子の参照を使える。[record](Records.cs) は金額の係数・scale とビット列を直接保持する。異なるモデル間の時間差を比較器の効果とはみなさない。

| CSV の方式 | 処理 |
|---|---|
| None | 通常の .NET 復元と検証、モデルの構築。共有なし |
| Set / Locked | 型ごとの `HashSet<T>.TryGetValue` と未登録時の `Add`。後者は検索と登録を共通ロック内で行う |
| Concurrent | 型別 `ConcurrentDictionary<T,T>.GetOrAdd`。既に構築した値を渡す |
| Generic | 1個の汎用 context に子、親の順で渡す。単一ロック、型別 HashSet。同じ比較契約の Locked が汎用化の費用に最も近い対照 |
| ChildSet / ChildGeneric | 子だけを共有する。全親が異なる children / recordChildren だけで測る。親の同一参照は保証しない |
| StrictPost | #75 の Strong に構築済みの親を渡す。子を正規化し、必要に応じて親を再構築する |
| StrictPre | #75 の Strong と生成前検索。商品は `Price.CreateInterned` と `Item.CreateInterned`、バイナリは `Store.Read`。検証後、未登録の値だけ構築する |
| Bcl / Adaptive | バイナリ専用。#75 の型別 `HashSet.GetAlternateLookup` と出現頻度による選択。後者は同値でも別参照になり得る |

[バイナリ](Blobs.cs) は [#75 の Store](../selective/Store.cs) を再利用。Set と Generic は構築後、他の共有方式は構築前に検索。メタデータと長さを固定し、同じ24位置を索引に使うがハッシュの混合手順は異なる。いずれも一致確定には全内容を照合する。適応方式は最小256 B。指紋の衝突や出現順で代表数が変わり得る。メモリを借用する別仕様とは比較していない。

## 計測と読み方

- 12入力 × 3形式。各プロセス240行。各条件で方式ごとに時間・保持量を各1回予熱後、各回 `Random(75)` から順に方式の順序を混ぜる。時間21回、保持量3回を別に測る。表は毎回新規。`wireBytesPerFile` は1ファイルの長さ、`n` は全 `loads` の合計件数。
- 各時間試行直前に完全 GC。表の作成、デコード、検証、構築、共有、結果配列を含む。`nsPerItem` はバッチ時間中央値 ÷ n、`allocatedB` は呼出スレッドの割当中央値（バッチ全体）、`gc0` は時間区間内の Gen 0 回収の合計。プロセス全体の割当や長期運転時の GC 費用とは異なる。
- 入力とバイト列を残したまま、圧縮 GC、ファイナライザー待機、圧縮 GC 後の `GC.GetTotalMemory(false)` を基準にする。別メソッドで復元後、全出力と表を生かして同様に測った差が `bothB`。表への参照を切った差が `outputB`。isolated は前者でも各表を解放済み。各3回の中央値。出力の配列・測定用の保持オブジェクトを含む。内部バッファの変動が混入し得る。ピーク、RSS、ネイティブ領域は測っていない。
- 各 `Rounds` 列は `|` 区切りのバッチごとの未集計値。`roots` と `children` は保持試行の初回に残った親・子の実参照数。毎回、保持量を読み取ってから全項目の独立照合と参照数の検査を実施。時間試行には照合用の表を持ち込まない。
- `Checks.cs` の手書きバイト列、反例、失敗後の再読込、並列衝突と寿命の検査は別途実行。#75 の JSON converter の必須項目、未知・重複項目の拒否などの互換試験ではない。比較対象は同じ新規 DTO を復元した後の共有処理。過去の別入力や別の保存契約で測った時間を差し引かない。
