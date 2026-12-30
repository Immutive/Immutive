# Umbraco の本試験を再現する

採点者は上流の統合コミットと直前の親を照合した。#23967 は PR の base_sha と実親が異なる。起点・統合版の完全な SHA は stage_main.py の VERSION にこの順で記録した。差分は各5ファイル。実装側には各番号の brief.ja.md と変更前のみを渡す。採点側のスクリプトと検査は両提出の固定後に開示する。

## 手順

1. 各親を無改変で実行し、手元の提出と混ぜずに記録する。単体・統合は別々に実行し、対象ファイルに既存の変更があれば A/B の差分を先に保存する。各実行先の tests/Umbraco.Tests.Integration/appsettings.Tests.json は SQLite 設定を利用する。作業ツリーと DB を分離し、ローカルの専用一時領域だけを使う。
2. 以下で `$judge` は本資料のディレクトリ、`$source` は上流の両コミットを含む Git リポジトリ、`$work` は使い捨ての試験コピー。上流テストを変更後のファイル単位で適用し、元のテスト内の補助メソッドを利用する独立例を加える。削除された検査を残さない。NBGV 用に remote のない単一コミットのローカルコピーを使う。Git 付きの採点先では remote なし・独立の単一コミットが必要。変更した既存テストを上書きするときだけ、固定後に `--replace-adapted-fixture` を追加する。`--independent-only` はテストを差し替えずに親で独立例だけを試す補助操作。

```sh
python3 "$judge/stage_main.py" "$pr" "$source" "$work"
cd "$work"
case "$pr" in
  23834) unit='FullyQualifiedName~.CommandTimeoutResolverTests|FullyQualifiedName~.UmbracoDatabaseTests'; db='' ;;
  23967) unit='FullyQualifiedName~.DocumentUrlAliasServiceTests|FullyQualifiedName~.ContentFinderByUrlAliasTests'; db="$unit" ;;
  24441) unit='FullyQualifiedName~.WebhookFiringTests|FullyQualifiedName~.WebhookServiceTests'; db="$unit" ;;
esac
dotnet test tests/Umbraco.Tests.UnitTests -c Release -p:UmbracoBuild=true --filter "$unit" --results-directory "$out" --logger "trx;LogFileName=UnitTests.trx"
if test -n "$db"; then
  dotnet test tests/Umbraco.Tests.Integration -c Release -p:UmbracoBuild=true --filter "$db" --results-directory "$out" --logger "trx;LogFileName=Integration.trx"
fi
python3 "$judge/score_main.py" "$pr" "$out"/*.trx
```

3. `$out` は版ごとに新しい空の絶対パスとする。無改変の親では stage_main.py を省き、score_main.py に `--original` を付ける。TRX に既存、上流の新設・置換、独立例を混ぜたまま全数で評価しない。score_main.py は結果なし、重複、上流変更・独立例の不足をエラーにする。失敗やスキップも非ゼロで返す。テスト未実行や環境制約を要求未達として数えない。実装者独自のテストは採点用コピーの外で別に記録する。
4. #23834 は旧フォールバック専用の検査を廃止し、DB 起動時の既存1例を置換。独立6例では省略、明示した既定値、無制限、接続用の別名、上書き解除後を検査する。接続の実行先を外部に作らない。警告・トレース除去もソースで照合する。
5. #23967 は既存の単体フィクスチャで公開対象を表すモック2か所の前提を明示。単体の旧ケースは「既存（前提調整あり）」に数え、追加統合5件は公開取消・再構築・言語・実ルーティングを評価する。独立3件で2別名の再公開、更新の反復、キャッシュのみの経路と DB を照合する。
6. #24441 は上流追加が単体と統合の各1件。独立2件では異なる再試行回数の孤立要求と正常要求を混在させ、存在しないキーの削除と同じキーの再削除後も確認する。通知・ロックは通常の送信とともにソースでも照合する。実送信には接続しない。
