# 何を見たいかを決めると、何を覚えるかが決まる

100万席を一列とし、中央の8席を動かす。3連席用に蓄えた情報で、4連席の有無まで分かるだろうか。

.NET 10 SDK でこのディレクトリから実行する。実験用の単独プロジェクトで、製品への参照や外部パッケージはない。

```sh
dotnet run -c Release -- --demo seats.html
dotnet run -c Release
DOTNET_TieredCompilation=0 dotnet run -c Release -- --bench
```

1行目は新しいファイルにのみ書き出す。ブラウザーで開き「境目に3席」「左に3席」を押す。どちらも4連席はない。前者は元の座席を0席、後者は62席読み直す。上段は C# で検証した全256配置を切り替える。下段は別の方法で残した2バイトに対し、その場で質問を変えられる。2行目が反例と全列挙の検査、3行目は同じ検査に計測を加える。

## 1. 次の操作で違いが出るか · #334

[Examples.cs](Examples.cs) では、開発者が有限の状態と操作、表示、操作後の状態と返答を書く。例えば在庫0〜8個を空にするか満杯にする。

```csharp
var plan = Observation.Compile(Enumerable.Range(0, 9).ToArray(),
    new[] { false, true }, n => n > 0,
    (n, fill) => (fill ? 8 : 0, false));

var step = plan.Table.Move(plan.Map[2], 1); // 満杯にする
// 表示は「あり」のまま。step.Write も step.Redraw も false
```

[Observation.cs](Observation.cs) は同じ表示をひとまとめにし、返答や次のグループが異なる組を分け続ける。安定すれば任意の長さの操作列で一致する。分かれた組には有限の識別手順がある。したがって全状態を開始候補とする決定的な実行表の状態数は最小になる。最短手順は `Distinguish` で取り出せる。

満杯・全撤去だけなら2状態。1個売れると9状態。全撤去で個数を伝える場合も9状態。省略するのはこの計算の内部状態の書き換えと同じ表示の再描画に限る。実在庫、履歴や送信義務を消してよいとはいえない。

## 2. 区間のつなぎ方も導く · #335

```csharp
var three = new Window(3, w => w[0] && w[1] && w[2]).Compile();
var row = Row.Build(new bool[1_000_000], three);
var pair = row.Set(499_998, true).Set(499_999, true);
var triple = pair.Set(500_000, true); // pair.Found は false、triple.Found は true
```

[Window.cs](Window.cs) は幅未満の末尾と発見済みの状態から走査表を作る。3連席では4状態。「途中から読んだ場合に各状態をどの状態に移すか」を同一視すると、任意の長さの区間は12種類で足りる。これが遷移モノイドで、関数合成なので括弧の位置を変えられる。異なる変換には、区別できる入力状態に至る前置列と、差を表示に出す後置列が存在する。したがって前後に任意の列を許す場合に12種類は必要でもある。

[Row.cs](Row.cs) は最大64席の葉を持つ不変の木。1席の変更では葉1枚と根までの経路だけを作り直す。結合は順序を守り、同じ表で作った木だけを受ける。単発の結合を試しており、連結の繰り返しに対する再平衡はない。置換だけなら [Counted](LocalCount.cs) で一致数を1個保持し、変更位置を含む窓だけを調べてもよい。全入力の列挙は幅に対して指数的に増える。試作では幅12または区間256種類を超える表を拒む。

## 3. 後から条件を変更する · #336

```csharp
var four = new Window(4, w => !w.Contains(false)).Compile();
var change = new Reuse(three, four, lengthCap: 4);
bool answer = triple.Ask(change, out int seats, out int nodes); // false、0席、3区間
```

[Reuse.cs](Reuse.cs) は同じ列を両方の表に与えて到達可能な要約の組をすべて調べる。根では新しい答えが一意ならよい。子では前後と結合するため新しい要約が一意である必要がある。例えば 1110 と 0111 は共に3連席があり、4連席がない。右に1を足すと後者だけ4連席ができる。一意に決まらなければ子へ降り、葉で原本を読む。再読数は新しい判定に渡した葉の要素数で、旧表の参照や初回構築は別に数える。

## 4. 後から質問そのものを書く · #338

```csharp
Seen4 seen = Seen4.Read(triple); // ここで一度全席を読む
var later = Question4.Where(w => w.Count(true) >= 3);
bool any = seen.Any(later);      // true。原本を参照しない
```

[Patterns.cs](Patterns.cs) は4席の並び16種類をそれぞれ1ビットに対応させる。出現集合と受理集合が重なれば該当あり。問い合わせは固定幅4の存在判定に限り、位置や個数は返せない。[LowerBound.cs](LowerBound.cs) で長さ100万の実現可能な集合は5,529種類。異なる集合は差に含まれる1パターンを質問すれば区別できる。固定長符号の下限13ビットを詰めて復元できたが、全長対応の共有辞書が別に11,844バイト必要になる。

更新側の `Tracked4` は原本と16種類の出現回数を保つ。最後の一致が消えたかを判定するためで、[反例](PatternCheck.cs)では古い2バイトと変更付近の7席がすべて一致しても変更後の正解が分かれる。

## 適用条件

表は実行前に通常の C# で構築する。全入力で例外なく終了する純粋な関数、安定した値、観測したい差を表せる等価性が前提。例えば小数の桁数が必要なら観測に含める。純粋性の自動証明、一般の C# の書き換え、永続形式や外部副作用の保証は扱っていない。

[計測コード](Experiment.cs) はウォームアップ後5バッチの中央値と実行スレッドの割当を示す。全方式が同じ形の木を使い、未索引でも要約と表参照の欄を持つ。割当差だけでは索引に必要な情報量は決まらない。測定結果と逆効果の例は [#334](https://github.com/Immutive/Immutive/issues/334)・[#335](https://github.com/Immutive/Immutive/issues/335)・[#336](https://github.com/Immutive/Immutive/issues/336)・[#338](https://github.com/Immutive/Immutive/issues/338) に記録する。
