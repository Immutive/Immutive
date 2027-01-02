# C# と実装 DLL の振る舞いを調べる

[English](README.md) · [研究課題 #626](https://github.com/Immutive/Immutive/issues/626)

同じ変数を二つの参照引数に渡すと、更新後の値が返るか。呼び出し元の外部状態は変わるか。実行せずに、同じ要約から両方を調べられる。研究版の仮称は Immutive.SemanticsAnalysis。配布や製品登録は行わない。

[出力した要約の検査](report.ja.md#p4p7実装が返した要約の検査)では、独立した仕様と Z3 で照合できる。ソルバーの利用は試験時のみ。

[仮想呼出し先が不明なときの書込みの検査](#未解決の呼出しを残して作用を調べる)

## 使用例

.NET SDK 10.0.405 で [src](src/Immutive.SemanticsAnalysis.csproj) をプロジェクト参照し、[単独の利用例](checks/Checks.csproj) と同じ SDK の Roslyn を参照する。入力は正常に束縛された C# のコンパイル、または対応する実装 PE のバイト列。次のメソッドを含むコンパイルを `compilation` とする。

```csharp
static class Counter
{
    public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
}
static class Usage
{
    public static int F(int x) => Counter.Step(ref x, ref x);
}
```

```csharp
using Immutive.SemanticsAnalysis;

var session = new AnalysisSession(compilation);
var f = session.Analyze("Usage.F");
if (!f.Complete) { Console.WriteLine(f.Reason); return; }
Console.WriteLine(f.ExternalWrites); // Never
Console.WriteLine(f.Throws);         // May
Console.WriteLine(f.Evaluate([41]).ReturnValue); // 42
var safe = f.Verify(Property.ReturnsInputPlus,
    new Precondition(0, int.MinValue, int.MaxValue - 1), offset: 1);
Console.WriteLine(safe.Verdict); // Proved
var failure = f.Verify(Property.NoOverflow);
Console.WriteLine(failure.Counterexample!.Inputs[0]); // 2147483647

var step = session.Analyze("Counter.Step");
Console.WriteLine(step.Evaluate([41, 41], cells: [0, 0]).ReturnValue); // 42
Console.WriteLine(step.Evaluate([41, 41], cells: [0, 1]).ReturnValue); // 41
```

`Evaluate` は要約を指定した点で読む。複数の参照引数がある場合は同じ格納場所に同じ ID を渡す。異なる初期値を同じ場所に指定すると例外になる。実際の対応が分からなければ `Verify` で全対応を調べる。入力値、位置、引数番号は署名順で、添字は 0 から始まる。

加算と定数倍だけの unchecked 式では、係数と定数から折返しを含む全入力の関係を調べられる。上の `Usage` に `public static int Twice(int x) => unchecked(2 * x);` を加えた場合を示す。

```csharp
var twice = session.AnalyzeAffine("Usage.Twice");
if (!twice.Complete) { Console.WriteLine(twice.Reason); return; }
Console.WriteLine(twice.Evaluate([int.MinValue])); // 0
Console.WriteLine(twice.CoversAllInt32); // Refuted
```

偶数しか返らないため、全 Int32 値を取るという主張には反例がある。`AnalyzeAffine` は直線的な値引数の計算とその直接呼出しを対象とする。checked、条件分岐、参照の操作はこの問い合わせでは未確認になる。

同名のメソッドが複数あるときは `Counter.Step(ref int,ref int)` のように引数の型を指定する。曖昧な名前だけでは未確認。引数なしは `()` と書く。通常の非総称 static メソッドに限り、暗黙の型変換は行わない。

参照専用の入力や、型初期化の影響を除外できないメソッドは未確認とする。別の部分宣言にある decimal 定数も型初期化を伴い得る。名前にはメタデータの表記を使い、C# の識別子の先頭に付ける `@` は省く。

## ビット演算と桁あふれ

コンパイルとセッションを作る前に、上の `Counter` に次の処理を加える。一番下に立つビットを返し、参照先からそのビットを消す。

```csharp
public static ulong Take(ref ulong bits)
{
    ulong bit = bits & unchecked(0UL - bits);
    bits &= bits - 1;
    return bit;
}
```

```csharp
var take = session.AnalyzeWords("Counter.Take(ref ulong)");
if (!take.Complete) { Console.WriteLine(take.Reason); return; }
var sample = take.Evaluate<ulong>([12]);
Console.WriteLine(sample.ReturnValue); // 4
Console.WriteLine(sample.After[0]);    // 8
```

入力が零のとき、桁あふれの検査ありなら 2 番目の減算で書込み前に例外となる。検査なしなら零を書き、零を返す。`sample.Overflow` で区別する。`Evaluate<long>` は型が違うため失敗する。宣言どおり `ulong` を指定する。

`AnalyzeWords` は `int`、`uint`、`long`、`ulong` のいずれか 1 種で統一した署名を扱う。参照引数、加減算、ビット論理演算、比較、前方への分岐、同じ型での直接呼出しに対応する。異種の引数、乗算、後方分岐、対応しない変換は未確認。専用のキャッシュを使い、予算はほかの問い合わせと同じ設定に従う。`TryPrepareMethod` の対象は従来の Int32 解析だけ。

シフトは `<<`、`>>`、`>>>` に対応する。C# の int 定数でシフト量を指定でき、int のメソッドでは変数も使える。C# では下位 5 または 6 桁を使い、IL では量が幅の範囲内と確認できる場合に限る。算術右シフトは負の無限大の方向へ丸めるので `-33 >> 5` は `-2` になる。[シフトの規則と UTF-16 の置換例](shifts.ja.md)を参照。

除算と剰余では、除数が式のグラフ上で正の 2 冪の定数と確認できる場合に対応する。符号付きの商は零方向へ丸める。`-33 / 32` は `-1`、`-33 % 32` も `-1` になる。零、負の定数、値が決まらない除数は未確認。[適用範囲と独立検査](division.ja.md)を参照。

`WordSummary.Nodes` は順序付きの式のグラフ。各出口には参照先の対応と、すべて成立する必要がある条件がある。条件に合う入力がない出口もあり得るため、出口の個数から頻度を推論しない。`After` は参照先の最終値と、値引数の入口の値を示す。[独立検証の手順](words.ja.md)を参照。

## 全入力での比較と反例

上の `take` と、桁あふれの検査を有効にした同じソースから作った `checkedTake` を比較する。例外が起き得る場合の入力と、起きない場合の入力をそれぞれ取得できる。

```csharp
var checkedTake = new AnalysisSession(compilation.WithOptions(
    compilation.Options.WithOverflowChecks(true))).AnalyzeWords("Counter.Take(ref ulong)");
var overflow = checkedTake.Classify(WordEvent.Overflow);
Console.WriteLine(overflow.Frequency); // May
var change = take.Compare(checkedTake);
if (change.Counterexample is { } input)
{
    Console.WriteLine(input.InputBits[0]);                     // 0
    Console.WriteLine(input.Replay<ulong>(checkedTake).Overflow); // True
}
var odd = new WordDomain([new WordMask(0, 1, 1)]);
Console.WriteLine(take.Compare(checkedTake, domain: odd).Verdict); // Proved
```

各条件は `(入力 & Mask) == Bits` を表す。セルの指定を省くと、すべての有効な別名関係を調べる。既定の観測は戻り値・例外・外部状態と、外部の読書きの順序。`Observe` で絞れる。未確認なら `Reason` を調べる。根拠には入力条件と比較した両要約が残る。[判定の意味と計測](decisions.ja.md)を参照。

## 安全に置き換えられる入力を求める

入力条件が分からない場合は、条件に使える引数を一つ指定する。他の引数に何を渡しても、同じ観測結果になる値の集合を求める。

```csharp
var allowed = take.SubstitutionCondition(checkedTake, parameter: 0);
if (!allowed.Complete) { Console.WriteLine(allowed.Reason); return; }
Console.WriteLine(allowed.Count);         // 18446744073709551615
Console.WriteLine(allowed.Accepts(0UL));  // False
Console.WriteLine(allowed.Accepts(12UL)); // True
```

この例の条件は零以外の全入力。外部の最終値だけを見ると零も含む。実装や設定を更新したら両方の要約を取得し直す。[丸め幅の導出と編集後の検査](conditions.ja.md)を参照。

## 型初期化の完了を別途確認できる場合

通常は型初期化の影響を除外できないメソッドを未確認とする。対象の型の初期化が呼出し前に正常完了したことを別途確認できる場合は、実装 DLL だけのセッションで、呼出しを含まない本体に限って調べられる。

ここでは SDK 10.0.405 の `DotnetTools/dotnet-format/Microsoft.Build.dll` のバイト列を `image` とする。

```csharp
var il = new AnalysisSession(implementation: image);
var leaf = il.AnalyzeWordsAfterInitialization("Microsoft.Build.Evaluation.IntrinsicFunctions.Add(long,long)");
if (!leaf.Complete) { Console.WriteLine(leaf.Reason); return; }
Console.WriteLine(leaf.RequiredInitialization);
var writes = leaf.Classify(WordEvent.ExternalWrite);
Console.WriteLine(writes.Frequency);
```

この API は初期化成功を仮定する。初期化の作用・例外や、実際に呼び出せるかは判定しない。比較の両側で必要な前提は `Evidence.RequiredInitializations` から取得できる。前提を満たせないときに診断を消したり、置換を許可したりしないこと。[仕様、負例、適用範囲](initialization.ja.md)を参照。

## ループの終了を入力ごとに調べる

次のクラスを含む C# コンパイルを `compilation` とする。符号を保って右にずらすと負数は零にならない。カウンターの加算は桁あふれを検査しない設定を使う。

```csharp
static class Loops
{
    public static int Shift(int x)
    {
        int n = 0;
        while (0 != (x >>= 1)) { n++; }
        return n;
    }
}
```

```csharp
var ends = new AnalysisSession(compilation).AnalyzeTermination("Loops.Shift");
if (!ends.Complete) throw new InvalidOperationException(ends.Reason);
Console.WriteLine(ends.Classify(4));                       // Return
Console.WriteLine(ends.Classify(-1));                      // Diverge
Console.WriteLine(ends.Count(TerminationKind.Diverge));    // 2147483648
Console.WriteLine(ends.BackwardJumpBound);                 // 30
```

`AnalyzeTermination` は、単一の int 値引数を受け取る静的 int メソッドで、正常終了・桁あふれ例外・非終了を区別する。ほかのメソッドの呼出し、未解決の初期化、後方分岐に残る評価スタックは未対応。予算切れでは `Complete` が偽になり、分類や個数は取得できない。

`Condition(kind)` でその区分に属する入力を判定でき、`TryGetExample(out int input)` で一例を得られる。`BackwardJumpBound` は有限の実行について解析表現の後方ジャンプ回数を抑える上界。有限の実行がない場合と未確認では null になる。実行時間やソースの反復回数とは区別する。戻り値の計算は別の問い合わせになる。[適用範囲と独立検証](termination.ja.md)を参照。

## 整数の規則を満たす入力を求める

次のメソッドを含むコンパイルを調べる。

```csharp
static class Orders
{
    public static bool Registered(long id) => id > 0;
}
```

```csharp
var rule = new AnalysisSession(compilation).AnalyzePredicate("Orders.Registered(long)");
if (!rule.Complete) { Console.WriteLine(rule.Reason); return; }
Console.WriteLine(rule.Count(PredicateOutcome.True));          // 9223372036854775807
Console.WriteLine(rule.Classify(0L));                          // False
var accepts = rule.Condition(PredicateOutcome.True);
Console.WriteLine(accepts.Contains(1L));                       // True
Console.WriteLine(rule.Count(PredicateOutcome.Overflow));      // 0
```

`AnalyzePredicate` は `int`、`uint`、`long`、`ulong` のいずれか一つを値で受け取り `bool` を返す、ループや呼出しのない静的メソッドが対象。短絡評価を反映し、真・偽と桁あふれ例外を分ける。入力と同じ型で `accepts.TryGetExample(out long example)` を使うと一例を得られる。個数には 2^64 も表現できる `UInt128` を使う。未確認の場合は条件を取得できない。

IL 単独の `AnalyzePredicateAfterInitialization` は、宣言型の初期化が入口より前に成功したと仮定する。条件や例を渡すときは `RequiredInitialization` も伝える。[Invariants と SDK での検証](predicates.ja.md)を参照。

## 未解決の呼出しを残して作用を調べる

仮想呼出しの相手が分からなくても、その直前までに書き込むか、どの候補なら呼出しを含めて書込みがないかを調べられる。対象は初期化済みの環境で実行される、信頼できる逐次の実装 IL。フィールド・配列・間接参照の明示的な読書きを観測する。割当やランタイムの暗黙の処理は範囲外。次を `Input.dll` にコンパイルする。

```csharp
public abstract class Base { public abstract int M(); }
public sealed class Zero : Base { public override int M() => 0; }
public sealed class Reader : Base { public int X; public override int M() => X; }
public sealed class Writer : Base { public int X; public override int M() => ++X; }
public sealed class Relay(Base target) : Base { public override int M() => target.M(); }
public static class C
{
    public static int Select(Base b) => b.M();
    public static int Count(int[] a) => a.Length;
}
```

別の .NET 10 コンソールから、暗黙の using を有効にして調べる。例では同一画像の大域名前空間でメソッド名が型ごとに一意なので、その定義トークンを使える。

```csharp
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;

byte[] image = File.ReadAllBytes("Input.dll");
using var pe = new PEReader(new MemoryStream(image, writable: false));
var md = pe.GetMetadataReader();
int Id(string type, string name)
{
    var t = md.TypeDefinitions.Select(md.GetTypeDefinition)
        .Single(x => x.Namespace.IsNil && md.StringComparer.Equals(x.Name, type));
    return MetadataTokens.GetToken(t.GetMethods().Single(h =>
        md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
}

var session = new AnalysisSession(implementation: image);
var call = session.AnalyzeStorageEffects(Id("C", "Select"));
if (!call.Complete)
{
    Console.WriteLine(call.Reason);
    return;
}
Console.WriteLine(call.ExecutionAssumptions);
Console.WriteLine($"{call.NoWriteInBody} {call.NoWriteBeforeGap} {call.NoWrite}");
var gap = call.Gaps.Single();
var zero = session.AnalyzeStorageEffects(Id("Zero", "M"));
var reader = session.AnalyzeStorageEffects(Id("Reader", "M"));
var condition = call.AssumingTargets(
    new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
    {
        [gap] = [zero, reader]
    });
Console.WriteLine($"{condition.NoReadWhenCovered} {condition.NoWriteWhenCovered}");
```

実行の前提に続いて `Proved Proved Unknown` と出る。呼出し元の命令にも最初の未解決の転送までにも書込みはない。呼出しを含む全体は未確認。次の行は `Unknown Proved`。毎回の呼出しで実際の処理を Zero または Reader の本体で尽くせると仮定すると、読取りの不在は未確認でも書込みの不在は保証できる。Writer を候補に加えると後者も未確認になる。

`Complete` でも未解決の転送が `Gaps` に残る。候補がすべてを覆う根拠は利用者が別途確かめる。条件は `RequiredTargets` に残り、元の結果は変わらない。予算切れは `Reason` と `Unknown` で返る。自分の本体だけを調べるなら、最初から `AnalyzeLocalStorageEffects` を選ぶ。未解決の位置が変わるので接頭辞の範囲も変わる。[保証の定義と検査](heap.ja.md#未解決の呼出しを残して作用を調べる)

`Relay` を含む候補を部分的に与えて、次に確かめるべき位置を求める。同じ例の末尾に続ける。

```csharp
var relay = session.AnalyzeStorageEffects(Id("Relay", "M"));
var inner = relay.Gaps.Single();
var graph = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
{
    [gap] = [zero, relay]
};
var partial = call.ComposeTargets(graph);
Console.WriteLine($"{partial.RemainingGaps.Length} {partial.NoWriteWhenCovered} {partial.NoWriteAssumingNoRemainingWrites}");
graph[inner] = [reader, relay];
var linked = call.ComposeTargets(graph);
Console.WriteLine($"{linked.RemainingGaps.Length} {linked.NoWriteWhenCovered} {linked.NoWrite}");
```

`1 Unknown Proved` のときは Relay の内部の転送が1か所残る。候補の被覆に加えて、そこでの書込みの不在も仮定する必要がある。次の `0 Proved Unknown` では、内部の転送先も毎回 Reader と Relay で尽くせると仮定して書込みを除外できる。再帰が止まることや実際に候補が揃うことは未確認。以前の結果は変わらない。

`AssumingTargets` は全位置に1段分を与える。`ComposeTargets` は同じ画像の部分的な対応表をたどり、到達した対応だけを使う。キーは位置全体で区別する。省略した位置は保留し、空の候補は拒否する。予算が小さい場合は `Complete` を確かめてから位置と候補を取り出す。[条件と検査](heap.ja.md#転送の条件を部分的に合成する)

### 全体の読書きだけが必要な場合

最初の照会を `session.AnalyzeStorageAbsence(Id("C", "Select"), new(256))` にすると、全体の `NoRead` と `NoWrite` に必要な範囲で呼出しをたどる。この例では両方とも `Unknown`。同じ作業上限での2判定は `AnalyzeStorageEffects` と一致する。実時間の制限とキャンセルは別に扱う。

既知の呼出しも `UnexpandedCall` として残ることがある。転送前の範囲、必要な仮定、完了状態、費用は変わり得る。これらを詳しく調べる場合は `AnalyzeStorageEffects` を使う。[予算の境界と比較](heap.ja.md#全体の読書きだけを一回の走査で調べる)

### 自分の本体の書込みに必要な呼出しを絞る

同じ入力画像の `C` に次のメソッドを追加してビルドする。

```csharp
public static void Save(Base b, int[] a) => a[0] = b.M();
```

上の `session` で次を調べる。

```csharp
var save = session.AnalyzeLocalStorageEffects(Id("C", "Save"));
var flow = save.AnalyzeBodyFlow(new(256));
if (flow.Write.NoAccessBeforeCall == Verdict.Proved)
    foreach (var site in flow.Write.FirstReturns)
        Console.WriteLine($"IL_{site.Offset:X4}");
```

自本体の配列書込みには `b.M()` の正常復帰が必要で、候補にその位置が1つ出る。呼出し先が例外で終わる前の書込みは別の問。複数なら少なくとも1か所、空なら自本体に書込みがない。未確認では位置を取得できない。[条件と費用](heap.ja.md#呼出し元の操作に必要な正常復帰を位置で調べる)

### 読取りが成功する入力を一つ求める

上の例で、配列の長さを読む処理を調べる。要約と反例探索に合わせて256単位を用意し、要約を作った残りだけを探索に渡す。

```csharp
const int limit = 256;
var count = session.AnalyzeStorageAbsence(Id("C", "Count"), new(limit));
if (count.Complete && count.Work < limit)
{
    var first = count.CheckFirstAccess(new(limit - (int)count.Work));
    Console.WriteLine($"{first.NoRead} {first.NoWrite} {first.Witness?.Site.Offset}");
}
```

Release の例では `Refuted Proved 1`。長さ1の配列を渡すと IL の位置1で長さの読取りが成功する。`Witness` に入力と命令位置の列が残る。指定本体への直接の入口に限り、アプリからの到達は未確認。探索に失敗した場合は元の判定を保ち、`Reason` に理由が残る。記録上の作業量は `count.Work + first.Work`。予算切れでは最後に拒否した課金を含む。 [根拠と検査](heap.ja.md#最初の操作が成功する入力から不在を反証する)

同じ論理予算で通常の照会が完了する場合、軽量な照会でも自本体の判定と残予算で見つかる反例を維持できる。要約が未完なら `count.Reason` を確認する。反例探索の予算が尽きても元の要約は使える。[保証の範囲と比較](heap.ja.md#保留する位置の二重転記を省いて反例の予算を残す)

`static int? First(int[] a, int i) => a[i];` でも同じ照会で読取りを反証できる。引数は長さ1の配列とゼロの2個。戻り値を作る前に読取りが成功する。[型と予算の条件](heap.ja.md#戻り型の検査と反例の入力構成を分ける)

`first.Witness?.Arguments` は署名の明示引数順に並ぶ。たとえば `void Put(int? x) { item = x; throw null; }` では例外までに書込みが成功する。証人の `StorageInput.DefaultValue` は、宣言型どおりにゼロ初期化したボックス化前の値を渡す指定。`List<int>` などの構築参照型には `StorageInput.Null` を渡す。[引数の条件](heap.ja.md#値渡し引数の初期値と参照を区別する)

証人の再生では `first.Witness?.Receiver` を確認する。証人があり、受け手が null なら静的メソッド。`ExactObject` は指定の型の非 null の物体、`LocalAddress` はゼロ初期化した専用の構造体ローカルの管理アドレスを表す。後者ではコンストラクターを呼ばず、ボックス化もしない。`ReceiverType` だけでは区別できない。[受け手の条件](heap.ja.md#直接入口の受け手と保存場所を区別する)

### 呼出しをまたいで最初の操作を確かめる

先ほどの `C` に `public static int LengthOf(int[] a) => Count(a);` を加えて再ビルドする。`LengthOf` の本体だけを調べると読取りはない。呼出しを含めると同じ配列が `Count` に渡り、長さを読み取れる。

```csharp
var wrapper = session.AnalyzeLocalStorageEffects(Id("C", "LengthOf"));
var trace = wrapper.CheckFirstAccessAcrossCalls(new(256));
Console.WriteLine($"{wrapper.NoReadInBody} {trace.NoRead}");
if (trace.Witness is { } hit)
    foreach (var step in hit.Path)
        Console.WriteLine($"{step.MethodToken:X8} IL_{step.Offset:X4}");
```

出力の先頭行は `Proved Refuted`。経路には呼出し先の命令も入り、受け手と引数は入口のもの。探索失敗時は `Reason` と `StoppedAt` を確認する。呼出しを含む判定は元のまま残る。[仮定と範囲](heap.ja.md#実引数を渡して呼出しをまたぐ反例を求める)

### 抽象クラスに実装された本体を調べる

`Input.dll` に次の型を加える。派生型が上書きしていても、ここでの問いは `Document.Read` の本体に直接入った場合の読取り。

```csharp
public abstract class Document
{
    protected int revision;
    public virtual int Read() => revision;
}
public sealed class Invoice : Document { public override int Read() => 0; }
```

同じセッションで一度だけ受け手を準備する。

```csharp
var receivers = session.PrepareStorageReceivers();
var read = session.AnalyzeLocalStorageEffects(Id("Document", "Read"));
var attempt = receivers.CheckFirstAccessAcrossCalls(read, new(256));
Console.WriteLine($"{attempt.NoRead} {attempt.Witness?.ReceiverType:X8}");
```

出力は `Refuted` と選択した `Invoice` の型トークン。仮想呼出しでこの本体が選ばれる保証はない。同じ画像の複数の要約で索引を共有できる。準備費は `receivers.Work`、未完の理由は `receivers.Reason` で確認する。[範囲と再利用](heap.ja.md#直接入口の受け手を画像単位で準備する)

### 入力を作らずに最初の操作を調べる

先ほどの `C.Count` について、どの引数の非 null が長さの読取りに十分かを知りたいとする。

```csharp
var entry = session.AnalyzeEntryAccess(Id("C", "Count"), new(8));
if (entry.Required is { } access)
    Console.WriteLine($"{entry.UnderCondition} {access.Condition} {access.Parameter} {access.Site.Access}");
else
    Console.WriteLine(entry.Reason);
```

出力は `Proved NonNullArray 0 Read`。有効な直接入口で第0引数が非 null 配列なら、最初の操作として長さを読める。この条件に合う入力が実在するかは別の問。配列の具体例が必要なら `CheckFirstAccess` が使える。既に要約があれば `count.AnalyzeEntryAccess()` でも条件を取得できる。[前提、反例との違い、予算](heap.ja.md#入力の存在とは別に最初の操作を保証する)

### 総称型から呼出し先の候補を探す

次の型を `Input.dll` に追加する。long を受け取る方はフィールドに書き込み、int を受け取る方は読み取る。

```csharp
public sealed class Shelf<T>(T item)
{
    private T value = item;
    public T Pick(int index) => value;
    public T Pick(long index) => value = default!;
}
public static class Catalog
{
    public static string First(Shelf<string> shelf) => shelf.Pick(0);
}
```

同じセッションを使い、`First` の呼出しと一致する宣言を調べる。

```csharp
var firstItem = session.AnalyzeStorageEffects(Id("Catalog", "First"));
var position = firstItem.Gaps.Single();
var lookup = firstItem.FindLocalTarget(position);
if (lookup.CandidateToken is int token)
{
    var pick = session.AnalyzeStorageEffects(token);
    var result = firstItem.AssumingTargets(
        new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
        {
            [position] = [pick]
        });
    Console.WriteLine($"{result.NoWrite} {result.NoWriteWhenCovered}");
}
else
    Console.WriteLine(lookup.Reason);
```

出力は `Unknown Proved`。一致した宣言は `Pick(int)`。既に示した実行の前提に加え、この本体がすべての訪問を覆うと仮定すると書込みがない。実際の束縛、型制約の充足、到達可能性は未確認。一般の入力では `firstItem.Complete` を確かめてから `Gaps` で位置を選ぶ。候補が得られないときはその転送を保留する。[照合規則と限界](heap.ja.md#総称型の宣言から合成の候補を求める)

### 格納された CIL のみを明示して調べる

既定の解析は ReadyToRun の画像を保留する。画像のバイト列を変えず、格納された CIL の処理に限って調べる場合は `StoredILSession` を使う。以下の番号は[検査対象の HTTP 画像](checks/StoredILChecks.cs)に固有。

```csharp
var stored = new StoredILSession(image);
var body = stored.AnalyzeStorageAbsence(0x0600001E, new(10));
var check = body.CheckFirstAccess(new(6));
Console.WriteLine($"{body.CodeModel} {check.NoRead} {check.NoWrite} {check.Witness?.Site.Offset}");
```

結果は `StoredIL Refuted Proved 1`。復帰前の位置1でフィールドを読める。実行時のコード選択、フォールバック、ネイティブコードの振る舞いは未確認。同じ画像と観測モデルの要約を合成する。[前提と実測](heap.ja.md#格納された-cil-のみを明示して調べる)

## 署名でメソッドを指定する

同じ名前で箱と配列のどちらにも書けるメソッドを、実装 DLL から調べる。`image` は次のソースをコンパイルした実装アセンブリのバイト列。対象の初期化子や本体は実行しない。

```csharp
namespace N;
public sealed class Cell { public int Value; }
public static class Op
{
    public static int Put(Cell c, int value) { c.Value = value; return c.Value; }
    public static int Put(int[] a, int value) { a[0] = value; return a[0]; }
}
```

```csharp
using Immutive.SemanticsAnalysis;

var session = new AnalysisSession(implementation: image);
Console.WriteLine(session.AnalyzeHeap("N.Op.Put").Complete);  // False
const string target = "N.Op.Put(N.Cell,int)";
var binding = session.BindHeapMethod(target);
if (!binding.Complete) { Console.WriteLine(binding.Reason); return; }
var put = session.AnalyzeHeap(target);
if (!put.Complete) { Console.WriteLine(put.Reason); return; }
Console.WriteLine(put.DefinitionToken == binding.DefinitionToken); // True
var input = new HeapState().Object(1, "N.Cell").Field(1, "Value", HeapValue.Int(0));
var result = put.Evaluate(input, HeapValue.Ref(1), HeapValue.Int(42));
if (result.Outcome != HeapOutcome.Returned) { Console.WriteLine(result.Outcome); return; }
Console.WriteLine(result.After.Field(1, "Value"));  // 42
```

`BindHeapMethod` は DLL 内で宣言を特定できたかを答える。トークンはその画像の中でだけ有効で、比較するときは `Version` と組にする。`AnalyzeHeap` はソースにも同じ形式を使える。通常の静的メソッドで `int`、`ref int`、`int[]`、名前空間を含むクラス名を指定する。引数なしは `()`。型推論や暗黙変換は行わない。成功時の `Method` と依存は、名前だけで尋ねた場合も引数型を含む。

宣言型に型初期化子があり、呼出し前の成功を別途保証できる場合だけ、IL 単独のセッションで `AnalyzeHeapAfterInitialization(target)` を使う。静的領域はその時点の状態を与え、結論を使うときは `RequiredInitialization` も伝える。他の型やモジュールの初期化まで成功したとは仮定しない。[選択と意味の違い](heap.ja.md#宣言の選択と型初期化の前提)を参照。

## 受け手を指定する

次の宣言だけを含む別のコンパイルを使う。呼出しの受け手には引数0を使い、選択時に `this` を付ける。同じ引数列をとる静的メソッドと区別できる。

```csharp
class Counter
{
    public int Value;
    public int Set(int n) { Value = n; return Value; }
    public static int Set(Counter unused, int n) => n;
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var set = session.AnalyzeHeap("Counter.Set(this Counter,int)");
var other = session.AnalyzeHeap("Counter.Set(Counter,int)");
if (!set.Complete || !other.Complete) return;
var state = new HeapState().Object(1, "Counter").Field(1, "Value", Int(0));
var answer = set.Evaluate(state, Ref(1), Int(7));
Console.WriteLine(set.IsInstance);                                     // True
Console.WriteLine(answer.After.Int32Field(1, "Value"));                // 7
Console.WriteLine(set.Evaluate(state, Null, Int(7)).Exception);         // NullReferenceException
Console.WriteLine(other.Evaluate(state, Null, Int(7)).Outcome);         // Returned
```

直接指定した入口は、全ての引数が評価済みの状態で受け手を null 検査する。引数を評価する途中の作用と例外も必要なら、呼出し元を解析する。IL の `callvirt` は対象が非仮想のときだけ扱う。[評価順と SDK の測定](heap.ja.md#非仮想インスタンス呼出し)

## 継承したフィールドを読み分ける

別のコンパイルに次の二つのクラスを入れる。派生型の物体で、基底の getter が読んだ場所と派生型の同名フィールドを区別できる。

```csharp
class Parent
{
    public int Value;
    public int Read => Value;
}
class Child : Parent
{
    public new int Value;
    public int Sum => Read + Value;
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var sum = session.AnalyzeHeap("Child.get_Sum(this Child)");
if (!sum.Complete) { Console.WriteLine(sum.Reason); return; }
var state = new HeapState().Object(1, "Child")
    .Field(1, "Parent.Value", Int(10)).Field(1, "Value", Int(3));
var result = sum.Evaluate(state, Ref(1));
Console.WriteLine(result.ReturnValue);   // 13
foreach (var access in result.Effects)
    Console.WriteLine(access.Location.Name);  // Parent.Value, Value
```

実行時型自身の宣言は単純名、継承したフィールドは隠蔽の有無にかかわらず名前空間を含む宣言型とフィールド名を使う。非総称クラスの継承を扱う。点評価で使用できる派生型は結合した要約で検査した型に限る。引数のない非仮想インスタンス getter は実際の本体を解析する。自動実装では [Roslyn で格納場所を確認する](#自動実装プロパティの現在値を調べる)。派生型の構築は未対応。[前提と検査](heap.ja.md#継承と非仮想プロパティ)

## 別の実装 DLL から継承したフィールドを読む

SDK 10.0.405 の `DotnetTools/dotnet-format` にある `Microsoft.CodeAnalysis.CSharp.dll` と `Microsoft.CodeAnalysis.dll` のバイト列を順に `csharp` と `common` に渡す。構文ノードの親を取得するとき、外部の状態を書き換える可能性を調べる。次に、返る物体と読み出し元を特定する。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string owner = "Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode";
const string block = "Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax";
var parent = il.AnalyzeHeapOn($"{owner}.get_Parent(this {owner})", block);
if (!parent.Complete) { Console.WriteLine(parent.Reason); return; }

Console.WriteLine(parent.AnalyzeEffects().NoExternalWrite); // Proved
var state = new HeapState().Object(1, block).Object(2, block)
    .Field(1, "Microsoft.CodeAnalysis.SyntaxNode._parent", Ref(2));
var r = parent.Evaluate(state, Ref(1));
if (r.Outcome != HeapOutcome.Returned) { Console.WriteLine(r.Outcome); return; }
Console.WriteLine(r.ReturnValue == Ref(2)); // True
Console.WriteLine(r.ReturnDependencies[0].Name); // Microsoft.CodeAnalysis.SyntaxNode._parent
```

IL 解析が依存先の公開基底型と公開の非仮想 getter を照合する。ホストの DLL を探索せず、対象を実行しない。依存先の欠落、型名の衝突、署名の不一致があればこの問いは未確認になる。`Update` でも両方の画像を指定する。片方が変わると結合した IL 要約は失効する。[成立条件と SDK の検証](heap.ja.md#別の実装画像を結合する)

## ヒープを決める前に戻り値と最初の例外を調べる

同じ二つの実装 DLL を使う。フィールド宣言を求めるメソッドは親を2回たどる。どの場所の値を返し、途中でどの読取りまで成功するかを、入力の物体や別名を列挙せずに取り出せる。

```csharp
using Immutive.SemanticsAnalysis;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string ns = "Microsoft.CodeAnalysis.CSharp.";
var method = il.AnalyzeHeapAssumingInitializedTypes(
    ns + "Symbols.SourceMemberFieldSymbolFromDeclarator.GetFieldDeclaration(" +
    ns + "CSharpSyntaxNode)");
var paths = method.AnalyzeReadPaths();
if (!paths.Complete) { Console.WriteLine(paths.Reason); return; }
foreach (var type in paths.RequiredInitializations)
    Console.WriteLine(type.TypeName);
Console.WriteLine(paths.ReturnPath.Argument); // 0
foreach (var field in paths.ReturnPath.Fields)
    Console.WriteLine($"{field.DeclaringType}.{field.Name}");
foreach (var check in paths.Conditions)
    Console.WriteLine($"{check.ReadsBefore} {check.Exception} {check.TargetType}");
```

`Symbol` の初期化成功が前提。正常終了時には引数0から `SyntaxNode._parent` を2回たどった値が返る。各条件は順に調べる。`TargetType` が null なら値は非 null である必要がある。型名があれば null またはその型に代入可能な値が通る。最初に失敗した条件の `ReadsBefore` 件だけ `Reads` の先頭から読取りが起きる。親が null なら1回読み、次の呼出しで例外になる。直線的な読取りとその呼出しが対象。[成立条件と測定](heap.ja.md#未知のヒープで読取り経路を求める)

## 内部型を使う処理の前提を調べる

同じ二つの実装 DLLで、名前とコロンを結び付ける構文ノードの名前を読む。基底の GreenNode は別のアセンブリの内部型。依存先の `InternalsVisibleTo` が呼出し元を指定していることを解析時に確認する。次の評価は、表示される2型の初期化がともに成功した後の状態を仮定する。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string prefix = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
const string owner = prefix + "NameColonSyntax";
var name = il.AnalyzeHeapAssumingInitializedTypes($"{owner}.get_Name(this {owner})");
if (!name.Complete) { Console.WriteLine(name.Reason); return; }
foreach (var type in name.RequiredInitializations)
    Console.WriteLine(type.TypeName);
var input = new HeapState().Object(1, owner).Object(2, prefix + "IdentifierNameSyntax")
    .Field(1, "name", Ref(2));
Console.WriteLine(name.Evaluate(input, Ref(1)).ReturnValue == Ref(2)); // True
```

指定できるのは、許可を宣言した側と受ける側の両方が無署名で単純名が一致する場合か、単純名と完全な公開鍵が一致する場合。許可は private に及ばない。実装の信頼性や初期化成功を解析からは保証しない。[照合の範囲と検査](heap.ja.md#内部型とアクセス許可)

## 抽象型のフィールドで具体的な物体を追う

同じ二つの実装 DLL で `QualifiedNameSyntax.Right` を調べる。戻りの宣言型は抽象クラス `SimpleNameSyntax`。ここでは格納された参照が具体的な `IdentifierNameSyntax` を指す。点評価に必要な型を `runtimeTypes` で指定する。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
const string owner = ns + "QualifiedNameSyntax";
const string leaf = ns + "IdentifierNameSyntax";
var right = il.AnalyzeHeapAssumingInitializedTypes(
    $"{owner}.get_Right(this {owner})", runtimeTypes: [leaf]);
if (!right.Complete) { Console.WriteLine(right.Reason); return; }
foreach (var type in right.RequiredInitializations)
    Console.WriteLine(type.TypeName);

var state = new HeapState().Object(1, owner).Object(2, leaf).Field(1, "right", Ref(2));
var point = right.Evaluate(state, Ref(1));
if (!point.Complete) { Console.WriteLine(point.Reason); return; }
Console.WriteLine(point.ReturnValue == Ref(2)); // True
```

表示された型が正常に初期化済みの状態を仮定する。追加するのは呼出し側の実装に定義された具象クラス。利用可能な型の根拠が増え、他の型を排除する条件は付かない。追加した型や基底型にも初期化の前提が要ることがある。型情報不足は未確認のまま。`AnalyzeHeapOn` の受け手は引き続き指定した実行時型に限る。[検査と再利用の範囲](heap.ja.md#実行時型の根拠を追加する)

## 別のメソッドに渡した位置を追う

SDK 10.0.405 の `Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll` のバイト列を `json` とする。`ProcessLineFeed` が文字位置を一つ進めた後で `OnNewLine` を呼ぶ。更新された行頭の位置と、その値の由来を同じ結果から調べる。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: json);
const string type = "Newtonsoft.Json.JsonTextReader";
var feed = il.AnalyzeHeap($"{type}.ProcessLineFeed(this {type})");
var state = new HeapState().Object(1, type)
    .Field(1, "_charPos", Int(41)).Field(1, "_lineNumber", Int(7));
var result = feed.Evaluate(state, Ref(1));
if (result.Outcome != HeapOutcome.Returned)
{
    Console.WriteLine(result.Reason ?? result.Exception);
    return;
}
Console.WriteLine(result.After.Int32Field(1, "_lineStartPos")); // 42
Console.WriteLine(result.After.Int32Field(1, "_lineNumber"));   // 8
Console.WriteLine(result.Effects[^1].DataDependencies.Single().Name); // _charPos
```

実装 IL の順に、更新後の位置を読み直して呼出し先に渡す。完全信頼の標準環境と型の正しい入力を前提とする。`mscorlib` は指定の参照先の基本型に限る。ライブラリ全体の挙動やランタイム間の等価性は未確認。[照合条件と実測](heap.ja.md#標準型の参照先と全画像のプロパティ)

## 文字列がどのフィールドから来たか調べる

同じ `json` でプロパティ名の出所を調べる。`String(2)` で物体2を文字列として宣言し、フィールドにその参照を置く。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(implementation: json);
const string owner = "Newtonsoft.Json.Serialization.JsonProperty";
var name = session.AnalyzeHeap($"{owner}.get_PropertyName(this {owner})");
var state = new HeapState().Object(1, owner).String(2)
    .Field(1, "_propertyName", Ref(2));
var result = name.Evaluate(state, Ref(1));
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.ReturnValue == Ref(2)); // True
Console.WriteLine(result.ReturnDependencies.Single().Name); // _propertyName
```

メソッドの署名では `string` と書く。異なる物体が同じ内容を持つこともある。C# の文字列と null の比較は扱える。内容の比較や文字列リテラルは未確認になる。[検査と前提](heap.ja.md#文字列の参照を追跡する)

## 派生型を選ぶ前に継承する処理を調べる

SDK 10.0.405 の `DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll` のバイト列を `common` とする。抽象クラスの非仮想 getter が返すフィールドを先に調べ、次に2種類の受け手で値を確かめる。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

const string region = "Microsoft.Cci.ExceptionHandlerRegion";
const string key = region + ".get_TryStartOffset(this " + region + ")";
var session = new AnalysisSession(implementation: common);
var declaration = session.AnalyzeHeap(key);
var path = declaration.AnalyzeReadPaths();
if (!path.Complete) { Console.WriteLine(path.Reason); return; }
Console.WriteLine(path.ReturnPath.Fields.Single().Name); // <TryStartOffset>k__BackingField

const string first = region + "Finally", second = region + "Fault";
const string field = region + ".<TryStartOffset>k__BackingField";
var state = new HeapState().Object(1, first).Object(2, second)
    .Field(1, field, Int(7)).Field(2, field, Int(23));
var withTypes = session.AnalyzeHeap(key, runtimeTypes: [first, second]);
Console.WriteLine(withTypes.Evaluate(state, Ref(1)).ReturnValue == Int(7));  // True
Console.WriteLine(withTypes.Evaluate(state, Ref(2)).ReturnValue == Int(23)); // True
```

`AnalyzeHeap` はセレクターで指定した宣言を扱う。翻訳できても、具体的な派生型が存在するとは限らない。抽象クラスそのものの物体や型の根拠が不足する入力は点評価で未確認になる。受け手を1型に限定するときは `AnalyzeHeapOn` を使う。[宣言と入力の区別](heap.ja.md#抽象クラスの非仮想宣言を解析する)

## 自動実装プロパティの現在値を調べる

次の自己完結した例では、`Count` の読取り経路から格納場所を取得する。初期値は99だが、問い合わせ時の値は17とする。

```csharp
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

var tree = CSharpSyntaxTree.ParseText("class Item { public int Count { get; set; } = 99; }");
var source = CSharpCompilation.Create("Items", [tree],
    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var getter = new AnalysisSession(source).AnalyzeHeap("Item.get_Count(this Item)");
var paths = getter.AnalyzeReadPaths();
if (!paths.Complete) throw new InvalidOperationException(paths.Reason);
var field = paths.ReturnPath.Fields.Single();
var input = new HeapState().Object(1, "Item").Field(1, field.Name, Int(17));
var result = getter.Evaluate(input, Ref(1));
Console.WriteLine(result.ReturnValue == Int(17)); // True
Console.WriteLine(getter.Evaluate(input, Null).Exception); // NullReferenceException
```

同じ型が宣言したフィールドなので `field.Name` を使える。継承した場合は宣言型も付ける。getter を読むときに初期化子を再実行しない。格納場所が入力にない場合、値は未確認になる。[対応範囲と検査](heap.ja.md#ソースの自動実装プロパティを読む)

## 数値がどこから来るかを調べる

`Plot.Left` が読むフィールドと、途中の null でどこまで読めるかを調べる。数値そのものやヒープの形状は、読取り経路の取得に不要。

```csharp
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

var tree = CSharpSyntaxTree.ParseText("""
    class Range { public double Start { get; } }
    class Plot { public Range Window; public double Left => Window.Start; }
    """);
var source = CSharpCompilation.Create("Charts", [tree],
    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var left = new AnalysisSession(source).AnalyzeHeap("Plot.get_Left(this Plot)");
var paths = left.AnalyzeReadPaths();
if (!paths.Complete) throw new InvalidOperationException(paths.Reason);
Console.WriteLine(left.ResultType);                         // double
Console.WriteLine(paths.Reads.Length);                      // 2
Console.WriteLine(paths.Conditions.Last().ReadsBefore);     // 1
Console.WriteLine(left.AnalyzeEffects().NoExternalWrite);   // Proved
var input = new HeapState().Object(1, "Plot").Field(1, "Window", Null);
Console.WriteLine(left.Evaluate(input, Ref(1)).Exception);  // NullReferenceException
var valid = input.Object(2, "Range").Field(1, "Window", Ref(2));
Console.WriteLine(left.Evaluate(valid, Ref(1)).Outcome);    // Unknown
```

`paths.ReturnPath` は値の由来を示す。`double` の具体値を読む段階で点評価は未確認になる。経路の一致から数値比較の結果や NaN のビット列の一致は導けない。[入力の前提と範囲](heap.ja.md#数値を解釈せず格納場所をたどる)

## 最初に呼ばれる実装を調べる

`sdk` は .NET SDK 10.0.405 のディレクトリ。対象の DLL はデータとして読む。

```csharp
using Immutive.SemanticsAnalysis;

var folder = Path.Combine(sdk, "DotnetTools", "dotnet-format");
var session = new AnalysisSession(
    implementation: File.ReadAllBytes(Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll")),
    heapDependency: File.ReadAllBytes(Path.Combine(folder, "Microsoft.CodeAnalysis.dll")));
const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.";
const string receiver = ns + "BreakStatementSyntax";
const string entry = receiver + ".WithName(this " + receiver + "," + ns + "IdentifierNameSyntax)";
var call = session.BindFirstVirtualCall(entry);
if (call.Complete)
{
    Console.WriteLine(call.Declaration);
    Console.WriteLine(call.Target);
    Console.WriteLine($"IL_{call.CallOffset:X4} -> IL_{call.ContinuationOffset:X4}");
}
else Console.WriteLine(call.Reason);
```

入口の受け手が非 null のとき、`IL_0002` で `StatementSyntax` の宣言から `BreakStatementSyntax` の実装を選ぶ。正常に戻る場合の続きは `IL_0007`。`Complete` の範囲は[呼出し先の特定](heap.ja.md#最初の仮想呼出しを束縛する)まで。呼出し先が戻るか、何を変更するかは未確認。

## 仮想呼出しが返した値の内部参照を調べる

直前の `session`、`entry`、`receiver` を使う。キャッシュされた参照が戻り値へコピーされるかを、同じ要約に二つの入力を与えて調べる。

```csharp
var prefix = session.AnalyzeFirstCall(entry);
if (prefix.Complete)
{
    var source = prefix.ReturnSource.Fields[0];
    Console.WriteLine($"{source.Name} -> {prefix.ResultField?.Name}");
    var state = new HeapState().Object(1, receiver).Object(2, receiver);
    var input = state.Field(1, source.Name, HeapValue.Ref(2));
    var hit = prefix.Evaluate(input, HeapValue.Ref(1));
    Console.WriteLine($"{hit.Outcome} {hit.Reference} {hit.Accesses.Length} {hit.After == input}");
    var empty = state.Field(1, source.Name, HeapValue.Null);
    var miss = prefix.Evaluate(empty, HeapValue.Ref(1));
    Console.WriteLine($"{miss.Outcome} {miss.Accesses.Length}");
}
else Console.WriteLine(prefix.Reason);
```

`attributeLists` が #2 を指す場合は `_node` も #2。1回読み、外部ヒープは変わらない。空の場合は1回読んだところで未確認になる。[保証の範囲](heap.ja.md#仮想呼出しが返した値の内部参照を調べる)は最初の呼出しから戻るまで。入力例は型の整合した抽象的な状態で、実際の構文木からの到達は仮定していない。

## 正常復帰を仮定して呼出し列をたどる

上の `session` と `entry` に対し、2回目の呼出し先とスタックに残る値の由来を調べる。型初期化を仮定する場合は、その型を結果から確認する。

```csharp
var sequence = session.BindCallSequence(entry, 2);
if (!sequence.Complete)
{
    Console.WriteLine(sequence.Reason);
    sequence = session.BindCallSequenceAssumingInitializedTypes(entry, 2);
}
if (sequence.Complete)
{
    foreach (var required in sequence.RequiredInitializations)
        Console.WriteLine($"assume initialized {required.TypeName}");
    foreach (var step in sequence.Calls)
        Console.WriteLine($"IL_{step.CallOffset:X4} {step.Target}");
    foreach (var item in sequence.Stack)
        Console.WriteLine(item.Argument is int i ? $"arg {i}" : $"call {item.CallIndex}");
}
else Console.WriteLine(sequence.Reason);
```

`SyntaxToken` の初期化成功を仮定すると、`IL_0002` で属性リスト、`IL_0008` で `break` のトークンを取得する実装が選ばれる。両方が戻れば、下から引数0、第1の結果、第2の結果が残る。[保証の範囲](heap.ja.md#正常復帰を仮定して呼出し列をたどる)は制御がそこまで進んだときの構造に限る。

## 封印された型の実装と分岐表を調べる

上の `session` と `ns` を使う。この例は内部ノードの実行時型を指定し、対応する `GetSlot` の本体を調べる。型初期化の前提は実行時の呼出し元で別に確認する。

```csharp
const string internalSyntax = ns + "InternalSyntax.";
const string node = internalSyntax + "BreakStatementSyntax";
const string selector = node + ".GetSlot(this " + node + ",int)";
var slot = session.AnalyzeHeapOverrideAssumingInitializedTypes(selector);
if (slot.Complete)
{
    foreach (var item in slot.RequiredInitializations) Console.WriteLine(item.TypeName);
    var state = new HeapState().Object(1, node).Object(2, internalSyntax + "SyntaxToken")
        .Field(1, "breakKeyword", HeapValue.Ref(2));
    var selected = slot.Evaluate(state, HeapValue.Ref(1), HeapValue.Int(1));
    var outside = slot.Evaluate(state, HeapValue.Ref(1), HeapValue.Int(-1));
    Console.WriteLine($"{selected.Outcome} {selected.ReturnValue} {selected.Effects.Length}");
    Console.WriteLine($"{outside.Outcome} {outside.ReturnValue} {outside.Effects.Length}");
    Console.WriteLine(slot.AnalyzeEffects().NoExternalWrite);
}
else Console.WriteLine(slot.Reason);
```

指定した実装では、添字1なら `breakKeyword` を1回読み、格納された #2 を返す。−1なら欄を読まず null を返す。外部書込みなしの保証は入力例に依存しない。[この本体が選ばれる条件](heap.ja.md#封印された型の実装と分岐表を調べる)は、別のメソッドの呼出し位置ごとに確認する必要がある。

## 別の実装画像にある基底クラスの宣言を調べる

上の `session` と `ns` を使い、外側の具象クラスから継承した非仮想の getter を調べる。メソッド名には宣言元を、受け手には実際のクラスを指定する。

```csharp
const string syntaxNode = "Microsoft.CodeAnalysis.SyntaxNode";
const string concrete = ns + "ClassDeclarationSyntax";
const string inner = ns + "InternalSyntax.ClassDeclarationSyntax";
var green = session.AnalyzeHeapOnAssumingInitializedTypes(
    syntaxNode + ".get_Green(this " + syntaxNode + ")", concrete, runtimeTypes: [inner]);
var path = green.AnalyzeReadPaths();
if (path.Complete)
{
    foreach (var item in path.RequiredInitializations) Console.WriteLine(item.TypeName);
    var field = path.ReturnPath.Fields.Single();
    var address = field.DeclaringType + "." + field.Name;
    var heap = new HeapState().Object(1, concrete).Object(2, inner);
    foreach (var value in new[] { HeapValue.Null, HeapValue.Ref(2) })
    {
        var snapshot = heap.Field(1, address, value);
        var read = green.Evaluate(snapshot, HeapValue.Ref(1));
        Console.WriteLine($"{read.Outcome} {read.ReturnValue} {read.Effects.Length}");
    }
}
else Console.WriteLine(path.Reason);
```

内部の型を使うには、表示された2型の初期化成功を仮定する。どちらの入力でも基底クラスの欄を1回読み、null または同じ #2 を返す。ここで得た[読取りの保証](heap.ja.md#別の実装画像にある基底クラスの宣言を調べる)から、次の仮想呼出しの実装や、この入力を実際に構築できるかは決まらない。

## 呼出し先までの初期化の前提を調べる

SDK 10.0.405 の `DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll` をバイト列 `image` で渡す。この例の外部書込みなしは、表示した4型が全て入口前に正常に初期化された場合の本体に限る。

```csharp
using Immutive.SemanticsAnalysis;

var il = new AnalysisSession(implementation: image);
const string type = "Microsoft.CodeAnalysis.CSharp.SyntheticBoundNodeFactory";
var check = il.AnalyzeHeapAssumingInitializedTypes($"{type}.CheckCurrentType(this {type})");
if (!check.Complete) { Console.WriteLine(check.Reason); return; }
Console.WriteLine(check.RequiredInitializations.Length);   // 4
foreach (var required in check.RequiredInitializations)
    Console.WriteLine(required.TypeName);
Console.WriteLine(check.AnalyzeEffects().NoExternalWrite); // Proved
```
通常の `AnalyzeHeap` は未解決の初期化を拒否する。IL 専用のこの問い合わせは署名、基底型、通らない枝の呼出しも含めて十分な仮定を集める。初期化自体の成功や副作用、全ての仮定の同時成立は判定しない。型名・アセンブリ・版を確認し、比較の両側で前提を適用する。複数の型があると単数形の `RequiredInitialization` は例外になる。[検査と限界](heap.ja.md#複数の型の初期化を仮定する)

## 抽象クラスの getter を具体的な受け手で調べる

同じ SDK 10.0.405 の `Microsoft.CodeAnalysis.CSharp.dll` をバイト列 `image` で渡す。宣言は抽象クラスの `BoundNode` にある。ここでは `BoundDefaultLiteral` を受け手とし、エラーを示す最下位ビットが立っているかを調べる。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: image);
const string owner = "Microsoft.CodeAnalysis.CSharp.BoundNode";
const string leaf = "Microsoft.CodeAnalysis.CSharp.BoundDefaultLiteral";
var errors = il.AnalyzeHeapOn($"{owner}.get_HasErrors(this {owner})", leaf);
if (!errors.Complete) { Console.WriteLine(errors.Reason); return; }
var state = new HeapState().Object(1, leaf).Field(1, owner + "._attributes", Int(-3));
var result = errors.Evaluate(state, Ref(1));
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.ReturnValue);                     // 1
Console.WriteLine(result.ReturnDependencies[0].Name);      // Microsoft.CodeAnalysis.CSharp.BoundNode._attributes
Console.WriteLine(errors.AnalyzeEffects().NoExternalWrite); // Proved
```

実装 IL だけのセッションで、null 以外の受け手の実行時型を一つ指定する。異なる型なら未確認、null なら呼出し時の例外になる。列挙型の読取りには幅と符号に従って拡張した整数を渡す。真偽値は 0 または 1。どのオブジェクトが実際に構築されるかは別の問いになる。[前提と検査](heap.ja.md#具体的な受け手とビットの読取り)

## 参照変換をたどる

同じ SDK の実装画像で、コレクションの生成式から変換を順に外すメソッドを調べる。外部書込みと流出の有無は入力を決めずに問い合わせられる。どの参照が返るかは、変換を一つ含む具体的なヒープを与えて確認する。

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: image);
const string collection = "Microsoft.CodeAnalysis.CSharp.BoundCollectionExpression";
const string conversion = "Microsoft.CodeAnalysis.CSharp.BoundConversion";
var unwrap = il.AnalyzeHeap($"{collection}.GetUnconvertedCollectionCreation(this {collection})");
if (!unwrap.Complete) { Console.WriteLine(unwrap.Reason); return; }

var effects = unwrap.AnalyzeEffects();
Console.WriteLine(effects.NoExternalWrite); // Proved
Console.WriteLine(effects.NoEscape); // Proved

const string first = "<CollectionCreation>k__BackingField";
const string next = "<Operand>k__BackingField";
var state = new HeapState().Object(1, collection).Object(2, conversion)
    .Field(1, first, Ref(2)).Field(2, next, Ref(1));
var result = unwrap.Evaluate(state, Ref(1));
Console.WriteLine(result.ReturnValue); // #1
Console.WriteLine(result.ReturnDependencies.Single().Name); // <Operand>k__BackingField
```

同一画像内のクラスで、`isinst` は非互換なら null、`castclass` は非互換なら InvalidCastException になる。どちらも null はそのまま通す。クラスの関係を確認できない場合は未確認。作用の保証だけから個々の呼出しの終了は導けない。[計算量と検査](heap.ja.md#参照変換と作用)

## 例外の後に残るヒープ更新を調べる

第2引数が null でも、第1引数の値は増えたまま残る。次の宣言を含む別のコンパイルを使う。参照先が有効で固定され、通常のフィールドを使い、逐次実行に十分な資源があると仮定する。

```csharp
sealed class Box { public int Value; }
static class Counter
{
    public static bool Check(int x) => checked(x + 1) > 0;
    public static int Step(Box a, Box b)
    {
        a.Value = checked(a.Value + 1);
        return b.Value;
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var step = new AnalysisSession(compilation).AnalyzeHeap("Counter.Step");
if (!step.Complete) { Console.WriteLine(step.Reason); return; }
var heap = new HeapState().Object(1, "Box").Field(1, "Value", Int(41));
var result = step.Evaluate(heap, Ref(1), Null);
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.Exception);                    // NullReferenceException
Console.WriteLine(result.After.Field(1, "Value"));      // 42
Console.WriteLine(result.Effects.Length);               // 2
var alias = step.Evaluate(heap, Ref(1), Ref(1));
if (!alias.Complete) { Console.WriteLine(alias.Reason); return; }
var field = HeapLocation.Field(1, "Value");
Console.WriteLine(alias.ReturnDependencies.Single() == field); // True
var domain = new HeapDomain(heap, [Ref(1), Ref(1)], field);
var safe = step.InferPrecondition(HeapProperty.NoException, domain);
if (!safe.Complete) { Console.WriteLine(safe.Reason); return; }
Console.WriteLine(safe.Count);                          // 4294967295
Console.WriteLine(safe.Counterexample);                 // 2147483647
```

物体ごとに正の ID を指定する。共有子や循環も、先に物体を宣言してから参照を渡す。最初の書込みより先に読む入口フィールドには初期値が必要。配列なら `heap.Array(2, 41, 42)` と `Ref(2)` を使う。`Effects` は成功したアクセスの順序を示す。`External` は静的領域または入口に存在した物体を指す。`Escaped` は戻り参照、静的領域、入口の物体から出口で到達できる新規 ID の集合。実際に読んだ場所、戻り値のデータの出所、出口に至るまでに検査した入力は区別する。

`HeapDomain` はグラフとほかの入力を固定し、指定した1か所を Int32 の全域で動かす。`step.SubstitutionCondition(other, domain, Observe.Exception | Observe.ExternalState)` で例外型と最終外部状態を比較できる。完了した条件はこの範囲で必要十分。`domain.Replay(step, value)` で反例に対する要約の結果を読める。未確認なら `Reason` を確認する。正常終了と例外終了では `After` を取得できる。

`Model` は C# 仕様の読み、実装 IL、両者の混在を区別する。`a.Value = checked(b.Value + 1)` で a が null、b.Value が最大値のとき、C# モデルでは代入先の評価で失敗し、検証した IL では桁あふれが先に起きる。通常の静的・非仮想インスタンスメソッド、直接呼出し、単純なクラス、静的・インスタンスフィールド、ゼロ初期化される割当、Int32 の一次元配列を扱う。未知の初期化、記号的な添字は未対応。[意味と検査](heap.ja.md)を参照。

## 入口のヒープを指定せずに作用を調べる

上の `Counter.Step` について、引数や共有関係を決める前に、新しい物体が外に渡るか調べられる。

```csharp
var effects = step.AnalyzeEffects();
if (!effects.Complete) { Console.WriteLine(effects.Reason); return; }
Console.WriteLine(effects.NoEscape);          // Proved
Console.WriteLine(effects.NoExternalWrite);   // Unknown
foreach (var write in effects.PossibleExternalWrites)
    Console.WriteLine($"{write.Method} {write.Site}");
```

空の候補集合から、前提を満たす全入力でその作用が無いことが分かる。候補があれば、上の `Evaluate` のように具体的な入力で確認する。例外前の作用も含む。配列の暗黙の範囲検査は制御依存で、明示的な読取りに含めない。入口に `ref int` がある場合、具体評価は参照先を束縛する呼出し元から行う。新規物体を後で切り離しても、保存した時点の公開候補は残る。解析を打ち切った場合は候補集合を取得できない。[意味と限界](heap.ja.md#入口のヒープを指定せずに作用を調べる) ・ [OSS の測定範囲](corpus/oss.ja.md)

## 編集後に保証を使い直す

上の例のコンパイルから始め、編集した完全なコンパイルを `editedCompilation` とする。現在の入口をもう一度要求し、返された変換が同一なら、この変換だけに依存する作用の保証を再利用できる。

```csharp
var session = new AnalysisSession(compilation);
var old = session.AnalyzeHeap("Counter.Step");
var facts = old.AnalyzeEffects();

var next = session.Update(editedCompilation);
var current = next.AnalyzeHeap("Counter.Step");
var currentFacts = facts.Complete && ReferenceEquals(facts.Subject, current)
    ? facts : current.AnalyzeEffects();
Console.WriteLine(currentFacts.NoExternalWrite);
```

型初期化の前提と実行条件も守る。ヒープの形状や観測条件に依存する別の結果を保存するなら、それらの条件も照合する。未解決になった名前や予算不足の結果から古い保証を使わない。[成立条件と再計算の比較](heap.ja.md#編集後に再利用できる保証)

## 整数述語で入力を絞る

上の `Step` に、`Check` が真になる値だけを渡すと、桁あふれは起きるだろうか。同じ箱を両方の引数に渡す `domain` で調べる。続いて、述語自体が桁あふれする入力に切り替える。

```csharp
var rule = new AnalysisSession(compilation).AnalyzePredicate("Counter.Check(int)");
var allowed = step.InferPrecondition(HeapProperty.NoException, domain,
    filter: new HeapInputFilter(rule));
if (!allowed.Complete) { Console.WriteLine(allowed.Reason); return; }
Console.WriteLine(allowed.DomainCount);  // 2147483647
Console.WriteLine(allowed.Count);        // 2147483647
Console.WriteLine(allowed.IsVacuous);    // False
Console.WriteLine(allowed.Verdict);      // Proved
var overflow = step.InferPrecondition(HeapProperty.NoException, domain,
    filter: new HeapInputFilter(rule, PredicateOutcome.Overflow));
if (!overflow.Complete) { Console.WriteLine(overflow.Reason); return; }
Console.WriteLine(overflow.Verdict);        // Refuted
Console.WriteLine(overflow.Counterexample); // 2147483647
```

`DomainCount` は許可した整数の数、`Count` はそのうち条件が成立する数。許可した値がゼロなら、全称判定は `Proved` で `IsVacuous` が真になる。`False` と `Overflow` は異なる集合。ここでは述語で入口の値を選び、述語の実行やその例外を `Step` の作用に加えない。`Filter.Predicate` の型初期化の前提も必要になる。複数の引数の組と `SubstitutionCondition` にも同じ制限を指定できる。

## 引数間の相関を保つ

上の Step の例に続けて、呼出し元で可能な引数の組を二つ指定する。どちらも別々の箱を渡すため、戻り値は必ず41。第1の箱の事後値は41か42で、実行ごとに変わる箱は一つだけ。

```csharp
var two = heap.Object(2, "Box").Field(2, "Value", Int(41));
var inputs = new HeapAlternatives(two, [[Ref(1), Ref(2)], [Ref(2), Ref(1)]]);
var joined = step.EvaluateAlternatives(inputs);
if (!joined.Complete) { Console.WriteLine(joined.Reason); return; }
Console.WriteLine(joined.Writes(field));                // Sometimes
Console.WriteLine(string.Join(",", joined.PostValues(field)!.Order())); // 41,42
Console.WriteLine(joined.Cases.All(r => r.ReturnValue == Int(41)));     // True

var edge = two.Field(2, "Value", Int(int.MaxValue));
var choices = new HeapAlternatives(edge, [[Ref(1), Ref(1)], [Ref(2), Ref(1)]]);
var q = step.InferPrecondition(HeapProperty.NoException, choices, field);
if (!q.Complete) { Console.WriteLine(q.Reason); return; }
Console.WriteLine(q.All.Count);                         // 0
Console.WriteLine(q.Any.Count);                         // 4294967295
if (q.Counterexample is { } bad)
    Console.WriteLine(bad.Replay(step).Exception);        // OverflowException
```

どの更新と戻り値が同時に起きたかは `Cases` で確認する。`Reads` と `Writes` は例外や証明した循環も含め、外部の場所にアクセスする実行がどれだけあるかを返す。`PostValues` は終了時の整数値を集める。`HeapOutcome.Threw` を指定すると例外終了だけに絞れる。空集合は該当する出口がない場合、null は値が得られない場合。

後半は第1の箱の値を Int32 の全域で動かす。第2の組は必ず桁あふれするので、全候補で例外が起きない `All` は空。第1の組は最大値以外で成功するので、少なくとも一つの候補で成功する `Any` は最大値を除く全域。`Witness` は成立例、`Counterexample` は不成立例で、両方に元の候補番号と具体値が付く。`step.SubstitutionCondition(other, choices, field, Observe.Exception)` で同じ組同士の例外型を比較できる。一つでも未確認なら集合全体の結論は出さない。

## コンストラクターで保存した参照をたどる

この宣言を含む別のコンパイルを使う。コンストラクターは元のセルへの参照と現在の整数値を保存する。null を渡すと第2引数の評価で例外になる。C# の仕様モデルでは既定値の物体が割当済みで、外には出ない。コンパイル後の IL では newobj の前に失敗し、割当数は0になる。

```csharp
sealed class Cell { public int Value; }
sealed class Snapshot
{
    public readonly Cell Owner;
    public readonly int Saved;
    public Snapshot(Cell owner, int saved)
    {
        Owner = owner;
        Saved = saved;
    }
}
static class Capture
{
    public static Snapshot Read(Cell c) => new Snapshot(c, c.Value);
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var read = new AnalysisSession(compilation).AnalyzeHeap("Capture.Read");
var memory = new HeapState().Object(1, "Cell").Field(1, "Value", Int(41));
var taken = read.Evaluate(memory, Ref(1));
if (taken.Outcome != HeapOutcome.Returned)
{
    Console.WriteLine(taken.Reason ?? taken.Exception);
    return;
}
int snapshot = taken.Escaped.Single();
Console.WriteLine(taken.After.ReferenceField(snapshot, "Owner") == Ref(1)); // True
Console.WriteLine(taken.After.Int32Field(snapshot, "Saved"));              // 41
var origin = taken.Effects.Last().DataDependencies.Single();
Console.WriteLine(origin == HeapLocation.Field(1, "Value"));              // True
var failed = read.Evaluate(memory, Null);
Console.WriteLine(failed.Exception);                                      // NullReferenceException
Console.WriteLine(failed.Allocated.Length);                               // 1
Console.WriteLine(failed.Escaped.Length);                                 // 0
```

System.Object の引数なしコンストラクターを呼び、自分のフィールドに値渡しの引数をそのまま代入する形に対応する。readonly フィールドと同じ場所への複数の書込みも扱う。戻り値として外に出る物体でも、生成時の書込みは局所作用になる。別の呼出し、フィールド初期化子、ほかの物体への書込みなどで翻訳できない場合は `Reason` で理由を確認する。

## コピーを返す変更で共有が失われるか調べる

次の二つの実装を含む別のコンパイルを使う。どちらも同じ値の箱を二つ作り、一つ目を公開する。Shared は公開した箱を返し、Split は別の箱を返す。呼出し元は `ReferenceEquals(result, p.Child)` で両者を区別できる。

```csharp
sealed class Box
{
    public int Value;
    public Box Child;
    public Box(int value) { Value = value; }
}
static class Build
{
    public static Box Shared(Box p)
    {
        int x = checked(p.Value + 1);
        var a = new Box(x);
        var b = new Box(x);
        p.Child = a;
        return a;
    }
    public static Box Split(Box p)
    {
        int x = checked(p.Value + 1);
        var a = new Box(x);
        var b = new Box(x);
        p.Child = a;
        return b;
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var left = session.AnalyzeHeap("Build.Shared");
var right = session.AnalyzeHeap("Build.Split");
var input = new HeapState().Object(1, "Box")
    .Field(1, "Value", Int(41)).Field(1, "Child", Null);
var both = Observe.Return | Observe.ExternalState;
Console.WriteLine(left.CompareAt(right, input, [Ref(1)], Observe.Return).Verdict);        // Proved
Console.WriteLine(left.CompareAt(right, input, [Ref(1)], Observe.ExternalState).Verdict); // Proved
var joined = left.CompareAt(right, input, [Ref(1)], both);
if (!joined.Complete) { Console.WriteLine(joined.Reason); return; }
Console.WriteLine(joined.Verdict);                              // Refuted
var domain = new HeapDomain(input, [Ref(1)], HeapLocation.Field(1, "Value"));
var condition = left.SubstitutionCondition(right, domain, both);
if (!condition.Complete) { Console.WriteLine(condition.Reason); return; }
Console.WriteLine(condition.Count);                             // 1
Console.WriteLine(condition.Accepts(int.MaxValue));             // True
```

`CompareAt` が判定するのは指定した一つの入力。不一致なら `Difference`、`Left`、`Right` で差を確認できる。一致なら `FreshMapping` が観測した新規 ID の左から右への対応を示す。新規物体も含め同名の型とフィールドの宣言が対応することを仮定し、入口の ID は固定する。上の例では、両方の観測を同時に満たす一つの対応が必要になる。最大値のときだけ、どちらも割当前に例外になり差が消える。

割当順も要求するには `compareAllocations: true` を指定する。`observations: 0` と組み合わせると割当型の列と個数だけを調べられる。`Observe.Accesses` は局所物体も含め、成功した読書きの場所と順番を比較する。途中の値は含めない。戻りだけを選べば、観測されない一時物体の影響を除ける。

## 循環と解析の打切りを区別する

次の探索を別のコンパイルに含める。リンクが null なら戻る。自分に戻るリンクでは、呼出しスタックの資源上限を除いた逐次モデルで同じ読取りを繰り返す。実際の CLR ではスタックを使い切る可能性がある。

```csharp
sealed class Node { public Node Child; }
static class Walk
{
    public static int End(Node n)
    {
        if (n == null) return 0;
        return End(n.Child);
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var walk = new AnalysisSession(compilation).AnalyzeHeap("Walk.End");
if (!walk.Complete) { Console.WriteLine(walk.Reason); return; }
var graph = new HeapState().Object(1, "Node").Field(1, "Child", Ref(1));
var loop = walk.Evaluate(graph, Ref(1));
Console.WriteLine(loop.Outcome);                        // Diverged
Console.WriteLine(loop.CycleStart);                     // 0
Console.WriteLine(loop.Effects.Length);                 // 1
var end = walk.Evaluate(graph.Field(1, "Child", Null), Ref(1));
Console.WriteLine(end.Outcome);                         // Returned
Console.WriteLine(end.ReturnValue);                     // 0
```

先に `Outcome` を確認する。最終状態があるのは `Returned` と `Threw` の場合だけ。`Diverged` では `CycleStart` より前の作用は一度だけ起き、それ以降を繰り返す。反復部が空ならアクセスを伴わない循環。同じ物体に戻っても、ほかの引数やストアが変わっている場合がある。上限に達しただけなら `Unknown` を返す。参照型の引数を含み byref 引数のない直接の自己末尾呼出しと、値の確定した分岐や `while` ループに対応する。配列を処理するループなら、読んだ添字、分岐の入力、例外までの書込みを調べられる。[実装 DLL の検査](heap.ja.md#実装-dll-の配列探索)では Roslyn の探索2件を整列済みの配列で線形探索と照合した。入力が整列済みかどうかの推論は行わない。一般の再帰、記号的な整数に依存する分岐、記号的な循環は未対応。

## 保証と制限

通常の静的 int メソッド、int / ref int 引数、局所整数、定数の加減算、符号付き比較、分岐、短絡、直接呼び出しが中心。正しくコンパイルされたコードとロード可能な型、固定したアクセス可能な参照先、有効で同一またはバイト単位で重ならない記憶場所、干渉のない実行、十分な資源を仮定する。初期化・再束縛・実行時の書き換えを隠さないこと。未知の呼び出し、未対応の例外処理、非末尾再帰や予算切れは理由付きの未確認。キャンセルは `OperationCanceledException`。 `Unknown` を許可に使わない。

- IL 単独は `new AnalysisSession(implementation: image)`、混在は `new AnalysisSession(compilation, image)`。混在時はソースから 1 個の公開実装 DLL への呼び出しに対応する。解析中に対象をロード・実行しない。
- `Exits` に参照対応、差分制約、正常値またはオーバーフロー、外部引数の事後値、外部アクセス列、ソース位置・IL 位置を保持する。`Dependencies` で根拠と版を確認する。`TrustMathClamp` は既定で無効。明示的な契約を使う場合も上下限の順序を証明する。
- `Compare(other, Observe.Return | Observe.Exception | Observe.ExternalState)` はアクセス履歴を除いた等価性を調べる。既定では履歴も比較する。`Project` は独自の領域で出口をまとめる。[例](checks/Program.cs) は書き込み回数の上限を求める。
- `AnalysisOptions.Interactive` は 2,000 作業単位と 100 ms、既定の `Offline` は 50,000 単位。時間は協調的に検査し、Roslyn 呼び出しの途中での中断は保証しない。セッションは単一利用者用。`Update` には新しい入力をすべて渡し、変更後の問い合わせでも失効を確認する。

初回に時間がかかる場合は、ホストの作業スレッドで `session.TryPrepareMethod("Usage.F", out var reason, cancellationToken)` を先に呼べる。事前処理には問い合わせの時間・作業量制限を使わず、呼出し側のキャンセルを使う。成功が表すのは入口メソッドの変換まで。依存先や性質は、その後の `Analyze` / `AnalyzeAffine` で確認する。タイムアウト後に同じ予算で再試行しても再び時間切れになることがある。準備と問い合わせは同時に行わない。

`Update` で実装画像の全バイトが一致した場合は非公開のコピーを再利用する。呼出し中は入力を変更せず、毎回すべての入力を指定する。終了後は渡した配列を再利用できる。[同じ DLL での測定](corpus/report.ja.md#同じ実装画像を渡したときの費用)を参照。

## 検査

このディレクトリで `dotnet run --project checks -c Release` を実行する。独立の仕様モデルは Linux と libz3.so.4 で `python3 checks/check_model.py`。Z3 はライブラリの実行時依存に含まれない。[検証記録](report.ja.md) に再現手順と適用限界を示す。
