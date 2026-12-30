# 受注と工場の呼び出し側を比較する予備試験（#328）

**問い**　単一モデルの条件をライブラリに任せると、複数の値をまとめて扱うコードでも、初回の受理・状態の保持と仕様変更後の回帰が改善するか。選択した入力の受理条件と、他の値を残す責務を分けて観察する。

元の要求は [受注の差し替え](../../../examples/BusinessDataManagement/README.ja.md) と [工場の部分適用](../../../examples/FactorySimulator/README.ja.md)。前者を単一 SKU の複数明細、後者を2台の速度に限定した。整数速度の上限、[境界変更](prompt/change.md)、保存の注入点はこの比較用。両課題で共通の返事を使うが、確定単位は異なる。ストレージが false や IOException を返したとき永続状態は不変と仮定する。実 SQLite の原子性、競合の解消、外部システムの再送契約、工場の UI と履歴、任意の C# の正しさは対象外。

## 試行前に固定する条件

基準は main の `3442c45ccf1e00c5bd91d6c52c9b7ee181df683b48868d6172a87dbeb559528b`。各群1つの新規コンテキストで2課題を解く。同じ課題間でコード・失敗・期待値を渡さない。各群内では2課題が同じ文脈を共有する。4コンテキストで各課題1回ずつ。診断後の修正や採点時の繰返しを独立実装数に足さない。

|群|条件|実装順|
|---|---|---|
|A|標準 C# と .NET のコレクション|受注 → 工場|
|B|同上 + FluentValidation 12.0.0|工場 → 受注|
|C|同上の標準機能 + Immutive.Invariants 開発版|受注 → 工場|
|D|C + 開発版の CompareInvariants --explore（#54、#422、#434）|工場 → 受注|

1. 評価者が後述の準備を終えたら、実装者には自分の作業ディレクトリと実行コマンドだけを渡す。共有ファイルシステム上の指示による分離。AI に評価者の会話、既存アプリの実装、採点コード、他の群の試行、将来の要求、外部資料を見せない。通常のソース参照先に採点プロジェクトを含めない。
2. 各実装者は `python3 "$runner" start .` を1回実行してから Task.md と Contract.cs を読む。B は検証 API の説明、C/D は製品の公開例を抜粋した Example.txt がある。すべて同じ契約だが使い方の資料量は異なる。C/D で差分比較の対象となる2型の形を揃える。変更・診断は初回の提出後に段階的に公開する。
3. 提出は `python3 "$runner" submit .` を各段階1回、計3回。各段階の自己ビルドは `dotnet build -c Release --no-restore --disable-build-servers` 最大1回。D の2段階目は自己ビルドの代わりに `python3 "$runner" compare .` を1回（ビルド1回と2型の比較）。各群の目安600秒、追加課金なし。提出後は Next.md を読む。コンパイルできない提出も失敗に含め、隠し検査のヒントは渡さない。
4. 初回は App.cs、次は同じ App.cs の規則変更、最後は変更後の App.cs を固定し [クライアント](prompt/Client.cs) の2つの意図的な欠陥を [障害報告](prompt/diagnosis.md) から修正する。自己ビルドの失敗・修正回数は実装者の報告と突き合わせる。障害復旧は各段階で実行し、AI が偶然起こした欠陥と意図的な変異を区別する。
5. 評価者が別ディレクトリで再ビルドして初めて [受入検査](judge/Program.cs) を実行する。初期、変更後、変異、修正後をそれぞれ採点。各課題の初回合格はビルド成功かつ全ケース合格。どの群も、効果の主張や製品変更には独立した再現が必要。1試行の差や全群合格だけならモデル差や有意差の評価に進まない。

## 評価者の再実行

このディレクトリで SDK 11.0.101 と .NET 10.0.16 を使った。手元だけの feed を使い、公開版と同じ番号の開発版を専用キャッシュに閉じ込める。配布はしない。

```sh
mkdir -p artifacts/feed
dotnet pack ../../../products/StructuralView/src/Immutive.Invariants -c Release -o artifacts/feed
curl -fsSLo artifacts/feed/FluentValidation.12.0.0.nupkg \
  https://api.nuget.org/v3-flatcontainer/fluentvalidation/12.0.0/fluentvalidation.12.0.0.nupkg
python3 calibrate.py
runner="$PWD/pilot.py"
trial=$(mktemp -d)
for g in A B C D; do python3 "$runner" prepare "$trial/$g" "$g"; done
# ここで各実装者が自分の "$trial/$g" 内で上記の3段階を実施
for g in A B C D; do python3 "$runner" grade "$trial/$g" --measure; done
```

[較正用の実装](judge/Calibration.cs.txt) は採点や実装者には渡さない。calibrate.py で2課題の成功、クライアント変異の検出、修正、2型での差分探索を事前確認する。ツールは前後の挙動の差を示し、正解は選ばない。終了値1は差の検出。評価者は信頼できるコードに限り実行する。

## 読み方

- 手計算した代表・境界値、保存結果を変えた入力、直前の返事を使う再試行を照合する。期待する受理・拒否、save の回数と内容、返事、拒否・競合・障害後の状態、例外の伝播をすべて要求する。隠し入力の一部で差がないことは同値性の証明にならない。
- Cases は呼出し数。Failures は1呼出しに問題が複数あっても1件。FalseAccept と FalseReject は不正入力の成功と有効入力の Invalid。WrongSave は回数・引数、FailureStateLost は失敗後の状態差または返事の欠落。問題別の列には重なりがある。成功時の状態差も Failures に含む。
- elapsedSeconds は start から各提出直前までの経過秒（前段階の提出ビルドを含む）。buildSeconds は復元済み実装プロジェクトの Release 再ビルドを起動から測る。changeHunks は初期と変更後の App.cs の等しくない連続範囲数。`--measure` は双方が全件合格した段階だけ、成功、拒否、競合、IOException 各1回を1,000組、予熱1回後の5標本で計測。medianNs と medianBytes は1操作あたりの時間と実行スレッド上の割当の中央値。例外費用、受注の引数生成を含み、外部 I/O は含まない。短い試行の順位を性能の結論に使わない。
- 無観測のトークン、費用、人の介入・レビュー時間は不明。試行時間、ビルドや各操作の実行時間を人の負担に換算しない。任意実験であり、リリースの要件や管理用 CI は追加しない。
