# 開発コマンド

[English](README.md) ・ [エージェントの開発原則](../AGENTS.md) ・ [検証手順](../docs/verification.ja.md)

Python 3.12 と Git を用意し、リポジトリのルートで [dev.py](dev.py) を実行します。途中で失敗すると、次の処理を実行せず非ゼロで終了します。検査の一覧は `python eng/dev.py check --help` で表示できます。

```sh
python eng/dev.py resume
python eng/dev.py check quick
python eng/dev.py check bookmarks --base origin/main
```

| `python eng/dev.py` に続ける指定 | 確認すること |
|---|---|
| `resume` | 開発版、設計の原則、Git の状態、最後のコミットと差分を表示します。Issue と PR は別途照合します。 |
| `check quick` | [verify.py](verify.py) のビルド前までの検査。Python のテスト、プロジェクト一覧、日英の原稿と実例を確認します。.NET のビルドは不要です。 |
| `check contracts` | 軽量検査に続いてビルドし、仕様、実行例と配布物を検査します。`--aot` を付けると Linux x64 の Native AOT を検査します。 |
| `check bookmarks --base REF` | 旧ガイドのパス、見出し ID、明示したアンカーを作業中の原稿と照合します。サイト用の Markdown 処理パッケージを使います。 |
| `check site --base REF` | 旧リンクの検査、サイトのビルド、Chromium での操作を順に実行します。[準備と期待結果](../site/README.ja.md) |
| `check browser` | 手元のビルド済みサイトでブラウザー検査を繰り返します。入力を変更したら `check site` で作り直します。 |
| `check release PACKAGE --sha256 HASH` | ダウンロードした配布物を配布用ワークフローの SHA-256、手元のタグと Release ビルドに照合する。[手順](../docs/distribution.ja.md) |
| `check published` | 公開済み Pages を HTTPS で読み、URL、言語、HEAD との一致を確認してからアプリを操作します。公開処理は行いません。 |
| `check pr NUMBER` | 認証済み GitHub CLI で、作業ツリー、同一リポジトリの main 宛て PR、早送りの可否、競合、最新の Verify を照合します。統合前にレビュー内容と最新のコミットを確認してください。 |

`REF` の既定値は手元の `origin/main` です。自動取得はしません。同じ版を指す場合は以前のコミットを指定します。CI は PR の比較元か更新前の main を使います。見出しを変えたら `<a id="old-heading"></a>` で旧リンクを維持できます。両方の原稿を現在の規則で変換するので、URL や見出し ID の生成規則を変える場合は生成済みのサイト同士も照合してください。

`check site` と `check browser` に `--full` を付けると、全入力、検索先、4 種類の画面幅を手元で検査します。通常の CI は Chromium で全例の入力 7 と 33、.NET で全入力を確認します。使いやすさの評価は別途必要です。

## 合意した名義でコミットする

`git config --local structuralview.agentIdentity "Name <email>"` の名前とメールを合意した値に置き換え、一度だけ実行します。値はバージョン管理の対象外です。Git が使用する名義は変更しません。対象のファイルだけを確認してステージしてください。

```sh
python eng/dev.py check identity
python eng/dev.py commit -m "Check old guide links"
```

空白の誤りと作成者・コミッターの名義を確認してから、Git のフックを有効にしたままコミットします。直後に実効名義と記録された名義を再確認し、ステージした内容と記録されたツリーを照合します。作成後の検査で失敗しても履歴を残します。push を止め、HEAD を確認してください。どのコマンドも push やマージは行いません。

## 検査を追加する

既存の動詞と対象を優先します。入力を再現できるようにし、失敗理由を示して、隣接する正常例と区別するテストを加えます。[旧リンクのテスト](../site/test_bookmarks.py)では、見出しが消えた場合と、ID を残した場合を確かめます。互換性、期待値の採否、配布の判断はレビューに残します。
