# 片側だけ応答した依頼をいつ修復できるか

[#423](https://github.com/Immutive/Immutive/issues/423) ・ [C#](Partial.cs.in) ・ [実行結果](partial.txt) ・ [前回の比較](README.ja.md)

A が成功し B の応答が消えたら、A はそのままにして B の元の依頼を調べる。再送が許されず未着としか分からなければ保留を続ける。未適用を確かめ、**旧依頼の将来の適用も遮断した後**に限って、新しい版から B だけの修復を始められた。

[対象 RC](https://github.com/Immutive/Immutive/tree/4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba/products/StateMachines) の [装置と取込み](https://github.com/Immutive/Immutive/blob/4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba/products/StateMachines/samples/Operations/Business.cs) を実行した。[#459 の停止の隔離](https://github.com/Immutive/Immutive/blob/3db99acac021035efc56df219d94886758355e06d7cb5b3eed7a95232ba93f54/docs/experiments/state-machines/tests/Isolation/README.ja.md) と [#479 の保存層の手書き比較](https://github.com/Immutive/Immutive/blob/b372ecc3f45a94978193df99270d23a0b9a6b068811c8a58c7dd4e0fbe812d5a/docs/experiments/state-machines-rc1/README.ja.md) を踏まえ、今回は同じ IndependentGroup を使い、アプリ側で先に受領記録を照会する手書きの手順と、まず Resume に再送判断を任せる手順を比べた。

## 判定の根拠

資源 A・B の依頼 ID は同じ。独立した在庫は各 8 − 2 = 6、取込みは各 3 件で合計 1 + 2 + 4 = 7 を期待する。各資源の外部作用が最後にちょうど1回、途中は高々1回という条件を両方に課した。B の初回は適用済み・未着・遅延、保証は重複排除で保持4 tick・保証なし・重複排除で保持不明、再開は1・2 tick、受付は正逆の各36履歴。再送判断の上限と判断から到着までの上限は各2 tick。保持4なら 1 + 2 < 4 のみ再送でき、2 + 2 では失効し得る。全期間の自動完了を保証できる設定はない。

- 初回の A は確定、B は保留。再オープン後に一括で再提出しても無送信。B の入力差し替え、定義変更、A のキーを使う照合は Conflict。取込みは先頭2値を交換しても合計と作用は同じになるが入力の同一性を失う。異なる依頼は Busy。
- B を自動再送できないときは NeedsReview。受領の記録があり、有害な重複が今後も起きないと確認できた場合だけ Applied。ここでは適用済みの初回以外に未処理の配送はない。空の照会だけなら元の版0が残り、修復は Busy。受け手が原子的に未適用を確かめて旧キーを永久に遮断すると、NotAppliedAndFenced で版1に進む。応答を失った想定で再オープンし、元の結果が NotApplied のときだけ別の固定 ID で修復する。版0からの修復は Conflict、版1なら版2に進む。元の遅延分をこの時点で到着させ、もう一度開いて修復を再提出しても作用は増えなかった。
- **前提を外した反例**では、A の受領参照に B のキーを付け直して Applied と主張すると B の作用は0回。未着を未適用かつ遮断済みと主張して修復すると遅延到着で2回。両業務ともローカルの最終値は期待どおりで、この値を外部結果の根拠にすると誤合格になる。これらは呼出し側が虚偽の証拠を渡した場合の反例。

## 保持の起点を訂正した追試

[初版](https://github.com/Immutive/Immutive/blob/3813627b6c1685d7f16eebc398d782f21d2c867955881e6830ea91aae1f1ad88/docs/experiments/business-composition/Partial.cs.in)は B の重複排除を時刻0から判定し、A と修復キーの再受信も対象にしていなかった。独立レビューで、時刻1に初めて適用した依頼が時刻4で再適用される反例を発見した。各キーの初回適用を保持の起点に修正した。装置・取込みとも A、B、修復の各キーで、時刻1に適用、4では増加せず5で保持が切れることを別枠で確認。B は時刻0の初回を落とした。期限後の直接送信は受信側を検査する故意の操作であり、再送の推奨には使わない。既存の履歴は時刻0〜2のみで回数と採否は変わらなかった。以下は修正後の再測定。

## 何が減ったか

両業務とも各36履歴で不一致0。各手順で20件を遮断後に修復した。手書きの先行照会は外部照会36件、再送4件。Resume 優先は外部照会30件、再送6件。後者は6件が照合処理に進まず自動完了した。前者では2件を受領記録で閉じて再送を省いた。受領照会と再送の費用が分からない段階では、手順を増やさず Resume を優先する。

| 2資源1組 | 通常（共通） | 復旧（先行照会） | 復旧（Resume 優先） |
| --- | ---: | ---: | ---: |
| 払出しの中央値 ms / 平均割当 B | 26.62 / 23,696 | 46.62 / 61,834 | 41.99 / 61,203 |
| 取込みの中央値 ms / 平均割当 B | 31.57 / 25,467 | 61.83 / 64,910 | 42.63 / 64,245 |

通常は作成済みの組で2件とも確定する Execute。復旧は上の入力差し替え検査、2回の再オープン、照合と必要な修復まで。初回送信、定義差し替えと最後の再読込は除外した。各履歴1組、測定順は交替。先行照会と Resume 優先の時間比は装置0.43〜2.49、取込み0.38〜4.97。時間の優劣は判定しない。割当は現在スレッドの管理メモリ。保持は各組の DB 2ファイル長の合計で平均24,576 B。長期の増分・ネイティブメモリは未測定。構築、解析、履歴生成の単発値は実行結果に分離した。初回 JIT と解析時の表示名生成を含む。

## 根拠を再利用する条件

[#361 の判定単位](https://github.com/Immutive/Immutive/blob/705b1bcd79c07a9c63499e4ae3ac311272f466fd7ef9db39dd924d650220c880/docs/experiments/recovery-recheck/README.ja.md) には、B の入力・元の版・定義に加え、受信先・キー・作用の対応、重複排除と時計、未適用の判定と遮断の不可分性を含める。B の遮断が撤回されれば B の修復と組全体の完了を再検証する。A の独立性も失われれば A の結果も見直す。外部の実装、遮断の永続性、通信、実機、プロセス停止、共有在庫、2件一括の原子性は未検証。仮想時計上で再送と修復は直ちに到着し、遅延した初回も再開と同じ tick 内に着く。

確定後の監査には差が残った。[個別の記録](https://github.com/Immutive/Immutive/blob/4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba/products/StateMachines/src/Immutive.StateMachines/OperationJournal.cs#L141) は FindResolution で参照を取得できる。[一括版](https://github.com/Immutive/Immutive/blob/4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba/products/StateMachines/src/Immutive.StateMachines/IndependentGroup.cs) と For の戻り値に同等の読取口はない。元の証拠を再提出すれば結果が戻り、参照を変えると Conflict。監査のために照合参照が必要なら外部にも残すか個別の記録を使う。一括保存のまま参照の再取得が必要な場合は、資源と依頼 ID での読取りを改善候補にする。

## 再現

このディレクトリで `python3 -B partial.py`。固定した main の Git オブジェクトが必要。[スクリプト](partial.py) はローカルの 0.1.0-rc.1 を一時フォルダーで作り、同梱の業務判断とプロジェクトが元の版に一致することを確認し、新しい NuGet キャッシュで実行する。Linux x64、AMD EPYC 9V74、SDK 10.0.405、.NET 10.0.16、SQLite 3.53.1、共有環境。DB は試験ごとの一時ファイル。実際の業務データと送信先は使わない。
