# 失敗した書き込みを再試行できるか

[実モデルの検査](../model/README.ja.md) と別に、ISettingsService、SettingsService、IPersistenceService、PersistenceService の 4 ファイルを各版から直接コンパイルした。代替の [設定型](Inputs.cs) は単純な整数・配列と JSON から除外した一時状態を持つ。通知をデリゲートで代替し、ログを出さない。DLL はテスト用、実サービスを丸ごと起動しない。

上流の PersistenceServiceTests（Release の 5 例）を動かし、A・B・R は次の [独立例](Checks.cs) も実行した。後者のうち実際のファイルでの 1 例は、固有の作業フォルダーを使い、他の 5 例は保存先をメモリ上の記録に置き換える。

- 保存に関係のない状態と等価な配列の更新では書かず、通知は指定に従う。
- 値を戻す操作と、同じ値での明示保存は書く。
- 変更した値の保存失敗後、同じ値の更新でも再試行する。
- 明示保存で失敗したときも同じ値で再試行する。
- ディレクトリになっている出力先で失敗した後、空のディレクトリを取り除き同じ場所に保存して読み直す。さらに非オブジェクトの保存を拒否し、前の値を再度読み出す。
- 32 回の並行インクリメントで最終値と保存順を検査する。スケジューリングの全パターンは試さない。

[実モデルと同じ環境](../model/README.ja.md) で実行する。同表から Moq、Castle.Core、System.Diagnostics.EventLog を外した 14 依存を使う。SOURCE は対象のルート、FIXTURES は親なら親、他なら R のルートでそれぞれ絶対パス。親だけ BASE_ONLY=true、その他は false。各版で空の出力先 WORK を使う。

```bash
cp pjudge/settings/{Checks.cs,Inputs.cs,Services.csproj} "$WORK/"
cd "$WORK"
mkdir tmp
export TMPDIR="$PWD/tmp"
dotnet test Services.csproj -c Release -m:1 -p:UseSharedCompilation=false \
    -p:RestoreSources="$NUGET_PACKAGES" -p:NuGetAudit=false \
    -p:SourceRoot="$SOURCE" -p:FixtureRoot="$FIXTURES" -p:BaseOnly="$BASE_ONLY" \
    --logger 'trx;LogFileName=check.trx' --results-directory "$PWD/results"
```

親は 5/5、A・B・R は 11/11。実モデルの結果と同じ 5 例がある。両方の通過数を足さない。
