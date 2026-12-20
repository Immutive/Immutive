# 検証と編集

**下書き**は、元のデータを保ったまま変更を一時的に記録する場所です。**検証**では、値がモデルに宣言した規則を満たすか調べます。すでにあるデータは、下書きを開かずに検証することもできます。

## 下書きで座標を 1 つ変える {#point}

[変更前の一覧](../concepts/#inputs) `before` を使います。編集を有効にするには [`Immutive.StructuralView.Editing`](../guide/#packages) を参照し、[`Data`](../concepts/#model) の `[GenerateStructureSchema("data")]` の上に `[GenerateStructureEdits]` を追加します。

{{code:basicEdit}}

`BeginEdit` で編集セッションを開きます。`ByKey("A")` で点 A を探し、`Set(15)` で下書きの X 座標を変えます。**`original` は 10、`draft` は 15** です。`before` の点 A は (10, 1)、点 B は (20, 2) のままです。

[応用例を実行](../guide/#app)して `website/sample/Basic.cs` の `Basic.Edit` の末尾にブレークポイントを置くと、両方の値を確認できます。

<!-- next -->
**開発版の機能です。** Validation と Editing は安定化候補です。リリース計画に組み込む前に[検討中の範囲](https://github.com/Immutive/StructuralView/issues/171)を確認してください。
<!-- /next -->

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
**Blazor**　UI プロジェクトで Blazor パッケージを参照し、[`StructureEditor`](../api/blazor-structureeditor-2/) に既存のセッションを渡します。コンポーネントに管理を任せる場合は `Schema`、`Value`、`OnCommit` を指定できます。
<!-- /blazor -->

<!-- winforms -->
**WinForms**　Windows 向けのプロジェクトで [`StructureEditor.Create(session)`](../api/winforms-structureeditor/) を呼びます。UI スレッドで更新し、使い終えたコントロールを破棄します。
<!-- /winforms -->

<!-- wpf -->
**WPF**　Windows 向けのプロジェクトで [`StructureEditor.Create(session)`](../api/wpf-structureeditor/) を呼びます。UI スレッドで更新し、使い終えたコントロールを破棄します。
<!-- /wpf -->

[コードをダウンロード]({{base}}sample.zip) · [編集の API](../api/editing-editsession-2/) · [保存拒否と再試行のテスト]({{github}}/tests/EditingContracts/DeclaredValidation.cs)
