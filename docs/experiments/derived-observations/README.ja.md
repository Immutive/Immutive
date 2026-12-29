# 普通の C# から再計算と再確認を分ける

[#380](https://github.com/Immutive/Immutive/issues/380) と [#303](https://github.com/Immutive/Immutive/issues/303) の実験。製品 API ではない。.NET SDK 10.0.405 でこのディレクトリから実行する。外部パッケージは不要。

```sh
dotnet run -c Release --project Lab -- --html demo.html
dotnet run -c Release --project Lab
dotnet run -c Release --project Lab -- --bench
```

生成した `demo.html` を開く。まず「2件から1件へ」で、担当者が確認したものを「最後の有無」から「最後の件数」に変える。下の通知を一時停止してから、条件を変える例も試せる。HTML は C# で検査した結果を切り替える。自分の規則を試すには [Rules.cs](Lab/Rules.cs) を変更して再ビルドする。例固有の期待値は [Checks.cs](Lab/Checks.cs) などにある。

## 利用者が書く部分

```csharp
[Derive]
internal static partial class Orders
{
    private static bool NeedsReview(Bill x) => x.Yen >= 10_000 && x.Days > 0 && x.Flag;

    public static bool Hold(ImmutableArray<Bill> rows) =>
        !rows.IsDefault && rows.Any(x => NeedsReview(x));

    public static int Cases(ImmutableArray<Bill> rows) =>
        rows.IsDefault ? 0 : rows.Count(x => NeedsReview(x));
}
```

```csharp
ImmutableArray<Bill> rows = [new(12_000, 3, true, 1), new(12_000, 3, true, 1)];
var edit = rows[1] with { Flag = false };
var any = OrdersDerived.Hold.Capture(rows).Confirm();
var number = OrdersDerived.Cases.Capture(rows).Confirm();
bool askAgain = any.Set(1, edit).NeedsReview();     // false
bool recount = number.Set(1, edit).NeedsReview();   // true
```

- [生成器](Compiler/Derive.cs)は Purity alpha.7 のソースを直接リンクし、検査結果と限定した構文の両方を確認する。依存項目、各比較が変わる境界、同時に成立する条件の組、行の分類関数を `OrdersDerived` などに生成する。入力は int / bool の位置パラメーターを持つ readonly record struct。単純な getter、ヘルパー、Where、Any、Count、正の件数しきい値に対応する。最大8条件、4,096個の区間の組。任意の C# には適用できない。
- [実行部分](Lab/Query.cs)の `Capture` と `Set` が不変な版を作る。[確認](Lab/Confirmation.cs)は呼び出し側が選んだ答えに結び付く。依存一覧や差分用の式は書かない。編集位置は `Set` に渡す。無関係な2配列から変更位置を発見する費用は含めていない。
- [後段の例](Lab/Composition.cs)では件数から有無を導き、アプリが `Desk` に渡す。[#290 の生成器](Compiler/Scalar/)を以前の [d78ada8](https://github.com/Immutive/Immutive/commit/d78ada89a529f70f9b089a6ccc1a7e5d9c4d4d9edac277537c86bef464199d17) から変更せず取り込み、拡張点を使った。ここでは `Notices.Capture`、`Update`、`Approve`、`Pending` が生成される。2件から1件への変更で再計算するのは件数表示とチーム対応。通知停止中は後段の3式とも走らない。上流の件数更新は行う。

## 何を覚えるか

| 方式 | 初回と更新 | 弱点 |
|---|---|---|
| First（Any の既定） | 最初に該当した位置まで読む。後ろの編集は分類せず、先頭を失えばその続きから探す。 | 先頭行だけが該当していて消えると残りすべてが必要。 |
| Answer | 早期終了して件数の上下限を保持し、編集行の増減だけ範囲をずらす。 | 位置を利用しないと以前に読んだ行も読み直す。 |
| Exact（件数・通常の件数しきい値の既定） | 最初に全件を数える。編集時は旧行と新行の寄与を差し替える。 | 1回しか使わない Any には高くつく。 |
| Margin | 全件集計から開始。最大1件の増減でも結論が保てる間は判定を省き、毎回範囲を広げる。 | 余裕を使い切ると再読が必要になり得る。 |
| Facts | [#350](../observation-compiler/Playground/Evidence.cs)で条件別の件数から最小の根拠を列挙。編集済みの行を引き、残りの件数の範囲を絞る。 | 実験では条件別集計の準備も計上し、同時該当数を捨てて後付け質問を模擬。固定した質問には Exact が簡単。 |

独立した符号付き AND などは [Box](../observation-compiler/Playground/Box.cs) で解く。一般形は8行以下・探索予算50,000の表に限る。予算外は全件からの正確な件数に戻す。範囲内の全整数が成立するとは仮定しない。通常の版ごとの保持量は行本体を除いて定数、Facts は条件数に比例する件数と計画を持つ。表の探索量は条件数に対して指数的になり得る。生成した8集計のコードは計4,341バイト。行数を増やしても生成コードは増えない。

## 質問を替えても使えるか

[Ask](Lab/Transfer.cs) は同じ型・同じ版について、二つの生成済みの規則を照合する。同じ項目に対する区間の交わりから旧・新判定の可能な組を求め、旧件数の範囲の両端で新件数を評価する。4件中、高額3件・期限超過3件なら両方に該当するのは少なくとも2件。以前の規則にフラグ条件があっても、集計から新しい質問に答えられる。足りなければ行を読む。**新しい規則への同意は引き継がない。** 再ビルドをまたぐキャッシュの移行は未実装。

## 実験結果

- 元の C# と請求書66,880通り・設備20,480通りの編集、6,000段階の更新、後段768通りで照合。質問の組み替え58,500通り（同じ質問と空入力も含む）中35,030通りで追加の行を読まずに答えた。別途、1万円と5万円のしきい値の切替432通りでは、式の一致だけなら0通り、区間も使うと160通りが再読不要。合成入力であり実運用の割合は示さない。
- [100万件](Lab/Measure.cs)の999,999行目だけが該当する場合、その行の該当を外すと Answer は999,999行、First は1行、Exact は0行を再読した。最終行だけが該当ならいずれも0行。最初の行だけが該当なら First は999,999行を再読し、元の Any の全走査より遅くなった。
- Linux、Release、7バッチの中央値の一例。100万件すべて該当する入力の末尾を変更。編集済み配列の Count は5.80 ms。ページ更新と件数の差分計算は合わせて16.2 µs、割当1,856 B。初回のページ準備2.46 ms、Exact の初回集計7.61 ms は別。時間は共有環境の負荷で変動する。再読は述語を評価した非編集行の数。構造共有でも編集時に最大256行のページと木の経路をコピーする。元配列を切り分けたページは配列全体を生かすので、古い版を捨ててもすぐには解放されない。
- [確認の履歴](Lab/Receipt.cs)を全履歴の再生と111,972回照合。[配信時間](Lab/Airtime.cs)を10→11→10分とすると、最終値だけなら再確認不要、途中も守るなら必要。一括変更で11分を公開しない場合は維持できる。期限前の18例で再確認は12例と14例、期限ちょうどと以後は両方とも36例中36例。各版で保持するのは確認値、直近時刻、期限、3つの真偽で、履歴への参照はない。
- `dotnet build Lab -c Release -p:DefineConstants=NEGATIVE` は意図して失敗する。[反例](Lab/Rejected.cs)の時計参照、getter 内の時計、ゼロ除算の可能性、未初期化の配列、解析対象外の Math.Max を確認。警告を抑えても省略を認めない。

対象は固定長で位置が分かる置換、外から変更されない入力、同じコンパイル内の規則。時刻は明示する。途中のすべての公開版を渡せない場合は `Receipt.Observe(..., complete: false)` で欠落を伝え、連続した保証を失効させる。何に合意したか、どの変更を公開するか、再確認の期限、権限、送信や監査はアプリ側に残る。

### 編集式にも Purity を使う追試

[Edits.cs](Lab/Edits.cs) は [#383 の alpha.8 候補](https://github.com/Immutive/Immutive/commit/7a495f1a8dd737c93aa98a77fe63f7a02cb0a13bf0d23cce3c45b7de7750df69) のソースでも別途検査した。この版の Purity をリンクしたコピーで `dotnet run -c Release --project Lab -p:DefineConstants=PURITY8` を実行すると、`with` による単発更新2,048回と、`Select` で一括更新して固定した256配列を照合する。式の中で時計を読む反例は PURE001。更新式を検査できても、どの行を編集したかは呼び出し側が明示する。任意の LINQ 投影を自動で差分化する機能は含まない。
