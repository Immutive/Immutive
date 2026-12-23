# 開発コマンド

[English](README.md) ・ [エージェントの開発原則](../AGENTS.md) ・ [検証手順](../docs/verification.ja.md)

Python 3.12 と Git を用意し、リポジトリのルートで [dev.py](dev.py) を実行します。途中で失敗すると、次の処理を実行せず非ゼロで終了します。検査の一覧は `python eng/dev.py check --help` で表示できます。

```sh
python eng/dev.py resume
python eng/dev.py trace
python eng/dev.py context --change "HiddenChangeCount"
python eng/dev.py context --path site/Scenarios/Case49.cs
python eng/dev.py check quick
python eng/dev.py check bookmarks --base origin/main
```

| `python eng/dev.py` に続ける指定 | 確認すること |
|---|---|
| `resume [--github]` | 設計と Git の状態を確認。着手・再開時は GitHub の公開版と未完了課題を追加します。 |
| `report progress` | [GitHub 運用](github-operations.ja.md)の一覧、次の操作、判断・実機待ち、保留と再検討条件を表示します。 |
| `check github [--release 番号]` | 全件と移管を照合し、指定時は配布候補のマイルストーンも確認。`--warn-only` でも取得失敗はエラーです。 |
| `check issue 番号` / `check roadmap` | 個別の受入条件と追跡先、またはロードマップ、親子関係、分類を確認します。 |
| `check handoff` | 完了報告の前に進捗と全件の検査をまとめて実行します。 |
| `trace [--base REF] [--roslyn] [--proposal FILE]` | 目的とコードの関係、整理候補を HTML と JSON に出力します。 |
| `context` | 変更内容、ファイル、Git 差分から設計と検証先を検索します。 |
| `check quick` | [verify.py](verify.py) のビルド前までの検査。Python のテスト、プロジェクト一覧、日英の原稿と実例、必須の準備へのリンク、節の対応を確認します。.NET のビルドは不要です。 旧サイトに載る見出し（ベンチマークを含む）を変えた場合は、[準備](../site/README.ja.md)後に `python -m unittest discover -s site` で目次の文言も検査します。 |
| `check contracts` | 軽量検査に続いてビルドし、仕様、実行例と配布物を検査します。`--aot` を付けると Linux x64 の Native AOT を検査します。 |
| `check bookmarks --base REF` | 旧ガイドのパス、見出し ID、明示したアンカーを作業中の原稿と照合します。サイト用の Markdown 処理パッケージを使います。 |
| `check website` | [v1 サイトの準備](../website/operations.ja.md)後、日英のガイド、API、実行プロジェクト、ブラウザーと版切替を検査します。公開操作は行いません。 |
| `check blazor` | .NET 10・11 の[検査アプリ](BlazorModes/Host)をローカルで起動し、Interactive Server・WebAssembly・Auto で検証、フォーカス、Undo、Redo、保存を確認します。[Playwright と Chromium](../site/browser-requirements.txt)を使用し、タッチはエミュレートします。 |
| `check site --base REF` | 旧リンクの検査、サイトのビルド、Chromium での操作を順に実行します。[準備と期待結果](../site/README.ja.md) |
| `check browser` | 手元のビルド済みサイトでブラウザー検査を繰り返します。入力を変更したら `check site` で作り直します。 |
| `check invariants-quality` | 単独パッケージの品質、カバレッジ、再ビルドと増分の差を検証し、[品質報告](quality/README.ja.md)を生成。履歴の追記照合には `--base SHA`、検証済み配布物には `--feed DIR` を指定する。 |
| `check packages --output artifacts/packages` | 開発版の全 7 パッケージを同じ版で新規ディレクトリに作成し、単独参照と導入を検査する。 |
| `check candidate pack --feed artifacts/candidate` | [未公開の 1.0.0 候補](../docs/distribution.ja.md)を一度だけ作り、一覧の SHA-256 を `apps`、`desktop`、`website` の検査に渡す。 |
| `check release PACKAGE --sha256 HASH` | ダウンロードした配布物を配布用ワークフローの SHA-256、手元のタグと Release ビルドに照合する。[手順](../docs/distribution.ja.md) |
| `check products` | 配布対象、タグ、依存下限を表示する。0.x は開発専用。 |
| `check rehearse --feed DIR --sha256 HASH` | 既存の候補で 6 件と下限の復元を試す。公開しない。 |
| `check nuget VERSION --sha256 HASH` | GitHub の公開版、タグと配布物を照合する。`--published` を付けると NuGet.org の署名と両 SDK での導入も検査する。[手順](#github-の配布物を-nugetorg-で公開する) |
| `check published` | [版別サイト](../website/operations.ja.md)の既定版と NuGet の旧入口を HTTPS で開き、開発版を HEAD と照合します。ZIP、日英の検索、入門、C# の動作を検査します。公開処理は行いません。 |
| `check pr NUMBER` | Issue と受入条件の不備は警告します。認証済み GitHub CLI で、作業ツリー、同一リポジトリの main 宛て PR、早送りの可否、競合、最新の Verify を照合します。統合前にレビュー内容と最新のコミットを確認してください。 |

`check bookmarks` と `check site` の `REF` の既定値は手元の `origin/main` です。自動取得はしません。同じ版を指す場合は以前のコミットを指定します。CI は PR の比較元か更新前の main を使います。見出しを変えたら `<a id="old-heading"></a>` で旧リンクを維持できます。両方の原稿を現在の規則で変換するので、URL や見出し ID の生成規則を変える場合は生成済みのサイト同士も照合してください。

`check site` と `check browser` に `--full` を付けると、全入力、検索先、4 種類の画面幅を手元で検査します。通常の CI は Chromium で全例の入力 7 と 33、.NET で全入力を確認します。使いやすさの評価は別途必要です。

## 環境ごとに編集の結果を照合する

[`check blazor`](verify_blazor.py) は Release ビルドした同じ[生成フォーム](BlazorModes/Client/Editor.razor)を手元の Chromium で開きます。操作可能になった時点のレンダラーを確認し、Auto では初回の Server と WebAssembly 取得後の WebAssembly の両方を検査します。数量が 0 なら保存できず、言語を切り替えても入力値とエラーの関連を維持します。モデルの既定リソースは英語で、英語ブラウザーでも日本語のサテライトアセンブリを読み込むように[ホスト](BlazorModes/Host/App.razor)で指定しています。訂正後に Undo でエラーを復元し、Redo で訂正後の値に戻します。実機のタッチ操作と読み上げは[別に確認](https://github.com/Immutive/StructuralView/issues/191)します。

#191 のキーボード操作を手元で確認するには、リポジトリ直下から検査アプリを起動します。

```sh
dotnet run --project eng/BlazorModes/Host -- --urls http://127.0.0.1:5087 --environment Development
```

`http://127.0.0.1:5087/server` を開き、`/wasm` と `/auto` でも同じ操作を確認します。Tab で **Edit scores** に移り、Enter で表を開きます。2 番目の 5 だけを 6 に変更し、Tab で確定します。**Scores** 内の **Move second score up** で `[6, 5]` になり、**Undo** で `[5, 6]` に戻ります。**Saved scores** は同じ欄の **Save** を押すまで `[5, 5]` のままで、保存後に `[5, 6]` になります。保存先はメモリで、再読み込みすると初期値に戻ります。

`python eng/verify_editing.py` は配布物を作り、[手書き版](ManualShipment.cs)と生成版を[同じ Blazor 画面](EditingRender.cs)に接続します。初期表示、不正入力、取消、訂正、保存後を照合してから、空行と行コメントを除く物理行数を表示します。手書き版では編集用の型と呼び出し、生成版では編集属性を置いた行と呼び出しを数えます。共通のモデル、スキーマ、UI、保存、テストを除き、このモデルの更新処理を結び付ける記述だけを比較します。

`python eng/verify_editing.py --measure` は同じパッケージを使って、秒入力の直接バインドと型付き変換を1万回、固定条件と列指定の抽出・整列・グループ化を50行と1万行で比べます。保存値、行キー、見出し、表示中のページを照合したうえで経過時間と実行スレッドの割当量を出します。Blazor の HTML 描画、Windows の画面操作、ブラウザーの DOM は別々の測定です。

`python eng/verify_desktop.py` は Windows の例をビルドします。Windows では両方の UI で、保存を拒否した後の再試行と一時ファイルの再読込まで確認します。`--clipboard` はクリップボードを上書きするため、使い捨ての Windows 環境でだけ指定してください。実際の Excel、読み上げ、タッチ、倍率の異なるモニターでの操作は、[Windows の手順](../docs/editing.ja.md#windows-で同じデータを共有する)と[受入項目](https://github.com/Immutive/StructuralView/issues/191)に沿って確認します。

## 目的から実装をたどり、廃止の影響を調べる

```sh
python eng/dev.py trace
python eng/dev.py trace --base origin/main
```

採用前の要件を調べる場合は、Issue 本文を UTF-8 でローカルに保存します。次の表を一つ含め、表の後に空行を置きます。関連例がなければ「なし」、検証先はリポジトリ相対パスまたは「未登録」です。重複 ID・不明な例はエラー、未登録・存在しない検証先は整理候補です。要件案は採用済みの目的やテスト結果に含めません。出力に表の内容を含むため共有範囲に注意してください。

```sh
python eng/dev.py trace --proposal ../issue.md
```

```text
| 要件 | ゴール | 受入条件 | 関連例 | 検証先 |
|---|---|---|---|---|
| E01 | 同じ対象を編集する | 移動後も元の明細に反映する | 09, 48 | 未登録 |
```

日本語の[概念設計](../docs/design.ja.md)と[利用例一覧](../docs/use-cases.ja.md)、コード、テスト、記録済みの期待出力を作業ツリーから読みます。必要な版を手元に用意してから実行します。Git の自動取得、ビルド、テスト実行はありません。標準ライブラリで `artifacts/trace/index.html` と `graph.json` を上書きします。HTML は単体で開けます。未コミットの内容も含むので共有前に確認します。外部リンクは HEAD のファイルを開きます。生成物はコミットしません。

変更影響を署名単位で確認するときは `python eng/dev.py trace --roslyn` を使います。通常の `trace` は SDK を起動しません。追加解析はリポジトリ指定の SDK で .NET 10 Release の本体、掲載例、実務例、内部アクセス権を持つテストをビルドします。テストは実行しません。解析対象のソース・プロジェクト設定や SDK バージョンに応じて結果を再利用します。外部のビルド設定や依存関係を変更した場合は `artifacts/trace/roslyn.json` を削除して再生成してください。

- Editing と Validation は通常の検索で公開宣言の候補を調べ、Roslyn では掲載例と実務例に加え、EditingDomain、EditingContracts、ValidationContracts からのメソッドやプロパティの参照を追跡します。後者の3件は Playground の網羅率に含めません。いずれも本体の内部メンバーの利用元として扱います。本体の公開 API 一覧には加えません。
- 例の詳細で案内する名前に一致する静的参照とその他の参照を分けます。公開宣言は XML ドキュメント ID で識別し、モデル側のメソッドは別に表示します。JSON の `evidence=roslyn` は利用元の行番号と参照の種類を持ちます。型の関連やインターフェースの実装も含み、実行は保証しません。
- 整理候補には本体から静的参照が見つからない非公開の通常メソッドとプロパティを表示し、テストからの参照があるものを区別します。仮想メソッドやデバッガー表示用の参照などは除外します。動的参照・暗黙の呼び出し・外部利用・未統合ブランチを確認し、削除前後に検証します。`--base` の比較対象は文書上の関係のみです。

- **調べる**　目的から例を開くか、識別子・ファイル名から逆引きします。例 49 から期待結果、設計、実装参照、例 48 と共通の検証先をたどれます。JSON の `nodes` と `edges` は同じ関係を表します。`evidence` は文書の明記（`document`）、命名規則（`convention`）、同名候補（`name`）を区別します。行番号を含む ID は生成時だけ有効です。公開宣言の候補はコア直下の C# から抽出します。オーバーロードや生成コードは別途確認します。
- **整理する**　変更前に目的や例の「外した場合を試す」を開き、最後の例を失う目的と共有先を確認します。変更後は `--base REF` で変更前のローカルコミットを指定します。名前と例番号を使い、目的・設計の節・利用例名・API 名・検証先との対応が消えた箇所を表示します。改名・移動・番号変更も含みます。省略時は現状だけを調べます。
- **判断する**　直接の参照がなくても、周辺の設計、実務例、外部利用、保存済み設定、互換性、過去の不具合を調べます。記載漏れなら接続を直し、重複なら代替テストが同じ失敗を検出することを確認します。廃止は移行方法とともにレビューします。ツールは削除しません。

候補は失敗扱いにしません。表を解析できない場合や基準版の取得に失敗した場合は非ゼロで終了します。出力日時と終了状態を確認し、以前の成果物を最新の結果と取り違えないでください。

## 設計判断をたどる

要求はまず `context --change` に渡します。語句とパスから [提供価値と基本概念](../docs/design.ja.md#提供価値と基本概念) と [変更層 L0〜L5](../AGENTS.md#要求を受けたときの判断) の候補を示します。否定、言い換え、複数の意図は誤判定し得ます。候補は編集指示ではありません。既存の例で解決できるか調べ、変更後は `--base` で確認します。価値を変えるときは概念設計の日英の表で ID を保ち、採用目的の名前を参照します。`trace` はこの明示関係を双方向に表示します。

`context --change` は日本語のガイドと API 名、公開宣言、Playground の説明から候補をファイルと行番号付きで返します。`--path` はルート相対で複数指定できます。`--base REF` は指定したコミットから作業ツリーまでの追跡ファイルを対象にします。未追跡のファイルは `--path` で指定します。条件は併用できます。候補が出なければ終了コードは 1 です。変更の影響は原文と実装で判断してください。

通常は標準ライブラリだけで最大 1,800 文字を返します。厳密な上限が必要なときだけ、仮想環境で `python -m pip install tiktoken` を実行し、`--budget 1024` を指定します。互換性の調査では 1,536 が目安です。出典を含む出力を o200k_base で計測します。初回は辞書を取得するためネットワークまたはキャッシュが必要です。

`--roslyn` は [サイト検査](../site/README.ja.md)が作る `artifacts/playground-api/members.json` の署名と参照位置も検索します。現在のコードで生成し直してから使います。全利用者や実行経路を網羅するものではありません。

[概念設計](../docs/design.ja.md)から実装にリンクするときは、リンク名にバッククォート付きの識別子を使い、同じ行にテストへのリンクを置きます。`check quick` は識別子の文字列、日英の対応、同じ行で参照した Case と利用場面の表の検証先を照合します。型の解決や説明の正しさは別途確認します。

## GitHub の配布物を NuGet.org で公開する

新しいタグでは `check nuget` に `--product structuralview` または `--product invariants` を追加し、ワークフローでも同じ製品を選びます。以下の旧タグではオプションを省略し、ワークフローでは `legacy` を選びます。

まず [GitHub Releases で配布](../docs/distribution.ja.md)します。配布に成功した実行で記録した SHA-256 と添付したファイルを使います。次の例は v0.4.0 の照合だけを行います。事前にタグとその履歴を取得してください。

```sh
python eng/dev.py check nuget 0.4.0 --sha256 d6cb7f4b990ee6bccf09df3f6d85e8f336feaba98b1bd2853223fc84dec1a067
```

[NuGet.org ワークフロー](../.github/workflows/nuget.yml)は検証済みの最新の `main` から手動実行します。`version` には先頭の v を除いた版番号、`sha256` には上と同じハッシュ値を指定します。二つの検査では `nuget_user` を空欄にします。

7 個を配布する場合は[一覧の SHA-256](../docs/distribution.ja.md) を指定します。送信は本体、`Immutive.Invariants`、Validation、Editing、Blazor、WinForms、Wpf の順です。途中で失敗したら反映を待ち、同じ版とハッシュで **publish** を再実行します。公開済みの署名・所有者・内容が一致した場合に限り、未公開分だけを送信します。不一致や通信エラーがあればキーの取得前に停止します。

1. **check** は既定の検査です。公開状態、タグ、添付ファイル、ハッシュ、パッケージ ID とビルド元のコミットを照合します。OIDC トークンの発行権限はありません。
2. **publish** は公開を決めたときだけ使います。GitHub の環境 `nuget` で許可するブランチを `main` に限定します。NuGet.org のパッケージ所有者に `Immutive` を選び、[Trusted Publishing ポリシー](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)にリポジトリ所有者 `Immutive`、リポジトリ `StructuralView`、ファイル名 `nuget.yml`、環境 `nuget` を指定します。対象はそのタグで配布する ID に限定し、初回だけ新規パッケージの作成を許可します。`nuget_user` はポリシーを作成した人の NuGet.org プロフィール名です。入力内容は公開されます。キーやメールアドレスは入力しないでください。公開ジョブだけが短期キーを取得し、再照合したファイルをそのまま送信します。
3. **verify-published** は NuGet.org への反映後に使います。署名、署名時の所有者 `Immutive`、ZIP の残りの全ファイルを照合します。両 SDK で空のキャッシュから NuGet.org だけを使って最初の比較を実行します。旧版では対象タグの入門を使います。入門のないタグは配布内容と署名だけを照合します。作業中の版が配布版と一致するときは注文の演習と別プロジェクトからの利用例も実行します。通常のビルドでは取得元だけをローカルに替えて検査します。手元で公開版を確認するには上のコマンドに `--published` を付けます。送信結果が不明な場合は、登録状況を調べてから検査を再実行します。一度公開した ID と版の組み合わせは差し替えられません。

## 合意した名義でコミットする

`git config --local structuralview.agentIdentity "Name <email>"` の名前とメールを合意した値に置き換え、一度だけ実行します。値はバージョン管理の対象外です。Git が使用する名義は変更しません。対象のファイルだけを確認してステージしてください。

```sh
python eng/dev.py check identity
python eng/dev.py commit -m "Check old guide links"
```

空白の誤りと作成者・コミッターの名義を確認してから、Git のフックを有効にしたままコミットします。直後に実効名義と記録された名義を再確認し、ステージした内容と記録されたツリーを照合します。作成後の検査で失敗しても履歴を残します。push を止め、HEAD を確認してください。どのコマンドも push やマージは行いません。

## 検査を追加する

既存の動詞と対象を優先します。入力を再現できるようにし、失敗理由を示して、隣接する正常例と区別するテストを加えます。[旧リンクのテスト](../site/test_bookmarks.py)では、見出しが消えた場合と、ID を残した場合を確かめます。互換性、期待値の採否、配布の判断はレビューに残します。

## GitHub Packages で RC を検証する

[GitHub Packages RC](../.github/workflows/github-packages.yml) は main から手動実行します。既定の `check` では `X.Y.Z-rc.N`（X と N は1以上）を作り、実パッケージで利用例を検証します。検査済みの nupkg を Actions 成果物に14日間保持します。登録や削除は行いません。公開リポジトリの成果物は非公開レジストリと閲覧範囲が異なるため、機密情報を含めないでください。

最初に `invariants` を1件検査します。続いて `structuralview` の6件を一緒に検査します。正式な下限版がない場合は、登録済みの依存版を `invariants_rc`、検証時の SHA-256 を `invariants_sha256` に指定します。保持中の Validation が必要とする版を削除する場合は処理を停止します。

非公開の GitHub Packages に登録する場合に限り、対象、依存版、容量・予算、アクセス権と[10世代の保持規則](https://github.com/Immutive/.github/blob/main/docs/releases.md)を確認します。承認後に `publish` を選び `PRIVATE-RC-10` と入力します。登録ジョブは同じ実行で検証した原本を使います。全件の再取得と SHA-256 照合後に、製品単位で最新10世代を残します。失敗時は反映を待ち、同じ実行の失敗ジョブだけを再実行します。NuGet.org への送信やタグの作成は行いません。
