# 受注できる価格と条件を既存の C# から求める

[課題 #640](https://github.com/Immutive/Immutive/issues/640) で、[受注アプリ](../../../examples/BusinessDataManagement)の台帳を使い、型の混在、丸め、短絡、分岐のある規則を検査した。通常の生成ファクトリはこれらの規則を使える。公開版 1.7.0 の `--solve` には `int` 以外の引数を渡せない。試作は同じビルドに対して `--finite` で探索範囲を固定する。

## 台帳での判定

[Order.cs](Order.cs) は実験用ビルドで起動処理を差し替え、`Book.WithOrder` の呼び出しに、未承認の請求払いなら合計を偶数丸めした金額が500以下という条件を加える。与信はこの実験の仮定で、本番仕様に追加しない。架空の商品40個のうち39個を別の注文が予約し、最後の1個を注文4,000,000,000が予約している。変更ならその1個を使えるが、新しい注文からは使えない。

注文番号2種×数量3種×価格4種×支払区分2種×承認2種の全96通りで、台帳の更新成否と拒否理由を生成ファクトリと照合。16通りは台帳上の受付が可能で、うち13通りが与信条件も満たした。元の台帳を更新せずに各組合せを試す。規則の引数の組合せだけを評価すると、全範囲で数量3行、在庫6行、与信48行の合計57行になる。

| 範囲 | 結果 |
| --- | --- |
| 全体 | 13通りのうち1件を提示 |
| 未承認の請求払い、単価500.005〜500.008 | 既存注文、数量1、500.005のみ。丸めると500.00 |
| 同じ条件で単価500.006以上 | 最小の矛盾は `Range(Quantity)` と `Credit` |
| 新規注文、前払い | 最小の矛盾は `Range(Quantity)` と `Stock` |
| 承認済みの請求払い、単価500.006以上 | 3通りのうち1件を提示 |
| 前払い、両方の注文番号 | 4通りのうち1件を提示 |

1.7.0 は6件とも終了2。試作では標準探索と外部 Z3 の双方で成立例・件数最小の矛盾・各規則を外した例を全列挙と照合した。除去例は表示された組の残りだけを満たす。受注の確定や最新在庫の再確認はアプリ側に残す。

## 精度と限界

[matrix.py](matrix.py) では長整数、金額、真偽値、名前付きの支払方法を含む20範囲、延べ917入力を調べた。整数で表した千分の一単位の期待値と規則6件の全64部分集合を使って独立に判定した。成立する範囲は13、矛盾は7。2種類の探索と2種類の最小性の計80検査で成立例、矛盾集合と除去例が一致。2件と3件の矛盾が併存する場合も確認した。

20行の各単価に100候補ずつあると全体は10の40乗通り。各行の単価を個別に指定する20規則なら合計2,000行を評価し、標準探索174区画、Z3 は1回の問い合わせで同じ解を得た。一方、20行の総額を1つの規則で判定する場合、局所的な組合せ数も10の40乗になる。既定の65,536行を超えるため両方式とも終了2で止まる。Z3 は表を組み合わせる段階で使うため、表の生成量は減らない。計算途中の例外や未指定の入力も未確定。価格の刻みや指定外の値に結論を広げない。

## SemanticsAnalysis との分担

[semantics.py](semantics.py) は [#637 の解析実装](https://github.com/Immutive/Immutive/tree/de1f694faad32c73669667a57ea6d72015a23aee8c002a4d6945e26f5294d4b6/docs/experiments/program-semantics) と公開された1.7.0を一時プロジェクトで組み合わせる。`AnalyzeWords` は同型の `long` 引数から `long` を返す分岐で残数3と0をソースと実装 DLL の両方から導けた。`bool` を返す正数条件、長整数と金額の条件、列挙値と承認の条件は両経路とも未対応だった。生成ファクトリは4件の受否と違反コードを区別した。

[試作](../../../products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs) は指定された各規則の入力だけを組み合わせて実メソッドを呼び、その成否を添字で引く。標準探索では入力区画を含む添字区間で真偽が一様なときだけ区画を決定する。Z3 には成立する添字の連続区間を送る。金額を実数に変換せず、丸めや判定順序も既存の C# が決める。どちらもアプリの規則と生成ファクトリで成立例を照合する。純粋で決定的かつ指定範囲で停止する規則が前提。

一般のプログラム解析を追加せず、宣言への対応付け、成立例と矛盾の説明を Invariants の開発ツールに置く。異なる型の引数から真偽を返す規則に対し、例外と丸めの意味を保って広い範囲の関係を取得できる段階で #626 の再利用を再評価する。StructuralView の編集、StateMachines の遷移、Purity の静的判定は変更しない。

## 再現

Linux x64、.NET SDK 10.0.405 と 11.0.101、Python 3.12、Z3 4.15.4。リポジトリのルートで実行する。#637 を含む Git 履歴、受注アプリの復元環境、[1.7.0 の nupkg](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.7.0)、別途導入した [Z3](https://github.com/Z3Prover/z3/releases/tag/z3-4.15.4) が必要。`PKG` と `Z3` にそれぞれ絶対パスを設定する。信頼できるコードのみを実行する。

```sh
work=$(mktemp -d)
probe=docs/experiments/invariants-typed
unzip -p "$PKG" tools/CompareInvariants.cs.txt > "$work/CompareInvariants.cs"
dotnet build "$work/CompareInvariants.cs" -c Release -o "$work/old"
dotnet build products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs -c Release -o "$work/new"
tool="$work/new/CompareInvariants.dll"
python3 -B "$probe/semantics.py" "$PKG"
python3 -B "$probe/orders.py" "$work/old/CompareInvariants.dll" --baseline
python3 -B "$probe/orders.py" "$tool"
python3 -B "$probe/orders.py" "$tool" --z3 "$Z3"
python3 -B "$probe/matrix.py" "$PKG" "$tool" --z3 "$Z3"
```

追試では [#647 と 1.8.0 の併用](combine.ja.md) により、独立した注文番号の規則を long 全域で確認した。
