# #223　同じ版の複数ビルドを分けて照合する

この試作は既存の読み取り処理を呼び、候補の品質項目、実配布したバイト列に結び付く検査、ローカルの試験、開発実験を分ける。配布を実行せず、台帳や CI を変更しない。

## 入力を選ぶ

- 信頼するモノレポのチェックアウト、Python 3、Git（--no-lazy-fetch 対応）を用意する。ソース照合には検査時の完全なコミットがローカルで必要。対象リビジョンのコードはチェックアウトして実行しない。
- 取得済みの GitHub Release 添付物を bundle の下に release.json、packages/Immutive.ValueCollections.1.1.3.nupkg、quality/Immutive.ValueCollections.json の構成で置く。公開後のタグとコミット、publish ジョブの RELEASE_TAG、DIGEST、対象実行の対応は docs/release-route.md に従って別途確認する。
- sha は公開したコミットの完全な SHA、digest は確認済みの DIGEST（release.json の SHA-256）、run は公開に使った Product tag release 実行の整数 ID。配布物から期待値を作らない。
- local は製品の validate.py で full が成功したクリーンな作業先の artifacts 一式。verification.json が --check などで置き換わる前に、対応する nupkg、test-results、coverage-summary.json と一緒に保管する。local のコミットが sha と異なってもよい。
- experiment は本体の開発用ベンチマーク CSV、計測実行の context-measure.json など。配布パッケージとの対応を固定できない実測はこの引数で明示的に除外する。

## 先に実物とローカル記録を照合する

スクリプトのあるディレクトリから Bash で実行する。repo、bundle、sha、digest、run、local、experiment、out は確認した実行の値を使う。out にはまだ存在しない出力先を指定する。

~~~sh
base=(--repo "$repo" --bundle "$bundle" --manifest-sha256 "$digest" --version 1.1.3 --commit "$sha")
mix=(--local "$local" --experiment "$experiment")
python3 -B classify.py "${base[@]}" "${mix[@]}"
~~~

--local と --experiment は複数指定できる。この段階では release_job.status は unverified。ローカルの検査は同一バイト列でも local_only に残す。版、コミット、SHA-256 が一致しない場合は separate-build とし、異なる項目を mismatch に出す。

## 元のジョブと ZIP を固定する

GitHub への読み取り権限がある gh を使う。acquire.py は gh api --method GET だけを呼ぶ。最初に実行情報を取得し、既存の docs/quality.md と eng/vc_evidence.py の形式に絞る。

~~~sh
origin=(--repo "$repo" --out "$out" --run "$run" --commit "$sha")
python3 -B acquire.py metadata "${origin[@]}"
~~~

この処理は main の workflow_dispatch 初回成功を対象とし、実行、jobs、artifacts を取得する。公開ジョブの成功と Linux、Windows、比較の3ジョブ、元 ZIP の ID と GitHub が示す digest を確認する。取得した run.json と表示した SHA-256 を照合し、取得時の SHA-256 を元ファイルと独立して保存する。次の trusted にはその値を指定する。検査時に run.json から再計算した値を信頼の起点にしない。

~~~sh
python3 -B acquire.py archives "${origin[@]}" --source-sha256 "$trusted"
proof=(--source "$out/run.json" --source-sha256 "$trusted" --run "$run" --linux "$out/linux.zip" --windows "$out/windows.zip")
python3 -B classify.py "${base[@]}" "${mix[@]}" "${proof[@]}"
~~~

archives は同じ実行の情報を再照合し、Actions の artifacts/<id>/zip をそのまま保存する。linux.zip は valuecollections-linux-evidence、windows.zip は windows-compatibility。展開・再圧縮した ZIP は使わない。既存 ZIP があれば再照合する。失敗時は当初の固定値を維持し、同じ実行とコマンドで再確認する。取得不能、再試行の実行、欠損や不一致は未確認の理由として残す。ZIP を指定しない前段の結果からジョブ成功を推定しない。

## 読み取りと限界

- #235 の assurance.assess で、固定した candidate-v1 の3検査と、外部確認した目録から得た nupkg・品質 JSON の期待ハッシュを使う。作業中だけ生成する規則ファイルのハッシュは内部整合性の確認用。元の inventory の未確認項目も残し、公開版に添付した後も stage は candidate、publication_verified は false になる。
- #212 の eng.vc_evidence.verify に元の両 ZIP を渡す。#215 の eng.vc_coverage.verify は .NET 10 の Linux ソース試験を元の TRX、XML、集計設定、ソースと照合し、本体 runtime と analyzer の手書きの行・分岐を別々に検算する。両 OS の job_tests はソース試験を含む。配布物を直接実行した件数や Windows のカバレッジには使えない。
- 両 ZIP が一致した場合だけ API 基準 1.0.0、net48 試験、利用側、trim と Native AOT の記録を確認し、配列コピーの5組を製品の probe.summarize で再集計する。この検査は記録の照合で、処理の再実行や性能履歴の比較、採用コストの評価は行わない。
- ローカル full は #212 の TRX 集計と #215 の検算を再利用する。証拠一式の取得元はローカルのままで、API 基準のファイル名だけから公開済み 1.0.0 の真正性は判断できない。実験は名前と SHA-256 だけを記録し、値を足さない。
- 不完全な ZIP 指定や破損した入力は非ゼロで終了する。終了コード 0 も公開の判定には使えない。Issue には対象 SHA・目録と実物の SHA-256、照合できた記録とその範囲、別ビルド・実験の除外理由、不足分と再開条件だけを残す。元の ZIP やログに含むローカル情報を転記しない。

## ビルドや外部通信をせずに反例を確認する

~~~sh
python3 -B test_capture.py "$repo"
python3 -B test_mix.py "${base[@]}" --local "$local"
~~~

前者は GitHub の応答を模した入力で取得処理を検査する。後者は同じ版で実物の異なるローカル full を1つ渡し、照合済みの実物との分離、同一コミットで SHA-256 だけが違う場合、目録や試験件数・カバレッジの不整合などを確認する。反例は一時コピーで作る。
