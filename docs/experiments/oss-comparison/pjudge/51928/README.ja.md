# 11月の5機能のうち、単独で検査できる2経路

どちらも [Windows 実機の手順](../acceptance.ja.md) を代替しない。上流の指定する SDK 10.0.403 と WinUI によるビルドは未実施。補助側の SDK は 10.0.405、Release、net10.0。MSTest 3.8.3、テスト用 SDK 18.4.0、直接・推移は [小型設定検査](../settings/README.ja.md) と同じ 14 パッケージ。上流コードは一時ディレクトリにのみ抽出し、LICENSE、NOTICE.md、個別の権利表示を同じ場所に保持する。

## アクセント文字の説明

[抽出手順](description/probe.py) は文字列の候補を準備するメソッドと、文字ごとの説明・配列を作るメソッドを原文から取り出す。[独立試験](description/Tests.cs) では候補、Shift 状態、設定、文字名の取得だけを代替し、単一・結合・補助文字の 3 候補に対する名前の呼出し数、配列の長さ、順序、コードポイントを観測する。実際の ICU やキーボードイベント、描画の費用は含まない。

- 無効、有効、有効から無効への切替。親は 1/3、A・B・R は各 3/3。親は無効時にも名前を 4 回取得した。変更後は有効時 4 回、無効時 0 回。隠しているときに実際に処理を省くことを確認。
- R の上流専用の追加 2 件もこの環境で 2/2。名前の取得は代替なので、OS のデータの正しさの確認には使えない。A/B と比較する 3 件には算入しない。

## 貼り付け

[抽出手順](paste/probe.py) は TryCopyPasteAsync と Flush の実際の再試行ループを取り出す。[独立試験](paste/Tests.cs) はデータ、クリップボード、ロガー、キー送信を記録用に置き換え、非同期のスケジューラーだけを外して Flush を呼ぶ。実際のクリップボードやユーザー入力には触れない。

- 利用不能、初回成功、2 回失敗後に成功、5 回とも失敗を検査した。副作用順のみなら親も一致。情報ログを含む判定は親 0/4、A・B・R 各 4/4。5 回失敗でもエラーを 1 回記録し、完了通知、キー送信を各 1 回この順に行う。利用不能なら更新しない。代替データの目印をログに出していない。OS の同期コンテキストや実際のフラッシュ成功率は未測定。

## 再現

[再生](../../replay/powertoys.ja.md) 済みの使い捨てコピーを指定する。カレントは pjudge と pttrial のある作業ルート。`NUGET_PACKAGES` はローカルキャッシュの絶対パス、pttrial/global.json は SDK 10.0.405。各試行ごとに新しい短い英数字の `TAG` と対象ルート `TREE` を使う。R の文字説明だけは 1 行目の末尾に `--reference` を付ける。

```bash
python3 -B pjudge/51928/description/probe.py "$TREE" "pttrial/d$TAG"
python3 -B pjudge/51928/paste/probe.py "$TREE" "pttrial/c$TAG"
for tag in d$TAG c$TAG; do
    (cd "pttrial/$tag" && dotnet test -c Release -m:1 -p:UseSharedCompilation=false \
        -p:NuGetAudit=false -p:RestoreSources="$NUGET_PACKAGES" \
        --logger 'trx;LogFileName=run.trx' --results-directory results)
done
```

親の失敗も必ず記録する。UI 自動化による選択、表示、ログ出力、描画タイミング、WebView2、位置情報要求は元のプロジェクトで確認する。
