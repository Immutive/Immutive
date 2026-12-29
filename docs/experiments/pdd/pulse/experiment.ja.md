# PDD Kit の C# バックエンドを単独で試す

[Immutive の Budget.Ordered](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Model.cs#L20-L33) は Minimum と Capacity が等しければ受理する。1 行の private メソッドをそのまま別の静的クラスに移し、事後条件 `Result == !(minimum > capacity)` を手で 1 行加えた。元の record、Immutive 属性、生成 Factory、プロジェクト参照、配布物は証明対象外。無加工の Model.cs 単独では Immutive 等を解決できず、palcs は CS0246 で終了した。製品のビルド失敗を意味しない。

| 意図的に変えた箇所 | F* の対象モジュール | Kit trust | Release で (1, 1) | 検証 4 工程の秒数 | Release ビルド＋3 例の秒数 |
|---|---|---|---|---:|---:|
| 原型 | 成功 | 成功 | true | 19.252 | 3.511 |
| 実装だけ厳密不等号 | 不成立 | 拒否 | false | 17.305 | 3.368 |
| 実装と契約をともに厳密不等号へ変更 | 成功 | 成功 | false | 17.515 | 3.475 |
| PAL 定義時のみ原型、それ以外は厳密不等号 | 成功 | DRIFT | false | 16.461 | 3.339 |

F* の成功は、変換された Pulse 条件が任意の符号付き 32 ビット整数の組について成立したことを示す。C# からの変換、ライブラリ、公理、F* とソルバーの正しさは仮定した。不成立の例では SMT が証明できなかった。反例は独立に選んだ境界入力を Release の実メソッドで再生して確認した。残りの (1, 64) と (64, 1) だけでは 3 変異を区別できなかった。この規模と変異の選び方から一般の検出率は推定できない。

検証 4 工程は palcs、F*、[Kit の trust と il](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/docs/agent-guides/backends.md#L331-L338)。全件で il の専用ビルドには PalLang 呼び出しが残らなかったが、別にビルドした Release DLL の参照一覧には Pal.Annotations が残った。これだけでメソッド実行時に読み込みが必要かは判定できない。原型の内訳は 1.677、0.987、7.617、8.971 秒。各ケース 1 回の実時間で、プロセス起動を含む。事前の試行があり、SDK の初期化やキャッシュ・並行作業の影響を含み得る。ダウンロード、ドライバの構築、仕様決定、AI と人の工数は含めない。

## 再実行

Linux x64、Node 24.22.3、.NET SDK 10.0.405、Python 3、bash、curl、OpenSSL、GNU tar、sha256sum を使用した。空の作業用ディレクトリで実行する。EVIDENCE と IMMUTIVE は本ファイルのディレクトリと上記コミットのチェックアウトの絶対パスに置き換える。prepare.sh は試行時に個別実行した取得・照合・展開の操作をまとめた。アーカイブ合計は約 216 MB、展開後を合わせて約 1.1 GiB の空き容量が必要になる。

```bash
bash "$EVIDENCE/prepare.sh"
bash "$EVIDENCE/direct.sh" "$IMMUTIVE"
python3 "$EVIDENCE/run.py" "$IMMUTIVE"
```

direct.sh は単独ファイルの拒否を確認する。direct.txt はその冒頭 5 行。run.py は固定ソースのハッシュを照合し、作業用の run-* ディレクトリ内で 4 件を試す。results.json に判定、翻訳の抜粋、Release での呼出結果、段階ごとの秒数を収録した。PDD Kit の knowledge 出力を参考に、PATH 上の SDK から直接固定の palcs、F* と同梱 Z3 5.3.0 を起動した。Kit CLI は knowledge、trust、il を実行した。Kit 専用の SDK 自動導入、ready、計画・敵対的レビュー、変異品質ゲート、CI 配置を含む一連の手順は試していない。ソース、CLI、依存の取得は固定コミット・アーカイブのハッシュに基づく。製品のファイルを書き換えない。
