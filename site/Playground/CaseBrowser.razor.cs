using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components;
using Scenarios;
using Microsoft.JSInterop;

namespace DemoSite;

public partial class CaseBrowser
{
    [Parameter] public int StartValue { get; set; } = 7;
    [Parameter] public bool Workflows { get; set; }
    [Parameter] public string Selection { get; set; } = "";
    [Parameter] public EventCallback<string> Changed { get; set; }
    [Parameter] public bool Japanese { get; set; }
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;
    private SampleInfo[]? catalog;
    private (int Number, string Filter)? visible;
    private int number, value, revision, linkedValue;
    private bool failed, invalid;
    private string result = "", filter = "";
    private string T(string en, string ja) => Japanese ? ja : en;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Navigation.BaseUri) };
            var file = Workflows ? "workflows.json" : "examples.json";
            var version = await Js.InvokeAsync<string>("structuralViewRevision");
            var url = T(file, "ja/" + file) + "?v=" + version;
            var data = await client.GetFromJsonAsync(url, SampleJson.Default.SampleInfoArray);
            if (data is not { Length: > 0 } || (Workflows
                ? data.Any(item => string.IsNullOrEmpty(item.Key) || item.Results?.Length != 99)
                : data.Length != Samples.Count)) failed = true;
            else catalog = data;
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            failed = true;
        }
    }

    protected override void OnParametersSet()
    {
        if (catalog is null) return;
        int selected = Workflows ? Array.FindIndex(catalog, item => item.Key == Selection) + 1 : int.Parse(Selection);
        if (selected == 0) selected = 1;
        if (number == selected) return;
        number = selected;
        SetValue(Selection == Key(number) ? StartValue : 7);
        linkedValue = value;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (catalog is null) return;
        if (linkedValue != value)
        {
            linkedValue = value;
            await Js.InvokeVoidAsync("structuralViewExample",
                Workflows ? null : Key(number), Workflows ? Key(number) : null, value);
        }
        if (visible == (number, filter)) return;
        visible = (number, filter);
        // Resolve the first workflow from the published list, even when its order changes.
        // 実務例を初めて開いたときは、公開した一覧の先頭のキーを URL に反映する。
        if (Selection != Key(number)) await Changed.InvokeAsync(Key(number));
        await Js.InvokeVoidAsync("showActiveExample");
    }

    private string Key(int id) => Workflows ? catalog![id - 1].Key! : id.ToString("D2");

    private Task Choose(int id)
    {
        if (!Matches(id)) filter = "";
        return Changed.InvokeAsync(Key(id));
    }

    private bool Matches(int id)
    {
        if (filter.Length == 0) return true;
        var item = catalog![id - 1];
        return id.ToString("D2").Contains(filter, StringComparison.Ordinal)
            || Key(id).Contains(filter, StringComparison.OrdinalIgnoreCase)
            || item.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || item.Search.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private void Edit(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out int input) && input is >= 1 and <= 99)
            SetValue(input);
        else
        {
            revision++;
            invalid = true;
        }
    }

    private void SetValue(int input)
    {
        invalid = false;
        value = input;
        if (Workflows)
        {
            result = catalog![number - 1].Results![input - 1];
            return;
        }
        var culture = CultureInfo.CurrentCulture;
        var ui = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(T("en-US", "ja-JP"));
            result = Samples.Run(number, input);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = ui;
        }
    }
}

internal sealed record SampleInfo(string Title, string Input, string Hint, string Code, string Search, string Source,
    string? Test, string? Key, string[]? Results, string? Guide, string? GuideTitle);

[JsonSerializable(typeof(SampleInfo[]))]
internal sealed partial class SampleJson : JsonSerializerContext;
