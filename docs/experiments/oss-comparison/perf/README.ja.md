# Umbraco 予備試験　設定の検証器単体

初回提出を固定したソースから、同条件でビルドした各版の実 DLL を指定する。変更前は API がないため対象外。測定器のビルドは SDK 10.0.405、実行は .NET と ASP.NET Core の共有フレームワーク 10.0.16。各群を別の空の出力先に配置し、対象 DLL がビルド先とバイト一致することを確認する。スクリプトは Bash と Python 3 の標準ライブラリを使用。DLL、ログ、obj と bin は手元にだけ保持する。

```bash
# 本ディレクトリで実行。A_CORE、B_CORE、REF_CORE、INVARIANTS は各 DLL のフルパス
dotnet --info
bash prepare.sh A "$A_CORE"
bash prepare.sh B "$B_CORE" "$INVARIANTS"
bash prepare.sh R "$REF_CORE"  # 統合版も含める場合
# 以下は全ビルド・検査の終了後に単独で実行
python3 run.py A B R > samples.jsonl  # A/B のみなら末尾の R を省く
```

prepare.sh はビルド後、別プロセスで各群の検証器を1個生成し、明示した期待値18組、設定名3通り、同一入力で2回の計108呼出しを obj/群/check.jsonl に保存する。拒否の理由は正値と同期条件に分け、キーと理由の文言、1件の失敗と集約メッセージの一致、例示の数値が正で1時間を割り切るかを確認する。例示のリストと句読点は群間で異なり得る。誤受理・誤拒否、例外、呼出し後の2プロパティの変更、結果の不安定性を記録し、逸脱で非ゼロ終了。起動時の DI、設定バインド、ログ、DB、ジョブ、他の外部作用はこの測定範囲外。

run.py は指定の順と逆順を交互に4組、毎回新規プロセスで直列実行する。動的な最適化段階の違いを抑えるため DOTNET_TieredCompilation=0。各回とも入力と検証器の生成後、IValidateOptions.Validate(null, 設定) と Succeeded の読み出しについて、初回の同期有効60秒、次いで先頭8入力（成功4、正値違反2、同期違反2）を順に4万回ウォームアップし40万回測定。先頭と反復で入力分布が異なる。初回には呼出し時の JIT 等が入り得る。反復はループ・配列取得・成功数集計込み。成功数は検査済みであることを終了コードで確認する。

各行に組・群・生値（時計周波数と経過 tick、現在スレッド割当 B、前後の GC.GetTotalMemory(true) 差 B）、換算値を記す。最後は各群の中央値。cold は初回、per_call は反復総量を回数で割った値。batch_heap_B は反復全体の生存ヒープ差であり、GC とプロセス内の他の活動の影響を含み負にもなる。計時・割当の区間に強制 GC と出力処理は含めない。起動全体、長期の保持、運用時の性能や一般的な同値性は推定しない。

## Core の導入時ビルド

検証器の測定を全て終えた後、同じ提出で A → B → B → A の順に別プロセスで下記を実行。初回の製品を使い、復元・スキーマ生成やテスト実行の時間を除く。シェルでコマンド前後の `date +%s%3N` の差を記録した。アプリ全体のビルドではない。パッケージキャッシュと OS のファイルキャッシュは温まっている。各回で差分ビルドを避けるために Rebuild を指定する。

```bash
# 復元済みの各予備提出で実行する
export DOTNET_PROCESSOR_COUNT=4 DOTNET_CLI_USE_MSBUILD_SERVER=0 MSBUILDDISABLENODEREUSE=1
dotnet build src/Umbraco.Core -t:Rebuild -m:1 -c Release --no-restore -p:UmbracoBuild=true -p:UseSharedCompilation=false -p:RunAnalyzers=false -p:GenerateDocumentationFile=false -p:EmitCompilerGeneratedFiles=true
stat -c %s src/Umbraco.Core/bin/Release/net10.0/Umbraco.Core.dll
find src/Umbraco.Core/obj/Release/net10.0/generated -type f -name '*.cs' -printf '%s %p\n'
```

generated 以下の .cs をバイト数で集計し、Immutive.Invariants.Generator 以下を内数で示す。AssemblyInfo など SDK の他の生成物は含めない。常駐するビルドやテストプロセスがなければ開始できる。時間は共有ホストの状態にも左右されるので、[2組の記録](build.csv) をそのまま示す。
