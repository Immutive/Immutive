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

## 1.1.3 の照合結果

[GitHub Release](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.3) と [配布実行 52871313303](https://github.com/Immutive/Immutive/actions/runs/52871313303) の試行1を対象にした。製品・版・コミットだけの一致で試験を採用すると、同じ版で別のビルドを数えるおそれがある。実際の配布バイト列と試行を固定した上で、実行記録、元の試験ファイルと照合した。公開直前に main の更新で停止した[先の実行](https://github.com/Immutive/Immutive/actions/runs/52870036628)は含めていない。

| 照合した入力 | SHA-256 または完全なコミット |
| --- | --- |
| タグのコミット | `cc9022704250f3f3d8a4c01ff6df9f8f68ad3e599f8396d8eb980102549a0db6` |
| 公開ジョブの目録 | `73fcd19869b2e15f701810df1e4d54a42b80146c1ef2e47e2f8aa9fac3a6351d` |
| 実パッケージ | `d268064f37926f2076ecb8a9cccae59adcc9eefd913686822e96c7385b59e056` |
| 品質情報 | `cd821ff86e68db9a27d64aac1878618b611f2b1af074d6dcb221397b719e3160` |
| 取得時に固定した run.json | `8a499c9d5696c1f3aeb7bf2be592fc5800683677ebfef436ad159b6c2f0c9432` |
| Linux の元 ZIP 18290522551 | `50896cd6cfd471c0a1d08a523b8430f73c364e0a114fd04132ee6a1d6e1f4198` |
| Windows の元 ZIP 18291870688 | `03c1b1679ddd63b9a39fca5042f0d2bdbaa7e1f660e3e3cf51a241a441d3ea50` |

照合用の既存コードは [1f252841](https://github.com/Immutive/Immutive/tree/1f252841078c4a3b5025ce820703834b241a0632b15ef1efda9d804bd80adc61) 時点のもの。実行情報を保存後、コマンドラインからの ZIP 取得がリダイレクト先で拒否されたため、GitHub 連携で上記 ID の原本を取得した。取得先に linux.zip と windows.zip を置き、archives で実行情報の再照合と両原本の照合を行った。ZIP は展開・再圧縮しない。保存期限後に原本がなければ、同じ実行の再検算は保留する。

### 分けて確認できたこと

- 添付の品質情報ではパッケージ識別・アセンブリ構成・依存範囲の3項目が合格。契約、カバレッジ、性能、互換性、導入費はこの情報だけでは未確認。公開署名は対象外。
- [Linux](https://github.com/Immutive/Immutive/actions/runs/52871313303/job/163677818907) で .NET 10 の903件、[Windows](https://github.com/Immutive/Immutive/actions/runs/52871313303/job/163678841015) で net48 の580件を元の TRX から照合。件数はソースの試験を含み、パッケージ利用側の試験数として合算しない。[両 OS の照合](https://github.com/Immutive/Immutive/actions/runs/52871313303/job/163680204520)も成功した。
- Linux で実行したソースのカバレッジを別々に検算した。本体は行 2,385/2,403、分岐 1,877/1,930。Analyzer は行 311/321、分岐 544/598。Windows や配布 DLL 自体のカバレッジへは転用しない。
- 配布候補を使った利用検査では1.0.0との API 互換性、.NET 10、.NET Framework 4.8、Linux x64 と Windows x64 のトリミングと Native AOT を確認。SDK 8.0.100 の Roslyn 4.8 で正常例と誤用23ファイルの VC001、VC002、VC003 を確認。4.7.2 は参照アセンブリに対するコンパイルまで。
- 同じ実行の限定的な配列コピー測定では要素本体 16,384 B に対し ValueArray 16,448 B、ImmutableArray 16,408 B。時間比の中央値 1.042、最小 0.974、最大 1.176。辞書・集合の性能を表さない。
- 公開後、再取得したファイルを唯一のパッケージソースにして eng/validate.py の check_consumer を実行。正常例は成功し、初期化子2例を含む誤用23ファイルは既定エラーで停止。さらに [#584 のテスト](https://github.com/Immutive/Immutive/pull/584) を Release でビルドし、出力の一時コピー内で本体と Analyzer の DLL を取得した各版のパッケージ内のファイルに置換した。`dotnet vstest Immutive.ValueCollections.Tests.dll --TestCaseFilter:FullyQualifiedName~DictionaryAndSortedSetFastPathTests` は 1.1.2 と 1.1.3 の両方で11例に合格した。

### 除外した入力と次の判断

- 1.1.3 の同じ表示版でも、3dac5204 と b7ffa9aa で行ったローカル full はコミットとパッケージの SHA-256 が異なり、2件とも別ビルドに分類した。再現時は各コミットで製品の通常の全検査を行い、artifacts を2つ保存して --local を繰り返す。test_mix.py ではコミットを合わせても SHA-256 の違いで除外できた。目録・件数・カバレッジとの不一致も拒否した。
- --experiment には [性能の測定コミット](https://github.com/Immutive/Immutive/commit/9ba7f3d952708b9d5ef29b59d0f19b2e0c55fee7cae5571c2bb0e2b8eab97987) に対応する [125件の CSV](https://github.com/Immutive/Immutive/blob/b7ffa9aa9e40bcea9ac66f75eee4bdf4ed63069b8dc7aae0d01f6ffeba4306c0/products/ValueCollections/docs/benchmark-results-9ba7f3d-competitive.csv) を指定した。別の入力で実行した [#578 の比較](https://github.com/Immutive/Immutive/blob/33ecc9e26be486501b6690b4a7dfd6e7a47e8e855ef6868b9e83b9956a641585/docs/experiments/sorted-lookup/README.md) も開発時の測定として扱う。
- 同一ビルドの検査を抽出する条件はこの1版で確認できた。導入の総費用や複数版の性能履歴、保管期限後の追試には別の根拠が必要。配布済みの品質情報は書き換えず、利用者向けの統合は #223 で検討する。
