using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using OrderExample;
using Playground.Core;

namespace DemoSite;

public partial class App
{
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IJSRuntime Js { get; set; } = default!;
    private bool Japanese => new Uri(Navigation.Uri).AbsolutePath.Contains("/ja/", StringComparison.Ordinal);
    private string T(string en, string ja) => Japanese ? ja : en;
    private readonly Workshop model = new();
    private Picker Pick { get => model.Picker; set { model.Picker = value; notice = ""; } }
    private Order Current
    {
        get => before ? model.Before : model.After;
        set { if (before) model.Before = value; else model.After = value; }
    }

    private enum View { Compare, Render, Markdown, HTML, JSON, XML }

    private enum Mode { Order, Editing, Examples, Workflows }
    private Mode mode;
    private bool editingOpened;
    private string scene = "draft";
    private string EditingGuide => T("docs/editing/", "ja/docs/editing/") + (scene switch
    {
        "draft" => T("#use-the-same-key-to-edit-and-compare", "#同じキーを編集と比較に使う"),
        "grid" or "large" or "virtual" => T("#work-across-rows", "#複数の行を扱う"),
        "local" => T("#share-the-data-on-windows", "#windows-で同じデータを共有する"),
        _ => T("#change-the-inputs-or-presentation", "#入力や表示を変える")
    });

    private Task ChooseScene(string id)
    {
        scene = id;
        return SelectMode(Mode.Editing, id);
    }
    private string example = "01", workflow = "";
    private int startValue = 7;

    private async Task SelectMode(Mode next, string? key = null, int input = 7)
    {
        // Reselecting the open example keeps its edited value and share link.
        // 表示中の例を選び直しても、変更した入力と共有 URL を保つ。
        if (next == mode && (key is null || key == (mode == Mode.Examples ? example : workflow))) return;
        mode = next;
        editingOpened |= mode == Mode.Editing;
        startValue = input;
        if (mode == Mode.Examples) example = key ?? example;
        if (mode == Mode.Workflows) workflow = key ?? workflow;
        await Js.InvokeVoidAsync("structuralViewExample",
            mode == Mode.Examples ? example : null, mode == Mode.Workflows ? workflow : null, startValue,
            mode == Mode.Editing ? scene : null);
    }

    private View view;
    private Layout layout = Layout.Flat;
    private bool before, hideShipping, changesOnly, withAmounts;
    private string language = "", numbers = "en-US", notice = "", validation = "", presetName = "";
    private LineIds ids = default!;
    private const string TabKey = "Immutive.StructuralView.Playground.v1";
    private Presets presets = new();
    private int selectedId;
    private Preset? Selected => presets.Items.FirstOrDefault(p => p.Id == selectedId);
    private bool storageAvailable = true;
    private int editRevision;
    private FieldLabels Labels => Workshop.FieldNames(language);
    private const int Limit = 999999;

    protected override async Task OnInitializedAsync()
    {
        Reset();
        var requested = System.Web.HttpUtility.ParseQueryString(new Uri(Navigation.Uri).Query);
        var input = int.TryParse(requested["value"], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n is >= 1 and <= 99 ? n : 7;
        if (int.TryParse(requested["case"], out int number) && number > 0 && number <= Scenarios.Samples.Count)
            await SelectMode(Mode.Examples, number.ToString("D2"), input);
        else if (requested["workflow"] is { } key)
            await SelectMode(Mode.Workflows, key, input);
        else if (requested["edit"] is { } id)
            await ChooseScene(EditingLab.Valid(id) ? id : "draft");
        try
        {
            presets = Presets.Decode(await Js.InvokeAsync<string?>("sessionStorage.getItem", TabKey));
            selectedId = presets.Items.LastOrDefault()?.Id ?? 0;
        }
        catch (JSException) { storageAvailable = false; }
    }

    private void Reset()
    {
        model.Reset();
        language = T("en-US", "ja-JP");
        numbers = "en-US";
        before = hideShipping = changesOnly = withAmounts = false;
        layout = Layout.Flat;
        view = View.Compare;
        ids = new LineIds(model);
        validation = notice = presetName = "";
        editRevision++;
    }

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private void Input(ChangeEventArgs e, Action<decimal> set, bool integer = false)
    {
        if (decimal.TryParse(e.Value?.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
            && n is >= 0 and <= Limit && decimal.Round(n, integer ? 0 : 2) == n)
        {
            validation = "";
            set(n);
            return;
        }
        // Remount invalid controls so the visible value always matches the order.
        // 無効な入力欄を作り直し、画面と注文の値を一致させる。
        editRevision++;
        validation = integer ? T("Use a whole number from 0 to 999999.", "0～999999 の整数を入力してください。")
            : T("Use 0 to 999999 with up to two decimal places.", "0～999999 の範囲で小数第 2 位まで入力してください。");
    }

    private void Replace(Line line) =>
        Current = Current with { Lines = Current.Lines.Select(item => item.Id == line.Id ? line : item).ToArray() };

    private void Reshape(IEnumerable<Line> lines)
    {
        Current = Current with { Lines = lines.ToArray() };
        Pick = Pick with { Scope = Scope.EntireOrder };
        view = View.Compare;
        validation = "";
    }

    private void Add() => Reshape(Current.Lines.Append(new Line(ids.Take(before), 10m, 1)));

    private (Line? Input, bool WithAmounts, LookupExample? Value) lookup;

    private LookupExample ReadPrice(Line input)
    {
        if (!ReferenceEquals(lookup.Input, input) || lookup.WithAmounts != withAmounts)
            lookup = (input, withAmounts, LookupExample.Read(input, withAmounts));
        return lookup.Value!;
    }

    private async Task Store()
    {
        if (!storageAvailable) return;
        try
        {
            if (presets.Items.Count == 0)
                await Js.InvokeVoidAsync("sessionStorage.removeItem", TabKey);
            else
                await Js.InvokeVoidAsync("sessionStorage.setItem", TabKey, presets.Encode());
        }
        catch (JSException) { storageAvailable = false; }
    }

    private string PresetName(Preset item)
    {
        var scope = item.Settings.Scope switch
        {
            Scope.ByKey => T("Line", "明細") + $" #{item.Settings.Key}",
            Scope.All => T("All lines", "全明細"),
            Scope.Filtered => $"≥ {Number(item.Settings.Minimum)}",
            _ => T("Full order", "注文全体")
        };
        return $"{item.Id} · " + (item.Name.Length == 0 ? scope : item.Name);
    }

    private async Task Save()
    {
        var entry = presets.Add(presetName, Pick);
        selectedId = entry.Id;
        presetName = "";
        notice = T($"Saved #{entry.Id}.", $"設定 {entry.Id} を保存しました。");
        await Store();
    }

    private void Restore()
    {
        if (Selected is not { } entry) return;
        entry.Apply(model);
        notice = T($"Restored #{entry.Id}. Orders are unchanged.", $"設定 {entry.Id} を復元しました。注文はそのままです。");
        validation = "";
        editRevision++;
    }

    private async Task Delete()
    {
        if (Selected is not { } entry) return;
        presets.Remove(entry);
        selectedId = presets.Items.LastOrDefault()?.Id ?? 0;
        notice = T($"Deleted #{entry.Id}.", $"設定 {entry.Id} を削除しました。");
        await Store();
    }

    private string Label(string en, string ja) => language == "ja-JP" ? ja : en;
    private string Format(decimal value) => value.ToString("#,0.####", CultureInfo.GetCultureInfo(numbers));

    private string Status(ResultRow row) => row.Status.Length != 0 ? row.Status : row.Kind switch
    {
        "Modified" => Label("Modified", "変更"),
        "Unchanged" => Label("Unchanged", "変更なし"),
        "Reordered" => Label("Reordered", "順序変更"),
        "Added" => Label("Added", "追加"),
        "Removed" => Label("Removed", "削除"),
        "Missing" => Label("Missing", "欠損"),
        _ => row.Kind
    };

    private static string Pressed(bool active) => active ? "true" : "false";
}
