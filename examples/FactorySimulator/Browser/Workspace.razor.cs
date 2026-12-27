using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace FactorySimulator;

public partial class Workspace
{
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    private Editor edit = new(Factory.Sample());
    private Draft D => edit.Working;
    private Result KPI => edit.Preview;
    private string Status => edit.Held ? "held" : edit.Dirty ? "preview" : "committed";
    private readonly string[] tabs = ["overview", "tree", "table", "products", "schedule", "report"];
    private string tab = "overview", search = "", rename = "";
    private int selected = 1, product = 1;
    private bool ja, reverse, busy;
    private string? focus;
    private (string En, string Ja)? notice;
    private string Home => "../../" + (ja ? "ja/" : "") + "#examples";
    private string L(string en, string jp) => ja ? jp : en;
    private string Label(string key) => key switch
    {
        "overview" => L("Overview", "概要"), "tree" => L("Tree", "ツリー"), "table" => L("Rates", "速度表"),
        "products" => L("Products", "製品"), "schedule" => L("Schedule", "稼働予定"), "report" => L("Report", "比較"),
        "Lines" => L("Line", "ライン"), "Steps" => L("Step", "工程"), "Machines" => L("Machine", "設備"),
        "Rates" => L("Rate", "製品別速度"), "Products" => L("Product", "製品"),
        "Shifts" => L("Shift", "シフト"), "Breaks" => L("Break", "休憩"),
        "Uptime" => L("Uptime (%)", "稼働率 (%)"), "Power" => L("Power (kW)", "電力 (kW)"),
        "Price" => L("Electricity (¥/kWh)", "電力単価 (円/kWh)"), "Speed" => L("Bottles/min", "速度 (本/分)"),
        "Start" => L("Start (min)", "開始 (分)"), "End" => L("End (min)", "終了 (分)"),
        "Name" => L("Name", "名称"), "Product" or "Code" => L("Product code", "製品コード"),
        _ => key
    };
    private string DisplayName(string key) => key switch
    {
        "Line 1" => L(key,"ライン 1"), "Filling" => L(key,"充填"), "Packaging" => L(key,"包装"),
        "Filler" => L(key,"充填機"), "Packer" => L(key,"包装機"), "Citrus" => L(key,"シトラス"),
        _ => key
    };
    private string Number(decimal n) => n.ToString("#,##0.####", CultureInfo.InvariantCulture);
    private string Bottlenecks => string.Join(", ", KPI.Steps.Where(s => s.Bottleneck)
        .Select(s => DisplayName(edit.Valid.Steps.Single(row => row.Id == s.StepId).Name)));
    private bool HasProduct => D.Products.Any(p => p.Id == product);
    private string Id(Cell c) => c is { Table: "Rates", Id: 1, Field: "Speed" } && tab is "tree" or "table"
        ? $"factory-{tab}-rate" : $"edit-{c.Table}-{c.Id}-{c.Field}";

    protected override void OnInitialized() =>
        ja = System.Web.HttpUtility.ParseQueryString(new Uri(Navigation.Uri).Query)["lang"] == "ja";

    protected override async Task OnAfterRenderAsync(bool first)
    {
        if (focus is { } target)
        {
            focus = null;
            await JS.InvokeVoidAsync("factory.focus", target);
        }
    }

    private async Task Language()
    {
        ja = !ja;
        await JS.InvokeVoidAsync("setAppLanguage", ja);
    }
    private void Change(Cell c, ChangeEventArgs e)
    {
        notice = null;
        edit.Set(c, e.Value?.ToString() ?? "");
    }
    private void Show(Problem error)
    {
        search = "";
        tab = error.Table switch { "Products" => "products", "Shifts" or "Breaks" => "schedule",
            "Rates" when error.Field != "" => "table", _ => "tree" };
        focus = error.Field == "" ? "factory-" + tab : Id(new(error.Table, error.Id, error.Field));
    }
    private void Apply(Cell? scope = null)
    {
        bool accepted = edit.Apply(scope);
        notice = accepted ? ("Applied to the current model.", "確定値を更新しました。") :
            ("Could not apply. Check related fields or apply together.", "適用できません。関連項目を確認し、必要な変更をまとめて適用してください。");
    }
    private void Add(string table, int parent = 0)
    {
        int id = edit.Add(table, parent);
        if (table == "Machines") selected = id;
        if (table == "Rates") selected = parent;
        notice = null;
        focus = Id(new(table, id, table switch
        {
            "Rates" => "Product", "Products" => "Code", "Shifts" or "Breaks" => "Start", _ => "Name"
        }));
    }
    private void Remove(string table, int id)
    {
        edit.Remove(table, id);
        notice = ("Removed from draft. Undo restores the row.", "下書きから削除しました。元に戻すと復元できます。");
    }
    private void History(bool forward)
    {
        if (forward) edit.Redo(); else edit.Undo();
        notice = null;
    }
    private void Reset()
    {
        if (busy || edit.Dirty) return;
        edit.Reset();
        selected = product = 1;
        search = rename = "";
        notice = null;
    }
    private async Task Download() => await JS.InvokeVoidAsync("factory.download", Documents.Export(edit.Committed));
    private async Task Import(InputFileChangeEventArgs e)
    {
        if (busy || edit.Dirty) return;
        busy = true;
        long revision = edit.Revision;
        bool loaded = false;
        try
        {
            await using var stream = e.File.OpenReadStream(Documents.Limit);
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
            loaded = edit.Load(await reader.ReadToEndAsync(), revision);
        }
        catch (Exception ex) when (ex is IOException or System.Text.DecoderFallbackException or JSException) { }
        finally { busy = false; }
        if (loaded)
        {
            selected = D.Machines[0].Id;
            product = D.Products[0].Id;
            search = rename = "";
        }
        notice = loaded ? ("Settings loaded.", "設定を読み込みました。")
            : ("Invalid file or newer edits. Kept current settings.", "ファイルが無効か編集中です。現在の設定を保持しました。");
    }
    private IEnumerable<RateRow> Filtered()
    {
        var matches = D.Rates.Where(r => (D.Machines.Single(m => m.Id == r.MachineId) is { } m) &&
            $"{m.Id} {m.Name} {DisplayName(m.Name)} {r.Product}".Contains(search, StringComparison.OrdinalIgnoreCase));
        return reverse ? matches.OrderByDescending(r => r.Id) : matches.OrderBy(r => r.Id);
    }
}
