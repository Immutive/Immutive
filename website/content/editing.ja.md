# 検証と編集

**下書き**は、元のデータを保ったまま変更を一時的に記録する場所です。**検証**では、値がモデルに宣言した規則を満たすか調べます。すでにあるデータは、下書きを開かずに検証することもできます。

## 下書きで座標を 1 つ変える {#point}

[変更前の一覧](../concepts/#inputs) `before` を使います。編集を有効にするには [`Immutive.StructuralView.Editing`](../guide/#packages) を参照し、[`Data`](../concepts/#model) の `[GenerateStructureSchema("data")]` の上に `[GenerateStructureEdits]` を追加します。

{{code:basicEdit}}

`BeginEdit` で編集セッションを開きます。`ByKey("A")` で点 A を探し、`Set(15)` で下書きの X 座標を変えます。**`original` は 10、`draft` は 15** です。`before` の点 A は (10, 1)、点 B は (20, 2) のままです。

[応用例を実行](../guide/#app)して `website/sample/Basic.cs` の `Basic.Edit` の末尾にブレークポイントを置くと、両方の値を確認できます。

<!-- next -->
**開発版の機能です。** Validation と Editing は v1.0 に向けて[検証中](https://github.com/Immutive/StructuralView/issues/171)です。公開済みの Core 0.4.0 だけではこの章のコードを実行できません。
<!-- /next -->

## 同じ値が二つあるときは位置で選ぶ {#values}

`[5, 5]` の後ろの値だけを 6 にします。値に ID がないので、0 から数えた位置を指定します。

{{code:listModel}}

{{code:listEdit}}

[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで `dotnet run --project website/sample -- --lists` を実行します。最初の 4 行に原本、下書き、Undo、Redo の結果が、最後の 2 行に次のレイヤーの例が表示されます。どちらのコードも `website/sample/Lists.cs` にあります。

原本は `[5, 5]`、下書きは `[5, 6]` です。`edit.Undo()` で元に戻し、`edit.Redo()` で変更をやり直せます。

`ByIndex(1)` は呼んだ時点の下書きの格納順で 2 番目を指します。取得済みの項目は同じ下書き内で要素を移動してもその要素を指します。削除や保存後は項目を取り直してください。異なるスナップショット間でも同じ要素を追うには、点 A のように固定キーを持たせます。

例えば `[5, 5]` の 2 要素を `Move(1, 0)` で入れ替えると、下書きには元に戻せる移動が残ります。確定前後の値を位置で比較すると差分は 0 件です。

一覧全体の規則は、下書きから候補を構築したときに評価します。すべての要素を表示・コピーできる場合はエディターに詳細が表示されます。一部が非表示の場合などは概要だけが表示されます。表だけを置く場合は、アプリ側で同じ閲覧制限を守りながら `session.Problems` を表示します。

## 親が違う二つの点 A を区別する {#nested}

前面と背面のレイヤーに、それぞれ点 A があります。ここでは点を ID と X 座標だけの `Marker` で表します。

{{code:layers}}

{{code:nestedEdit}}

背面の X だけが 20 から 25 になり、前面は 10 のままです。親の順序を変えても、レイヤーと点の両方のキーで対象を識別できます。[実行プロジェクト]({{base}}sample.zip) の `website/sample/Lists.cs` で移動後の値も検査しています。

## 応用例　入力範囲を検証する {#validate}

[決済サービス](../examples/#service)では、1 回の支払いに対する最大試行回数を `MaxAttempts` で設定します。この項目には `[Range(1, 5)]` が付いています。最大試行回数が **0** の設定を取り込み、Validation パッケージで検証します。

{{code:validate}}

`validation.IsValid` は false です。`validation.Issues` に範囲違反が 1 件あります。違反の `GetMessage` に表示言語を渡すと、その言語の文言を取得できます。サンプルのリソースキーは `Retry_MaxAttempts_Range` です。

### 下書きで最大試行回数を訂正する {#draft}

[申請案 A](../examples/#compare) では、待ち時間が延び、最大試行回数も 2 回から 3 回に増えました。[設定の編集画面](../playground/?tab=edit)で、待ち時間の変更を残して最大試行回数を 2 回に戻します。

`Data` と同様に `Service` にも `[GenerateStructureEdits]` を追加します。完全なスキーマを使い、`proposal` に申請案 A を渡します。履歴は 20 操作分を保持します。

{{code:begin}}

アプリは入力欄の整数を `attempts` として渡し、支払いルートを ID で探します。

{{code:edit}}

**0** を入力します。整数なので `TryBuild` でレコードを構築できますが、指定した範囲を外れるため `valid` は false です。「元に戻す」で 3 に戻り、「やり直す」で 0 を再適用します。テキスト入力なら `HasInvalidInput` で変換エラーも確認します。

### 保存を拒否して再試行する {#save}

保存関数はアプリが用意します。ここでは `calls` を 0 から数え、保存の拒否を再現するときだけ `reject` を true にします。null を返すと保存を拒否します。成功時に返した値が次の基準 `edit.Original` になります。

{{code:save}}

| 操作 | 下書き | 保存値 | 保存関数の累計呼出回数 |
|---|---:|---:|---:|
| 0 で保存を試す | 0 | 3 | 0 |
| 2 に直して「保存を拒否」を選ぶ | 2 | 3 | 1 |
| 「B として保存」を選ぶ | 2 | 2 | 2 |

範囲違反があると保存関数は呼ばれません。保存を拒否すると下書きが残ります。成功すると未保存の変更がなくなり、訂正版 B がメモリに保存されます。

[申請案 A と B の比較](../playground/?pair=a-b)では訂正箇所だけが、[本番 r42 と B の比較](../playground/?pair=live-b)では待ち時間の変更だけが分かります。本番は r42 のままです。URL には保存した B の試行回数が残ります。「リセット」で初期データに戻ります。未保存の下書きと操作履歴はページ移動で失われます。

## アプリに組み込む {#integrate}

連動させる画面では 1 つのセッションを共有します。そのセッションから未保存差分と問題を読み、安定したキーで行を識別します。関連する変更は `Batch` でまとめられます。規則が警告を返したら内容を示し、確認を得てから `CommitConfirmedAsync` を使います。エラーがあれば保存は止まります。

実際の保存関数では、認可、サーバー側での再検証、版の競合検出を行い、保存先が受け入れた値を返します。[`CommitAsync`](../api/editing-editsession-2/#member-commitasync) が false というだけでは原因を特定できません。保存先の障害と判断する前に、未保存差分の有無、入力エラー、検証結果、外部更新を確認します。

<!-- blazor -->
**Blazor**　UI プロジェクトで Blazor パッケージを参照し、[`StructureEditor`](../api/blazor-structureeditor-2/) に既存のセッションを渡します。コンポーネントに管理を任せる場合は `Schema`、`Value`、`OnCommit` を指定できます。子表を親のセル内で開くには、レイアウトの `Tabs` を `false` にします。既定はタブ表示です。

WebAssembly で言語を切り替える場合は、各言語のサテライトアセンブリを読み込みます。`Language` の変更だけでは不足した訳を取得できません。[Blazor Web App の設定例]({{github}}/eng/BlazorModes/Host/App.razor)では、英語を既定のリソースにして `applicationCulture: "ja-JP"` で起動します。Auto では初回と再訪の両方を確認してください。
<!-- /blazor -->

<!-- winforms -->
**WinForms**　Windows 向けのプロジェクトで [`StructureEditor.Create(session)`](../api/winforms-structureeditor/) を呼びます。UI スレッドで更新し、使い終えたコントロールを破棄します。表では `StructureGrid.Create(session, Drawing.StructureFields.Layers.Source)` で親の一覧を指定し、対象行のセルで子表を開きます。
<!-- /winforms -->

<!-- wpf -->
**WPF**　Windows 向けのプロジェクトで [`StructureEditor.Create(session)`](../api/wpf-structureeditor/) を呼びます。UI スレッドで更新し、使い終えたコントロールを破棄します。 WinForms と同じく、親の一覧を指定した表から子表を開けます。
<!-- /wpf -->

[コードをダウンロード]({{base}}sample.zip) · [編集の API](../api/editing-editsession-2/) · [保存拒否と再試行のテスト]({{github}}/tests/EditingContracts/DeclaredValidation.cs)
