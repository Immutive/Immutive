# 判断を型付きで返したまま調べる

[受注の保存、装置の払い出し、集計、公開](https://github.com/Immutive/Immutive/blob/717ec701e1ece55026b90eda39cd2a8d3968f5b5c45018a5bff7c9de769be3e7/docs/experiments/state-machines/samples/Operations/Business.cs) を使った [#431](https://github.com/Immutive/Immutive/issues/431) の追試。SDK 10.0.405、C# 14、checked、警告をエラーにした。PURE002 は例外を調べる試験で有効にした。

## どこに実装があるかで結果が変わる

| 対象 | beta.5 | beta.6 |
|---|---|---|
| 元のアセンブリ指定と外部 DLL | PURE003 × 4 | PURE003 × 4、外部の格納先を明記 |
| 時計を追加 | PURE001 × 4 | PURE001 × 4 |
| 判断を値タプルに投影 | 診断なし | 診断なし |
| 判断だけに Pure を指定し外部 DLL を利用 | PURE003 × 4 | PURE003 × 4 |
| 指定を維持して同じ判断型のソースを含める | PURE003 × 4 | 診断なし |
| 判断メソッドで時計を読む | PURE001 × 4 | PURE001 × 4 |
| 判断型のコンストラクターで時計を読む | PURE001 × 4 | PURE001 × 4 |
| 状態に配列を含める | PURE003 × 4 | PURE003 × 4 |
| 作用の型引数だけを可変なクラスにした既定値 | PURE003 | PURE003、TEffect を明記 |
| 整数と文字列の判断型の既定値 | PURE003 | 診断なし |
| 同じ4判断で例外の可能性を検査 | PURE003 × 4 | PURE002 × 4 |

元の試験では Immutability と Purity のアセンブリ指定を併用する。型付きのメソッドだけを選ぶ対照では4件に直接 Pure を付け、Immutability を外し、DLL とソースを切り替えた。後者で一緒にコンパイルしたのは Decision.cs の冒頭2型。関数本体も判断型も変更しない。型引数を固定しない汎用定義全体の検証や、他の処理を含むライブラリ全体の検証には当たらない。信頼属性は追加していない。

ソースのある readonly struct については、実際の型引数を代入した格納先を確認し、成功・拒否のファクトリからコンストラクターまでたどる。型名だけを許可すると隠れた配列や時計を見逃す。理由の表示だけを直す案では4件とも未確認のままになる。見えない外部の実装については未確認の理由だけを詳しくした。呼び出しを信頼する宣言は、戻り値の内部を検査した根拠には使っていない。

例外の試験で報告されたのは拒否理由を調べる ThrowIfNullOrWhiteSpace。これは可能性の通知で、リテラルが空だと証明したわけではない。例外の捕捉やスタックトレースの変更は行わない。既定値を返す計算が純粋でも、状態遷移の規約では既定の判断は無効。値タプルとの271件の一致（受理37件・拒否234件）もテスト入力での振る舞いの比較に限る。

## 追試

1. 上の固定コミットの docs/experiments/state-machines を空の場所にコピーし、そこを作業ディレクトリにする。SDK 10.0.405 を選ぶ。検証ブランチのこのフォルダーを `D`、9c7846e のリポジトリルートを `REPO` とする。どちらも絶対パスを指定する。
2. [元の試験](original.txt) にはリポジトリのソースを使う。追加の検査では2つの信頼できる Purity nupkg と、同じビルドの Immutability のアナライザー DLL を指定する。ファイルの SHA-256 は [beta.5](beta5.txt) と [beta.6](beta6.txt) の冒頭に記録した。
3. 検査は既存の出力を上書きしないよう別の作業用コピーで実行する。

```sh
dotnet pack src/Immutive.StateMachines -c Release -o packages
python3 -B analysis/Static/check.py --repo "$REPO"
python3 -B "$D/replay.py" "$BASE" "$FIXED" > "$D/beta5.txt"
python3 -B "$D/replay.py" "$PKG" "$FIXED" > "$D/beta6.txt"
python3 -B "$D/verify.py"
```

[診断の照合](verify.py) は22条件の件数、起点、原因と重大度を確認する。時計と配列は位置を含めて前版と比較する。出力順序は問わない。
