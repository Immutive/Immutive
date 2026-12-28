# 返事を変えずに二つの更新を統合する

[Studio.cs](Studio.cs) は OP・トーク・歌の合計を 10 分までとする。歌を 1 分延長する二つのコマンドの違いは、開始時刻を返すかどうかだけ。

```csharp
static Edit Song    => new(s => s with { Song = s.Song + 1 });
static Edit Promise => new(s => s with { Song = s.Song + 1 }, t => t.Opening + t.Talk);
```

[利用例](Program.cs) では同じ原本から二人が編集する。拒否も返事に含める。どちらの順でも各自の返事が単独時と同じで、かつ最終値も一致したときだけ結果を返す。競合時は原本を返し、返事を公開しない。

```csharp
var start = new State(2, 3, 3, 4, 5);
Studio.Merge(start, Studio.Command.Intro, Studio.Command.Song);    // 統合可
Studio.Merge(start, Studio.Command.Intro, Studio.Command.Promise); // 歌の開始が5分から6分に変わる
```

## 再実行を省ける条件

[生成器](Generator/CommandsGenerator.cs) は Roslyn の IOperation から右辺・返事・共通条件の読み取りと、明示的な代入先を抽出する。`with` が暗黙にコピーする部分は古いので、[統合時](Engine.cs) には各自の書き込みだけを採る。更新と返事に相互依存がなく、書き込みも重ならない場合、さらに次の二通りで両順序の再実行を省けた。

- 共通条件の入力をどちらも変えない。2,880 組。
- 片方だけが変え、原本は有効。もう片方の判定は常に真。変更の受理後も拒否後も有効な状態が残るため、追加で 34,560 組。OP が 0 分の無効な原本では、先に OP を直すと音量変更が拒否から受理に変わる。

720 状態 × 10 操作 × 10 操作を両順序の逐次実行と照合し、一致した。残りは再実行で 14,928 組を統合、返事の違いで 7,392 組、最終値だけの違いで 12,240 組を拒否した。8 分の原本から 3 区間を各 1 分延長すると、どのペアも収まるが全体では 11 分。**各ペアの成功だけではバッチ全体を保証できない。**

## 追試

```sh
dotnet build -c Release -m:1 -p:UseSharedCompilation=false
DOTNET_TieredCompilation=0 dotnet bin/Release/net10.0/Commands.dll --time
```

Linux x64、SDK 10.0.405、.NET 10.0.16。音量と照明の更新から統合までの 5 試行中央値は順次 78.6 ns/組、`parallel: true` で `Parallel.Invoke` を使うと 4,450 ns/組。小さな更新では並列化の費用が支配的だった。

対象は int だけの位置指定 readonly record struct、純粋な式の部分集合、共通の受理条件に限定した。整数演算は C# の unchecked の意味に従う。ビルドに `-p:DefineConstants=NEGATIVE` を加えると、時計を読む更新・返事と checked 加算を CMD001 で拒否する。
