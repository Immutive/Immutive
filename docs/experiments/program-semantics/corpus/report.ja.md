# SDK 同梱 OSS の実装 DLL でどこまで判定できるか

**名前のみの問い合わせでは通常 IL の 95,601 メソッド中、署名等で絞った 48 件に対して `Analyze` は 3 件、`AnalyzeAffine` は 2 件を判定した。** 同じ減算の実装が 2 DLL に含まれるため、判定できた処理は実質 2 種類と 1 種類。対象範囲は狭い。

.NET SDK 10.0.405 Linux x64 のコンパイラー、ビルド、端末表示、パッケージ、JSON 処理から、SDK 内で同名の通常 IL と ReadyToRun（RTR ヘッダーを確認）が得られる実装を選んだ。候補が見つかった DLL を含む探索的な標本。別ビルドや別 TFM があり、対は同じ意味を保証しない。対象 DLL の再コンパイルや対象メソッドの実行は行わない。

| DLL | 通常 IL の全 MethodDef | 候補 | Analyze | AnalyzeAffine |
|---|---:|---:|---:|---:|
| Microsoft.CodeAnalysis | 19,741 | 21 | 1 | 1 |
| Microsoft.CodeAnalysis.CSharp | 44,420 | 1 | 0 | 0 |
| Microsoft.Build | 14,320 | 21 | 1 | 1 |
| Spectre.Console | 3,571 | 3 | 1 | 0 |
| NuGet.Packaging | 3,930 | 1 | 0 | 0 |
| NuGet.Protocol | 5,406 | 1 | 0 | 0 |
| Newtonsoft.Json | 4,213 | 0 | 0 | 0 |

[計測コード](Program.cs) は PEReader で非入れ子・非総称型の通常の静的メソッドから、本体があり戻りが int、引数が int または ref int の候補を列挙する。引数なし、同名のオーバーロード、型初期化のある場合も残す。通常 IL ではメソッドの可視性が Public 17、Private 21、Assembly 10。型の公開性は問わない。両 API に同じバイト列、同じ順序、別セッション、Offline 50,000 単位、信頼契約なしで問い合わせた。

- 通常 IL の未確認は 45/48（93.75%）と 46/48（95.83%）。共通する最初の理由は型初期化 24、未対応命令 14、オーバーロード 4、例外処理 2、外部または総称呼出し 1。アフィン解析はさらに分岐 1。唯一の ref 候補もオーバーロードで未確認。
- ReadyToRun は 95,470 メソッド中 48 候補すべてで両 API が画像形式を理由に拒否した。署名等で外れたものは未確認率の分母に含めない。
- [CalculateOffsetMask](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/roslyn/src/Dependencies/Collections/Internal/SegmentedArrayHelper.cs#L154-L158) の実装 IL は `02 17 59 2A`。Debug.Assert のない本体は最小値で最大値に折り返す。通常解析の 2 出口とアフィン解析の係数 1・定数 −1 を、各 DLL で int の両端、両端の内側、−1、0、1 の 7 値と照合した。
- [Spectre.Console 0.54.0 の Clamp](https://github.com/spectreconsole/spectre.console/blob/0.54.0/src/Spectre.Console/Extensions/Int32Extensions.cs#L5-L17) は下限以下を先に検査し、次に上限以上を検査する。最初の期待式で下限を厳密不等号にしたため、境界を逆転した入力で不一致が出た。原典と `bgt.s`、`blt.s` に照らして期待式を訂正し、`Clamp(1, 1, -1) == 1` を固定した。通常解析は 3 出口。上記 7 値の直積 343 件で一致した。
- 判定した例では外部への読取り・書込み・例外がないことも照合した。この有限照合での誤保証は 0 件。警告は生成せず、誤警告率や未知の処理の正しさ、他製品に対する優位性は評価していない。

## 型を明示した追試

単純名が曖昧だった 4 件に限り、メタデータから得た引数型を明示して再度問い合わせた。引数を省いたときは従来どおり未確認にする。シグネチャの型と参照の順序に加え、総称かどうか、呼出し規約、可視性、初期化と実装を検査する。混在時は参照側で一意に解決した公開メソッドと一致することを要求する。

- Roslyn の [Combine(int, int)](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/roslyn/src/Compilers/Core/Portable/InternalUtilities/Hash.cs#L18-L24) はアフィン解析で係数 1、−1,521,134,295、定数 0。原典の式から独立に Int64 で計算し 7² 入力と照合した。通常解析の差分制約では一般の定数倍が未確認のまま残る。
- 残り 3 件の理由は CountBits の呼出先の引数型、Align のビット反転、GetOrStore の外部呼出し。名前だけを使う場合からアフィン解析で 1 件増え、両解析を選んで判定できる通常 IL の候補は延べ 4/48、未確認は 44/48 となった。ReadyToRun の未確認は変わらない。

## 再現

実験ルートで SDK のバージョン別ディレクトリを指定する。標準出力は各ファイルの相対パス、版、SHA-256、件数と未確認の内訳。標準エラーはメタデータトークン、各判定と理由、判定できた本体の IL。追加の解析ツールは不要。

```sh
dotnet build corpus/Corpus.csproj -c Release
dotnet corpus/bin/Release/net10.0/Corpus.dll "$DOTNET_ROOT/sdk/10.0.405" > images.tsv 2> methods.tsv
```
## 宣言型の初期化が済んだ後の追試

**対象の型が入口より前に初期化を正常に終え、初期化処理中でもないと外部から仮定すると、型指定を併用した 48 件の判定数は 4 件から 6 件に増えた。** `Analyze` は 3 → 5 件、`AnalyzeAffine` は 3 件のまま。初期化で止まった 24 件は 11 型定義に属し、すべて `beforefieldinit` だが、これは初期化完了を意味しない（ECMA-335 I.8.9.5）。実際に `StringTable` の初期化には時計の読取りもある。初回の呼出しで初期化の作用や失敗がないとは保証できない。

- 追加は Roslyn の非公開メソッド [`DynamicAnalysisDataWriter.GetCompressedIntegerLength`](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/roslyn/src/Compilers/Core/Portable/PEWriter/MetadataWriter.DynamicAnalysis.cs#L96-L99) と [`MetadataHelpers.GetCompressedIntegerSize`](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/roslyn/src/Compilers/Core/Portable/MetadataReader/MetadataHelpers.cs#L1104-L1119)。符号付きの `ble.s` と `bgt.s` で分岐方向は違うが、ともに 127 以下で 1、128～16,383 で 2、それ以上で 4 を返す。各 3 出口の制約と各 13 入力を照合し、この条件下で外部の読み書きと例外はなかった。
- 残る 22 件で通常解析が次に止まる理由はビット演算・シフト 12 件（呼出先 1 件を含む）、静的フィールド 4 件、符号なし分岐 3 件、局所型 2 件、例外領域 1 件。ビット演算に対応した場合の判定数は未検証。

実験ルートから Bash で固定版を一時展開し、既存の corpus で比較する。宣言型だけを仮定の対象にし、問い合わせごとにセッションを分ける。この切替は手元のコピーに限り、通常の API は初期化を未確認のまま扱う。

```bash
set -eu
pin=028bcdd62f6620fcadb0791792c257d07051ccb8c3b8cf30b2244e90e085f4e0
tmp=$(mktemp -d)
git -C "$(git rev-parse --show-toplevel)" archive "$pin" docs/experiments/program-semantics/{src,corpus} | tar -xC "$tmp" --strip-components=3
cd "$tmp"
probe() {
    dotnet build corpus -c Release
    dotnet corpus/bin/Release/net10.0/Corpus.dll "$DOTNET_ROOT/sdk/10.0.405" > "$1-images.tsv" 2> "$1-methods.tsv"
}
probe base
sed -i 's/if (HasInitializer(md, type))/if (HasInitializer(md, type) \&\& typeName != (string?)AppContext.GetData("owner"))/' src/IlModule.cs
sed -i '/var x = s.Analyze(key);/i\        AppContext.SetData("owner", key[..key.LastIndexOf(".", StringComparison.Ordinal)]); s = new(implementation: image); a = new(implementation: image);' corpus/Program.cs
sed -i '/if (x.Complete) normal++;/i\        if (x.Complete && name.StartsWith("GetCompressedInteger")) foreach (int z in new int[]{int.MinValue,-1,0,1,126,127,128,129,16382,16383,16384,16385,int.MaxValue}) CheckResult(x,[z],z < 128 ? 1 : z < 16384 ? 2 : 4);' corpus/Program.cs
probe ready
diff -u base-methods.tsv ready-methods.tsv || test "$?" -eq 1
echo "$tmp"
```

## 同じ実装画像を渡したときの費用

**ソースを編集しても参照 DLL の全バイトが同じなら、セッションは保存した実装画像を再利用できる。** 公開 API から受け取った配列の前回の参照やファイル名、アセンブリ名だけでは判断しない。入力が同じ長さでも中身が変わるため、前回スナップショットの非公開のバイト列と全体を比較する。異なれば新しいコピーと指紋を作る。設定に依存する要約の再利用、外部からの可視性、型初期化の検査はこれまでどおり。

もう一つの費用は型の検索。名前空間と型名を分けてメタデータ上で比較すれば、目的の型の前にある全型名を文字列に変換せずに済む。対象は C# コンパイラーの通常の最上位型。入れ子型は未対応。索引や未確認結果のキャッシュは追加しなかった。

[計測コード](Reanalysis.cs) で通常 IL 7 本（16,157,104 B）の候補 48 件すべてに引数型を付け、同じセッションで Analyze と AnalyzeAffine を順に問い合わせた。各モードを 12 回ずつ、先頭と順序を交代して計測した。元のセッションと入力配列を保持したまま、新規作成、同一内容での Update、同じセッションへの再問い合わせを比較した。事前の読込みと署名抽出、強制 GC、結果比較は時間外。セッション作成時のコピー、画像の識別・照合は時間に含む。時間とプロセス割当はいずれも中央値。

| 条件 | 新規 ms | Update ms | 再取得 ms | Update 割当 B |
|---|---:|---:|---:|---:|
| [比較元](https://github.com/Immutive/Immutive/blob/84746fdae9e0fe311f3592d0e2235aebb26b3b342b478a7e7d59be6315744297/docs/experiments/program-semantics/src/IlModule.cs) | 19.07 | 19.17 | 6.81 | 31,618,192 |
| 型名の照合のみ変更 | 13.42 | 13.58 | 1.95 | 16,919,656 |
| さらに同一の画像を再利用 | 12.85 | 2.91 | 1.77 | 721,864 |

最後の条件で Update の時間は 2.57～3.53 ms。保持量の差は強制 GC 後のマネージドメモリで 41,056 B、先の画像を保持する費用は別。変更前後の Update と再取得では 2 解析で各 3 件で結果を再利用し、90 件は未確認のため再度調べる。各条件 3,456 問で、基準との照合に差はなかった。成立した要約は観測または式の比較、未確認は理由の一致、両者で依存先の一致を確認した。照合は Trace の位置や命令数の一致までは含まない。hits は内部の呼出先を含めた要約の命中数であり、画像の数とは別。判定数は変わらない。別プロセスで各条件を順に測定した小規模な標本で、DLL 自体が変わる場合や大規模な IDE 全体の速度は未測定。

[回帰試験](../checks/Program.cs) では同じ長さの別実装を同じ配列に上書きした。元のセッションでは前の本体、更新後は新しい本体を使い、入力配列を消去してもどちらも変化しなかった。公開から非公開に変更した同一署名を内部から呼ぶ場合と外部から直接呼ぶ場合を両順序で調べた。前者を要約した後も後者は未確認となる。

上記の再現コマンドの末尾（リダイレクトの前）に `--reuse` を加え、`DOTNET_TieredCompilation=0` で実行する。比較元を再現する場合は、別コピーで corpus を同じままにして src を 84746fd に置き換える。中間条件は比較元から IlModule.Resolve の型名照合だけを変えたもの。
