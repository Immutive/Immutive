# 抽選した6件の権利・版の確認

変更前は統合コミットの唯一の親とした。公開 PR の base_sha は #23967 と PowerToys 3件で異なったため起点にしない。上流のコードと検査、NuGet ファイル、素材は隔離し、著作権表示・許諾・第三者通知を保持する。記録の対象は自作の手順・入力・測定結果に限る。

## Umbraco

stage_main.py の VERSION に固定した6版で、ルートの LICENSE.md は MIT（Umbraco、blob b8bda9d7a3879244bf75305a60b2729b3941a6a4）、NOTICES.txt は blob b1a1b7ca5e3dec54f6ab6f14d717f15417a28f80。3件の変更15パスはすべて C#。変更後の先頭には #23967 の統合試験2ファイル、#24441 の単体試験1ファイルで個別の Umbraco 表示があり、同じ表示を保つ。これら3件で画像や媒体の差分はない。

変更前から復元した project.assets.json を予備試験用 inventory.py で集計した。実行には SDK 10.0.100 以上の同系列を使用でき、統合試験既定は SQLite。追加製品は別に数える。

| PR | 対象プロジェクト | 固有パッケージ版 | 単体・統合の和集合 | 式 / 同梱ファイル / URL / 記載欠落 | Sqlite / NPoco / ImageSharp |
|---|---:|---:|---:|---|---|
| 23834 | 27 | 258 | 230 | 224 / 20 / 11 / 3 | 10.0.11 / 6.2.0 / 4.0.0 |
| 23967 | 23 | 250 | 222 | 217 / 19 / 11 / 3 | 10.0.12 / 6.3.0 / 3.1.12 |
| 24441 | 23 | 252 | 224 | 218 / 20 / 11 / 3 | 10.0.14 / 6.4.0 / 3.2.0 |

- 記載欠落は全組で同じ3製品。Dazinator.Extensions.FileProviders 2.0.0 は [同梱 nuspec が指定するコミットの LICENSE](https://github.com/dazinator/Dazinator.Extensions.FileProviders/blob/03c3c8f867e12fa107a8a127cb7efc925eac437b/LICENSE) が MIT。NPoco.Abstractions と NPoco.SqlServer は各版で同じ NPoco 本体とリポジトリのコミットが一致し、本体に Apache 2.0 の LICENSE.txt がある。各パッケージの個別のライセンス欄は空のまま区別する。
- ImageSharp は各版に Six Labors Split License が同梱され、オープンソースソフトウェアでの使用条件により Apache 2.0 を適用する。商用製品への組み込みに一般化しない。ビルドツール固有の認証を回避しない。URL しかない旧パッケージ等の再配布条件、未使用の全素材の権利は確定していない。
- 宣言式の内訳は #23834、#23967、#24441 の順で MIT が 175、168、169。各組に Apache-2.0 が40、BSD-3-Clause が8、BSD-2-Clause が1ある。URL のみの11組は予備とパッケージ名・版が一致し、[予備の確認と留保](pilot/rights.ja.md)を引き継ぐ。
- 同梱ファイルを指定する全組でファイルの存在を確認した。BitFaster.Caching、Bogus、NUnit は MIT。J2N、Lucene.Net とその関連、NCrontab、NPoco は Apache-2.0。Microsoft.Identity.Client.NativeInterop 0.20.6 は同梱条項第1項がインストールと使用を、Microsoft.Data.SqlClient.SNI.runtime 5.2.0、6.0.2、6.0.3 は各第1項が開発・テストでの使用を認める。ImageSharp.Web も 4.0.0、3.2.0、3.3.0 の同梱条件を ImageSharp と同じ範囲で扱う。

## スキーマ生成時の追加依存（予備と本試験）

変更前の4環境で集計した。npm の利用はビルドが必要とするパッケージスキーマの生成に限った。src/Umbraco.Web.UI.Client で `npm ci --ignore-scripts` によりインストール時のライフサイクルスクリプトを無効にし、`npm run generate:jsonschema -- --out ../Umbraco.Cms.Targets/umbraco-package-schema.json tsconfig.json UmbracoPackage` を明示して実行した。生成に使った typescript-json-schema は BSD-3-Clause、TypeScript は Apache-2.0。UI 全体の起動、受入試験、配布は範囲外。

| PR | npm 追加パス / 内部リンク | 外部パス / 固有の名前と版 | MIT / ISC / Apache-2.0 / その他 / 欄なし | typescript-json-schema / TypeScript |
|---|---:|---:|---:|---|
| 23127 | 1266 / 58 | 1208 / 1164 | 1010 / 44 / 41 / 68 / 1 | 0.65.1 / 5.9.3 |
| 23834 | 1220 / 60 | 1160 / 1108 | 952 / 41 / 40 / 74 / 1 | 0.68.0 / 6.0.3 |
| 23967 | 1220 / 60 | 1160 / 1108 | 952 / 41 / 40 / 74 / 1 | 0.68.0 / 6.0.3 |
| 24441 | 1211 / 58 | 1153 / 1105 | 950 / 41 / 39 / 74 / 1 | 0.68.0 / 5.9.3 |

- npm のライセンス内訳は外部パスを名前と版で重複排除し、単独の式をそのまま数えた。workspace のリンクを除外し、workspace 内の入れ子の依存は含む。唯一空欄の only 0.0.2 は全版の同梱 Readme.md で MIT を確認した。
- 「その他」は BSD 系、BlueOak、Python、CC0、Unlicense、選択式等を含む。各環境に MPL-2.0 の axe-core と postcss-values-parser、MPL-2.0 または Apache-2.0 の dompurify 2版、CC-BY-4.0 の caniuse-lite と CC-BY-3.0 の spdx-exceptions がある。元の表示を維持し、再配布時の帰属表示・変更箇所・対応ソース提供などの要件は別途照合する。宣言欄の集計であり、全依存がスキーマ生成時にロードされたことや生成物を自由に配布できることは示さない。
- 別にアプリ設定スキーマ用 tools/Umbraco.JsonSchema を復元。4環境の `obj/project.assets.json` にある type が package の組は順に 45、45、45、44。上の src と tests の NuGet 集計にない組は各4件で、和集合は 260、262、254、256。追加分は CommandLineParser 2.9.1（同梱 License.md）、Namotion.Reflection 3.4.3、NJsonSchema と NJsonSchema.Annotations 11.5.1（宣言式）がすべて MIT。生成先は src/Umbraco.Cms.Targets/appsettings-schema.Umbraco.Cms.json。集計は復元時点で行い、ツールの実行結果や各提出後のスキーマとの差異は別途確認する。

### 復元済みファイルだけで再集計する

各コピーのルートで、NuGet は予備の inventory.py と同じ範囲のライブラリ集合にツールの1プロジェクトを追加する。npm は次の処理で確認できる。整合性値の照合対象は2つのロックファイルの宣言であり、インストール済み全バイトの再ハッシュは行わない。

```python
from pathlib import Path
from collections import Counter
import json

def npm(path):
    expected = json.loads((path / 'package-lock.json').read_text())['packages']
    restored = json.loads((path / 'node_modules/.package-lock.json').read_text())['packages']
    labels = {}
    count = 0
    for location, entry in restored.items():
        if 'node_modules/' not in location or entry.get('link'):
            continue
        count += 1
        for field in ('version', 'integrity', 'license'):
            assert entry.get(field) == expected[location].get(field)
        name = entry.get('name', location.split('node_modules/')[-1])
        key = name, entry['version']
        assert labels.setdefault(key, entry.get('license')) == entry.get('license')
    print(count, len(labels), Counter(labels.values()))

npm(Path('src/Umbraco.Web.UI.Client'))
```

## 選択した入力と未確認の素材

本試験の入力は接続文字列の設定値とインメモリ SQLite、テスト用の文書・言語・別名、Webhook の要求と応答モックで構成する。外部 SQL Server、第三者の Webhook、顧客の DB、実画像・文書ファイルを入力にしない。統合試験プロジェクトには他の検査用の ImportResources.resx や UrlAndDomains/package.xml などがあり、ローカルのビルドに埋め込まれる可能性がある。全テストデータ、画像、アイコン、クライアント静的資産の個別の来歴・配布条件は未確認。実験の成果として元の素材や生成物を外部に転送・同梱しない。

## PowerToys

| PR | 親 → 統合版 | 変更パス | 対象 C# の個別 MIT 表示数（変更前 → 後） |
|---|---|---:|---|
| 50846 | fb6d1bbdbb2fdacc678e126b8fb5bb7807250c62 → 40715f2f2b8b61df59bdc84cfeadc3baebe6f6ed | 3 | 1 → 1 |
| 51353 | 64a28089c74557e10a382fb0b811b5482ef93b4a → 0b305162b77fa1f2e05b347d7c00cb5d8c3e0d4f | 8 | 8 → 8 |
| 51928 | 486d5a2cbd146846765ca163a3f5c11e821bb6fa → 1c6e0ad5d3fd69bc9dc49e43f3d3225f6ad3b513 | 298 | 152 → 44 |

ルート LICENSE は全6版で Microsoft Corporation の MIT（blob b2d78c9e34231fea76d5eaf8a6d80dbb737b2948）。表は git diff --name-only のパスで各版に存在する .cs の先頭480バイトに Microsoft Corporation と MIT が併記された数。該当 .cs の全件で確認。NOTICE.md は #50846、#51353 で各組内同一。#51928 は Appium.WebDriver の記載を削除しているので、必ず各版の通知を保持する。Command Palette の wyhash、ToolGood.Words.Pinyin などの出典と権利をルート MIT で代用しない。

#51928 は UI テスト基盤の大規模な移行に製品変更が含まれる。削除画像は PNG 35、JPG 1。Advanced Paste の HTML、RTF、テキスト計6件は同一内容で移動。画像や素材の個別の利用・配布可否は未確定。上流以外への転用・同梱をしない。再開時には既存素材の権利と必要な表示を個別に照合し、依存の復元結果も確認する。

対象は net10.0-windows10.0.26100.0。CsWinRT と WindowsAppSDK は #50846・#51353 が 2.2.0 と 2.2.0、#51928 が 2.3.1 と 2.6.5。#51928 のルート global.json は SDK 10.0.403 固定。Windows 上での検査、依存復元・個別照合は再開後に行う。
