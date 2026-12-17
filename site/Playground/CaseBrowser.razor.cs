using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components;
using Scenarios;
using Microsoft.JSInterop;

namespace DemoSite;

public partial class CaseBrowser
{
    [Parameter] public int Number { get; set; }
    [Parameter] public EventCallback<int> Changed { get; set; }
    [Parameter] public bool Japanese { get; set; }
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;
    private SampleInfo[]? catalog;
    private (int Number, string Filter)? visible;
    private int active, value, revision;
    private bool failed, invalid;
    private string result = "", filter = "";
    private string T(string en, string ja) => Japanese ? ja : en;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Navigation.BaseUri) };
            var data = await client.GetFromJsonAsync(T("examples.json", "ja/examples.json"),
                SampleJson.Default.SampleInfoArray);
            if (data?.Length != Samples.Count) failed = true;
            else catalog = data;
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            failed = true;
        }
    }

    protected override void OnParametersSet()
    {
        if (active == Number) return;
        active = Number;
        SetValue(7);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (catalog is null || visible == (Number, filter)) return;
        visible = (Number, filter);
        await Js.InvokeVoidAsync("showActiveExample");
    }

    private Task Choose(int number)
    {
        if (!Matches(number)) filter = "";
        return Changed.InvokeAsync(number);
    }

    private bool Matches(int id)
    {
        if (filter.Length == 0) return true;
        var item = catalog![id - 1];
        return id.ToString("D2").Contains(filter, StringComparison.Ordinal)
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
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(T("en-US", "ja-JP"));
            result = Samples.Run(Number, input);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}

internal sealed record SampleInfo(string Title, string Input, string Hint, string Code, string Search, string Source, string Test);

[JsonSerializable(typeof(SampleInfo[]))]
internal sealed partial class SampleJson : JsonSerializerContext;
