using System.Web;

namespace BusinessDataManagement;

internal static class OrderText
{
    internal static bool Japanese(string uri) =>
        HttpUtility.ParseQueryString(new Uri(uri).Query)["lang"] == "ja";

    // Keep storage and ledger results independent of the current UI language.
    internal static string Error(string message, bool ja) => !ja ? message : message switch
    {
        "Cannot open local storage. Check permissions and reload." =>
            "ブラウザーの保存領域を開けません。サイトの保存権限を確認し、再読み込みしてください。",
        "Orders are already open in another tab. Close it and reload." =>
            "別のタブで注文を開いています。先に開いたタブを閉じてから再読み込みしてください。",
        "Invalid stored catalogue." or "Incomplete catalogue." => "保存済みの商品一覧を読み取れません。",
        "Invalid stored database." or "Invalid stored identifier." => "保存データの形式を確認できません。",
        "Database replaced. Restart the app." => "データベースが入れ替わりました。アプリを再起動してください。",
        "Another session saved changes. Reload stock to keep your edits if this order is unchanged." =>
            "別の画面で変更が保存されました。在庫を再読込してください。注文自体が変わっていなければ下書きを保持します。",
        "This order changed or was deleted. Copy your edits before refreshing the browser." =>
            "この注文が変更または削除されました。編集内容を控えてからブラウザーを再読み込みしてください。",
        "Storage unavailable. Check the database and retry." => "保存先に接続できません。状態を確認して再試行してください。",
        Ledger.CreateUnavailable => "新規注文の保存結果を確認できません。もう一度「保存」を試してください。更新番号が変わっていれば保存を中止します。",
        Ledger.VerifyCreation => "新規注文は保存済みの可能性があります。編集内容を控えてブラウザーを再読み込みし、再入力する前に保存済みの注文を確認してください。",
        "Revision limit reached. The database is read-only." => "更新番号が上限に達したため、読み取り専用です。",
        "Order not found." => "注文が見つかりません。",
        "No saved change." => "保存した変更がありません。",
        "Enter a customer name of up to 60 characters without outer spaces." => "顧客名は前後に空白を入れず 1～60 文字で入力してください。",
        "Use 1 to 100 lines." => "明細は 1～100 行にしてください。",
        "Each line needs a unique number." => "明細ごとに異なる番号が必要です。",
        "Use 1 to 100 units per line." => "各明細の数量は 1～100 個にしてください。",
        _ when message.StartsWith("Invalid stored order", StringComparison.Ordinal) => "保存済みの注文を読み取れません。",
        _ when message.StartsWith("Unknown product", StringComparison.Ordinal) => "商品が見つかりません。",
        _ => "処理できません。注文内容と在庫を確認してください。"
    };
}
