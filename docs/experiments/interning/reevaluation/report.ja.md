# #314　どの構造をまとめてよいか

**明示した範囲で、対応するレコードの全項目を保って子から共有する方法を独立開発版に採用する。** [#592](https://github.com/Immutive/Immutive/issues/592) に実装を分ける。型別の正しい集合を持っている場合や、同じ値が同時に生きない用途での置換は勧めない。

## 採否を分けた事実

[#68 の承認済み仕様4・5](https://github.com/Immutive/Immutive/issues/68) の構造等価性と再帰的共有を維持した。[式木と強弱の検査](../report.ja.md)、[設定履歴の A→B→A](../history/report.ja.md)、[3形式と比較漏れ](../generic/report.ja.md)を再利用した。基準は main cc902270。第27版の方針で、2用途に共通の誤統合・子の出所の混同を取り除けるか、どの費用を伴うかを調べた。

- 商品のコードだけの比較で金額が消える。decimal の 1.0 と 1.00、double の正負ゼロなどは既定の値等価でも合流する。型別 HashSet も任意の比較器を取る通常の汎用表も、比較器の欠落を自動で判別できない。#68 では既定の等価性を変えずに別の構造判定が必要だった。
- 型ごとの比較器と収容順を手で合わせる対照を [Models.cs](bench/Models.cs) に置いた。再評価版では価格と接続設定で同じ Intern を使う。通常の汎用クラスが表を管理し、モデルの単一宣言から全位置引数の照合・ハッシュ・全子の再取込だけを生成する。項目の追加・不正な編集・修正を同じドライバーに通すと比較対象へ自動で入り、未対応型では生成が止まり、訂正で復帰した。ここが生成する理由である。
- [独立対照](tests/Program.cs)は表現をすべて直接読む。衝突、null、左右、NaN、負ゼロ、別の表に由来する子、履歴の往復、並行と Trim、強弱の回収を含む。親の構築状態は同じでも別の表の子をそのまま使わない。通常とサーバー GC の .NET 10/11 で成功。弱い代表の解放後は新しい参照になり、#579 と同じ ConditionalWeakTable の関連結果も再計算され得る。保存の版番号には使えない。
- [費用と生データ](bench/method.ja.md)。直近8版で価格が2版ごとに再出現すると強い表を含めて約377→159 KB、専用集合は144 KB。既存共有のある小変更は約49→71 KBに増えた。24版を通じて保持すると古い親も残る。測定した20条件の時間比の中央値は専用比 Strong 1.39、Weak 2.12。時間の優位や自動適用を主張しない。プロセスのピーク、弱参照のハンドル、glibc 指標の限界は測定手順に記載した。

## 静的検査と境界

- データだけの封印された位置指定レコードに限定する。未知の子・フィールド・継承・任意 getter・循環・過大な展開は拒否。内部の比較処理に利用者の Equals や演算子は使わない。展開した訪問数を上限とし、既存 DAG の各ノードを一度しか訪れない保証はない。
- [照合](review/Analysis/Program.cs)で現行 Immutability の判定を別に実行。全対象の葉と親は診断0、配列は親子とも IMM001、object は親子とも IMM002。Interning 側も両方を INTERN001 で拒否。製品側はこの閉じた形自体を静的に検査し、別製品の参照や二重指定を必要としない。任意の型についての証明には広げない。
- 生成後の他の partial と手実装は最終形状 Analyzer で拒否。無効化、偽装、反射、未検査の外部 DLL は信頼境界。モデルと実行時ライブラリとアプリは別 DLL にできる。子はモデルと同じコンパイルに限る。実行時型の走査や既定比較へのフォールバックを行わない。
- Invariants の Factory.cs は自前のプライマリコンストラクターを持つ形を受け付けず、同じコンパイルの他生成器から生成後の factory 本体は見えない。#68 の生成前検索の条件を満たせないので、検証の省略も生成前の共有も行わない。復号 API、実アプリへの組込み、公開は評価を広げず、元の条件を #314 に残す。

## 再現

SDK 11.0.101、.NET 10.0.16 / 11.0.1、Linux x64。このディレクトリで次を実行する。

```sh
for p in compiler tests sample review/Analysis; do dotnet build "$p" -c Release -warnaserror || exit 1; done
dotnet compiler/bin/Release/net10.0/Compiler.dll
dotnet review/Analysis/bin/Release/net10.0/Analysis.dll
for v in 10 11; do
  dotnet tests/bin/Release/net$v.0/Tests.dll
  DOTNET_PROCESSOR_COUNT=2 DOTNET_gcServer=1 dotnet tests/bin/Release/net$v.0/Tests.dll
  dotnet sample/bin/Release/net$v.0/Sample.dll
done
python3 bench/summary.py bench/data
```

エディタは Neovim 0.11.5 と roslyn-language-server 5.13.0-1.26514.10 を PATH に置き、同じプロセスで未保存の変更を4回行った。ビルド済みの生成器と実行時 DLL を明示参照した。

```sh
cd review/Editor
dotnet build Editor.csproj -c Release
nvim --headless -u NONE -l check.lua
```

int[] 追加で CS0311 と INTERN001、decimal への訂正で0件、再び int[] で同じ2件、long への訂正で0件。csharp-ls 0.30.0 での先行試験は有効な編集後も CS0311 が残った。dotnet build は成功。すべての IDE への対応や入力遅延は未確認。
