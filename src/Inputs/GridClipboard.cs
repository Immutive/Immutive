using Immutive.StructuralView.Editing;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Immutive.StructuralView.Inputs;

// A rectangle is valid only for the render that produced its visible row order.
// 表示順が変わった後に、古い範囲を同じ座標の別の行へ適用しない。
internal sealed class GridClipboard : IDisposable
{
    private readonly Dictionary<int, Func<int, int, int, int, string?, string?>> tables = new();
    private int next;
    private DotNetObjectReference<GridClipboard>? receiver;

    internal void BeginRender() => tables.Clear();

    internal int Register(int height, int width, Func<int, int, EditCell?> cell,
        Action<EditRange, string> paste)
    {
        tables[++next] = (top, left, bottom, right, text) =>
        {
            if (top < 0 || left < 0 || bottom < top || right < left || bottom >= height || right >= width)
                return null;
            var rows = new List<EditCell[]>();
            for (int r = top; r <= bottom; r++)
            {
                var row = new EditCell[right - left + 1];
                for (int c = left; c <= right; c++)
                {
                    if (cell(r, c) is not { } input) return null;
                    row[c - left] = input;
                }
                rows.Add(row);
            }
            var range = new EditRange(rows);
            if (text == null) return range.Copy();
            paste(range, text);
            return "";
        };
        return next;
    }

    [JSInvokable]
    public string? Transfer(int token, int top, int left, int bottom, int right, string? text) =>
        tables.TryGetValue(token, out var transfer) ? transfer(top, left, bottom, right, text) : null;

    internal async Task Attach(IJSRuntime js, ElementReference root)
    {
        if (receiver != null || tables.Count == 0) return;
        var target = receiver = DotNetObjectReference.Create(this);
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import",
                "./_content/Immutive.StructuralView.Blazor/grid.js");
            if (receiver == target) await module.InvokeVoidAsync("attach", root, target);
        }
        catch (JSException) { Dispose(); } // Manual coordinates remain available.
    }

    public void Dispose()
    {
        tables.Clear();
        receiver?.Dispose();
        receiver = null;
    }
}
