# 本番を変えずに申請案を訂正する

[編集画面](../playground/?tab=edit)で[申請案 A](../examples/#compare) を開き、タイムアウトの変更を残したまま `MaxAttempts` を 3 から 2 に戻します。訂正版 B はメモリに保存します。本番は r42 のままです。

<!-- next -->
**開発版の機能です。** Validation と Editing は安定化候補です。リリース計画に組み込む前に[検討中の範囲](https://github.com/Immutive/StructuralView/issues/171)を確認してください。
<!-- /next -->

## 取り込んだ値を検証する {#validate}

構築済みのモデルなら、Validation パッケージで編集セッションを開始せずに宣言した規則を検査できます。ここでは最大試行回数が 0 のルートを 1 件作ります。

{{code:validate}}

[サービスのモデル](../examples/#service)の `MaxAttempts` には `[Range(1, 5)]` を宣言しています。結果は `IsValid` が false で、違反が 1 件です。違反の `GetMessage` に言語を渡すと、その言語の文言を取得できます。サンプルのリソースキーは `Retry_MaxAttempts_Range` です。

## 下書きを開く {#draft}

画面で値を編集するには Editing パッケージを使い、スキーマのルートに `[GenerateStructureEdits]` を追加します。**選択前の完全なスキーマ**と申請案 A から開始し、20 操作分の履歴を有効にします。

{{code:begin}}

画面から整数の `attempts` を渡します。対象のルートは比較時と同じキーで選びます。

{{code:edit}}

**0** を入力します。整数に変換できますが、宣言した範囲に違反します。このレコードは `TryBuild` で構築できるので、検証結果も確認してください。テキスト入力なら `HasInvalidInput` で変換エラーも確認します。「元に戻す」で 3 に戻り、「やり直す」で 0 を再適用できます。

## 保存を拒否して再試行する {#save}

保存関数はアプリが用意します。ここでは `calls` を 0 から数え、保存の拒否を再現するときだけ `reject` を true にします。null を返すと保存を拒否します。成功時に返した値が次の基準 `edit.Original` になります。

{{code:save}}

| 操作 | 下書き | 保存値 | 保存関数の累計呼出回数 |
|---|---:|---:|---:|
| 0 で保存を試す | 0 | 3 | 0 |
| 2 に直して「保存を拒否」を選ぶ | 2 | 3 | 1 |
| 「B として保存」を選ぶ | 2 | 2 | 2 |

保存が成功すると、このセッションの未保存差分は解消します。[A と B の比較](../playground/?pair=a-b)で訂正箇所を、[本番 r42 と B の比較](../playground/?pair=live-b)で本番に対する変更がタイムアウトの 1 件であることを確認できます。URL には保存した B の試行回数が残ります。「リセット」で初期データに戻ります。未保存の下書きと操作履歴はページ移動で失われます。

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
