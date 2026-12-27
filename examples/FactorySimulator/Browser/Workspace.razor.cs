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
        "overview" => L("Overview", "概要"), "tree" => L("Tree", "ツリー"), "table" => L("Grid", "グリッド"),
        "Added" => L("Added","追加"), "Removed" => L("Removed","削除"),
        "Reordered" => L("Position among retained rows","残存行の相対順位"),
        "Modified" => L("Changed","変更"), "Input" => L("Unconverted input","未変換の入力"),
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
        Track(c);
        edit.Set(c, e.Value?.ToString() ?? "");
    }
    private Cell? current;
    private void Track(Cell c)
    {
        current = c;
        if (c.Table == "Machines") selected = c.Id;
        if (c.Table == "Rates" && D.Rates.FirstOrDefault(r => r.Id == c.Id) is { } rate)
            selected = rate.MachineId;
    }
    private void Open(string section)
    {
        tab = section;
        if (tab is not ("tree" or "table") || current is not { } c) return;
        if (c.Table == "Rates" && D.Rates.Any(r => r.Id == c.Id) ||
            c.Table == "Machines" && D.Machines.Any(m => m.Id == c.Id))
            Navigate(c, section);
    }
    private void Navigate(Cell c, string section)
    {
        if (c.Field == "")
            c = c with { Field = c.Table switch {
                "Rates" => "Speed", "Products" => "Code", "Shifts" or "Breaks" => "Start", _ => "Name" } };
        tab = section;
        if (tab == "table")
        {
            GridMode(c.Table == "Machines");
            if (!Visible().Any(row => row.Id == c.Id)) { search = ""; ClearSelection(); }
        }
        Track(c);
        focus = Id(c);
    }
    private void Jump(Cell c) => Navigate(c, c.Table switch {
        "Products" => "products", "Shifts" or "Breaks" => "schedule",
        "Rates" or "Machines" when tab == "table" => "table", _ => "tree" });
    private string Description(Problem p) =>
        $"{Label(p.Table)} {(p.Id == 0 ? "" : $"#{p.Id}")} {Label(p.Field)} · {L(p.En, p.Ja)}";
    private void Show(Problem error)
    {
        if (!edit.Problems.Contains(error)) return;
        Cell c = new(error.Table, error.Id, error.Field);
        if (error.Field != "") Navigate(c, error.Table == "Rates" ? "table" :
            error.Table switch { "Products" => "products", "Shifts" or "Breaks" => "schedule", _ => "tree" });
        else
        {
            tab = error.Table switch { "Products" => "products", "Shifts" or "Breaks" => "schedule", _ => "tree" };
            // A missing child belongs to the parent row. Only table-wide problems have no row ID.
            focus = (error.Table, error.Id) switch
            {
                ("Lines", > 0) => $"add-Steps-{error.Id}",
                ("Steps", > 0) => $"add-Machines-{error.Id}",
                ("Machines", > 0) => $"add-Rates-{error.Id}",
                _ => "factory-" + tab
            };
        }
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
        ClearSelection();
        current = null;
        notice = null;
    }
    private void Reset()
    {
        if (busy || edit.Dirty) return;
        edit.Reset();
        ClearSelection();
        current = null;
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
            ClearSelection();
            current = null;
            selected = D.Machines[0].Id;
            product = D.Products[0].Id;
            search = rename = "";
        }
        notice = loaded ? ("Settings loaded.", "設定を読み込みました。")
            : ("Invalid file or newer edits. Kept current settings.", "ファイルが無効か編集中です。現在の設定を保持しました。");
    }
    private bool machines;
    private string Table => machines ? "Machines" : "Rates";
    private string FirstColumn => machines ? "Uptime" : "Product";
    private string SecondColumn => machines ? "Power" : "Speed";
    private readonly HashSet<int> selection = [];
    private string buffer = "";
    private int[] targets = [];
    private long copiedAt;
    private (string En, string Ja)? gridNotice;
    private void GridMode(bool equipment)
    {
        if (equipment == machines) return;
        machines = equipment;
        search = "";
        current = null;
        ClearSelection();
    }
    private IEnumerable<(int Id, MachineRow Machine)> Visible()
    {
        var byId = D.Machines.ToDictionary(m => m.Id);
        IEnumerable<(int Id, MachineRow Machine, string Code)> rows = machines ?
            D.Machines.Select(m => (m.Id, m, "")) :
            D.Rates.Select(r => (r.Id, byId[r.MachineId], r.Product));
        var matches = rows.Where(r =>
            $"{r.Machine.Id} {r.Machine.Name} {DisplayName(r.Machine.Name)} {r.Code}".Contains(search, StringComparison.OrdinalIgnoreCase));
        return (reverse ? matches.OrderByDescending(r => r.Id) : matches.OrderBy(r => r.Id)).Select(r => (r.Id, r.Machine));
    }
    private int[] SelectedRows() => [.. Visible().Where(row => selection.Contains(row.Id)).Select(row => row.Id)];
    private void ClearSelection()
    {
        selection.Clear();
        ClearBuffer();
    }
    private void ClearBuffer()
    {
        targets = [];
        buffer = "";
        gridNotice = null;
    }
    private void ToggleRow(int id)
    {
        if (!selection.Add(id)) selection.Remove(id);
        ClearBuffer();
    }
    private void CopyRows()
    {
        var ids = SelectedRows();
        ClearBuffer();
        if (selection.Count != ids.Length || (buffer = edit.Copy(ids, machines)) == "")
        {
            selection.IntersectWith(ids);
            gridNotice = ("Select visible rows without tabs or line breaks.", "表示中の行を選び、値からタブや改行を除いてください。");
            return;
        }
        targets = ids;
        copiedAt = edit.Revision;
        focus = "factory-tsv";
    }
    private void PasteRows()
    {
        if (targets.Length == 0 || !targets.SequenceEqual(SelectedRows()) || copiedAt != edit.Revision)
            gridNotice = ("Selection or draft changed. Copy the rows again.", "対象または下書きが変わりました。選択行を再取得してください。");
        else if (!edit.Paste(targets, machines, buffer, copiedAt))
            gridNotice = ("Nothing changed. Check errors, row count and both columns.", "変更しませんでした。入力エラー、行数と各列の値を確認してください。");
        else
        {
            ClearBuffer();
            notice = null;
            gridNotice = ("Rows updated in draft.", "選択行を下書きに反映しました。");
        }
    }
}
