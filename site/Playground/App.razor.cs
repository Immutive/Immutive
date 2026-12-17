using System.Globalization;
using Microsoft.AspNetCore.Components;
using OrderExample;
using Playground.Core;

namespace DemoSite;

public partial class App
{
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    private bool Japanese => new Uri(Navigation.Uri).AbsolutePath.Contains("/ja/", StringComparison.Ordinal);
    private string T(string en, string ja) => Japanese ? ja : en;
    private readonly Workshop model = new();
    private Picker Pick { get => model.Picker; set { model.Picker = value; notice = ""; } }
    private Order Current
    {
        get => before ? model.Before : model.After;
        set { if (before) model.Before = value; else model.After = value; }
    }

    private enum View { Compare, Render, Markdown, HTML }
    private View view;
    private Layout layout = Layout.Flat;
    private bool before, hideShipping, changesOnly, withAmounts;
    private string language = "", numbers = "en-US", notice = "", validation = "", saved = "";
    private int nextId = 9;
    private int editRevision;
    private FieldLabels Labels => Workshop.FieldNames(language);
    private const int Limit = 999999;

    protected override void OnInitialized() => Reset();

    private void Reset()
    {
        model.Reset();
        language = T("en-US", "ja-JP");
        numbers = "en-US";
        before = hideShipping = changesOnly = withAmounts = false;
        layout = Layout.Flat;
        view = View.Compare;
        nextId = 9;
        validation = notice = saved = "";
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

    private void Add() => Reshape(Current.Lines.Append(new Line(nextId++, 10m, 1)));

    private (Line? Input, bool WithAmounts, LookupExample? Value) lookup;

    private LookupExample ReadPrice(Line input)
    {
        if (!ReferenceEquals(lookup.Input, input) || lookup.WithAmounts != withAmounts)
            lookup = (input, withAmounts, LookupExample.Read(input, withAmounts));
        return lookup.Value!;
    }

    private void Save()
    {
        saved = model.Save();
        notice = T("Selection saved for this session.", "この画面に選択を保存しました。");
    }

    private void Restore()
    {
        model.Restore(saved);
        notice = T("Selection restored. Orders are unchanged.", "選択を復元しました。注文はそのままです。");
        validation = "";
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
