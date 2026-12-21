using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.StructuralView;

#if EDITING
using Immutive.StructuralView.Editing;
#endif

namespace Checkout;

public sealed record Options(
    string Pair = "live-a", string Scope = "both", bool Compact = false,
    bool Reversed = false, int? Ms = null, string Lang = "en",
    string Action = "compare", int Attempts = 3, int? Saved = null,
    string? Seconds = null, int? SavedMs = null);

// The app transports a projection, not the entire object graph.
// アプリは画面に使う項目を選んで渡します。表示を隠すだけでは権限を制御できません。
public sealed record Row(string Id, string Path, int Time, int Tries);
public sealed record Change(
    string Field, string Route, int? Before, int? After, bool Visible, string Path,
    string Kind, string Label, string? BeforeText, string? AfterText);
public sealed record EditState(
    bool Enabled, bool Valid, int Draft, int Saved, int Calls, bool Dirty,
    bool CanUndo, bool CanRedo, string Status, string Message,
    string Seconds = "", int DraftMs = 0, int SavedMs = 0, string? InputError = null);
public sealed record Result(
    int Count, int Hidden, int Total, Change[] Changes, Row[] Rows, Row[] BeforeRows,
    EditState Edit, string Report, string Type);

[JsonSerializable(typeof(Options), TypeInfoPropertyName = "Input")]
[JsonSerializable(typeof(Result))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class Transport : JsonSerializerContext;

public sealed class Review
{
    internal static (Service, Service) Inputs()
    {
        // <snippet inputs>
        var payR42 = new Route("pay", "/pay",
            new Policy(TimeoutMs: 1000,
                       Retry: new Retry(MaxAttempts: 2)));
        var payA = new Route("pay", "/pay",
            new Policy(TimeoutMs: 2000,
                       Retry: new Retry(MaxAttempts: 3)));
        var status = new Route("health", "/status",
            new Policy(TimeoutMs: 500,
                       Retry: new Retry(MaxAttempts: 1)));

        var before = new Service("checkout", [payR42, status]);
        var after = before with { Routes = [payA, status] };
        // </snippet>
        return (before, after);
    }

    private static readonly (Service Live, Service A) History = Inputs();
    private static Service Revision(int attempts, int savedMs = 2000)
    {
        var after = History.A;
        // <snippet historyB>
        var route = after.Routes[0];
        var revised = route.Policy with
        {
            TimeoutMs = savedMs,
            Retry = new Retry(MaxAttempts: attempts)
        };
        var corrected = after with
        {
            Routes = [route with { Policy = revised },
                      after.Routes[1]]
        };
        // </snippet>
        return corrected;
    }

    private Service corrected = Revision(2);

    private static StructureComparison Both(Service before, Service after)
    {
        // <snippet both>
        var policy = Service.StructureFields
            .Routes.ByKey("pay").Policy;
        StructureComparison diff = Service.StructureSchema
            .Select(policy.TimeoutMs, policy.Retry.MaxAttempts)
            .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureComparison Time(Service before, Service after)
    {
        // <snippet time>
        var policy = Service.StructureFields
            .Routes.ByKey("pay").Policy;
        StructureComparison diff = Service.StructureSchema
            .Select(policy.TimeoutMs)
            .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureComparison All(Service before, Service after)
    {
        // <snippet all>
        StructureComparison diff = Service.StructureSchema
            .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureDisplayComparison Display(StructureComparison diff, CultureInfo language, bool hide)
    {
        // <snippet style>
        var style = new StructureStyle { UICulture = language };
        // </snippet>
        if (hide)
        {
            // <snippet compact>
            var compact = style.WithMember<Retry>(
                nameof(Retry.MaxAttempts), new() { Hidden = true });
            var view = diff.ForDisplay(compact);
            // </snippet>
            return view;
        }
        else
        {
            // <snippet display>
            var view = diff.ForDisplay(style);
            // </snippet>
            return view;
        }
    }

    // A hand-written comparison for this exact pair of present, unique routes.
    // 対象が一つずつ必ず存在する場合に限った、自前の実装です。
    public static int Manual(Service before, Service after)
    {
        // <snippet manual>
        var oldPolicy = before.Routes.Single(r => r.Id == "pay").Policy;
        var newPolicy = after.Routes.Single(r => r.Id == "pay").Policy;

        var count = 0;
        if (oldPolicy.TimeoutMs != newPolicy.TimeoutMs) count++;
        if (oldPolicy.Retry.MaxAttempts != newPolicy.Retry.MaxAttempts) count++;
        // </snippet>
        return count;
    }

    private static Row[] Rows(Service snapshot) => snapshot.Routes.Select(route =>
        new Row(route.Id, route.Path, route.Policy.TimeoutMs, route.Policy.Retry.MaxAttempts)).ToArray();

    private static Change Map(StructureDisplayChange item, CultureInfo language)
    {
        // <snippet change>
        var change = item.Change;
        var before = (int?)change.Before?.Value;
        var after = (int?)change.After?.Value;
        var visible = item.Visibility != StructureChangeVisibility.Hidden;
        // </snippet>
        var field = change.Path.LastSegment!.MemberId!;
        var route = change.Path.Select(s => s.Key).OfType<string>().SingleOrDefault() ?? "";
        var label = item.After?.Name ?? change.After?.GetDisplayName(language) ?? field;
        return new(field, route, before, after, visible, change.Path.ToString(), change.Kind.ToString(),
            label, item.Before?.Text, item.After?.Text);
    }

    // Cache one comparison across changes in presentation. Never use a display name as an ID.
    // 入力と選択が同じ間は比較結果を再利用します。表示名は ID に使いません。
    private sealed record Key(string Pair, string Scope, bool Reversed, int? Ms, Service? Correction);
    private Key? last;
    private StructureComparison selected = null!;
    private int total;
    private Row[] rows = [], beforeRows = [];

    private void Compare(Key key)
    {
        var (before, after) = History;
        switch (key.Pair)
        {
            case "live-a":
                break;
            case "live-b":
                // <snippet liveB>
                after = corrected;
                // </snippet>
                break;
            case "a-b":
                // <snippet proposalB>
                before = after;
                after = corrected;
                // </snippet>
                break;
            case "same":
                // <snippet sameInput>
                after = before;
                // </snippet>
                break;
            case "other":
                // <snippet otherInput>
                after = before with
                {
                    Routes = [before.Routes[0],
                        new("health", "/status", new(750, new(1)))]
                };
                // </snippet>
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(key));
        }
        if (key.Ms is int timeout)
        {
            // <snippet timeoutInput>
            var pay = after.Routes[0];
            var preview = pay.Policy with { TimeoutMs = timeout };
            after = after with
            {
                Routes = [pay with { Policy = preview },
                          after.Routes[1]]
            };
            // </snippet>
        }
        if (key.Reversed)
        {
            // <snippet reverse>
            after = after with
            {
                Routes = [.. after.Routes.Reverse()]
            };
            // </snippet>
        }
        var whole = All(before, after);
        selected = key.Scope switch
        {
            "both" => Both(before, after),
            "time" => Time(before, after),
            "all" => whole,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        total = whole.Changes.Count();
        rows = Rows(after);
        beforeRows = Rows(before);
        last = key;
    }

#if EDITING
    private Func<Options, CultureInfo, Task<EditState>>? session;

    private Func<Options, CultureInfo, Task<EditState>> Start(Service proposal)
    {
        // <snippet begin>
        var edit = Service.StructureSchema.BeginEdit(proposal);
        edit.EnableHistory(20);
        // </snippet>
        // <snippet timeoutUnits>
        var timeout = edit.Fields.Routes.ByKey("pay").Policy.TimeoutMs;
        var units = new EditConversions().Add(timeout, "s",
            ms => ms / 1000m, s => checked((int)(s * 1000m)));
        // </snippet>
        int calls = 0;
        string status = "ready";
        return async (options, culture) =>
        {
            var attempts = options.Attempts;
            if (options.Action == "set")
            {
                // <snippet edit>
                var field = edit.Fields.Routes.ByKey("pay").Policy.Retry.MaxAttempts;
                field.Set(attempts);
                var valid = edit.Validation!.IsValid;
                // </snippet>
                status = valid ? "ready" : "invalid";
            }
            if (options.Action == "seconds")
            {
                var text = options.Seconds ?? "";
                // <snippet timeoutEntry>
                var ms = edit.Fields.Routes.ByKey("pay").Policy.TimeoutMs;
                var seconds = units.Bind(ms, () => new(EditMode.Editable), culture);
                seconds.Input(text);
                // </snippet>
                status = "ready";
            }
            if (options.Action is "undo" or "redo")
            {
                if (options.Action == "undo")
                {
                    // <snippet undo>
                    edit.Undo();
                    // </snippet>
                }
                else
                {
                    // <snippet redo>
                    edit.Redo();
                    // </snippet>
                }
                status = edit.Validation!.IsValid ? "ready" : "invalid";
            }
            if (options.Action is "save" or "reject")
            {
                // The host owns persistence. This demo can simulate a rejection.
                // 保存はアプリの責務です。ここではメモリ上で拒否と成功を再現します。
                bool reject = options.Action == "reject";
                // <snippet save>
                Task<Service?> Save(Service candidate, CancellationToken token)
                {
                    calls++;
                    return Task.FromResult<Service?>(reject ? null : candidate);
                }
                var accepted = await edit.CommitAsync(Save);
                // </snippet>
                if (accepted)
                {
                    corrected = edit.Original;
                    status = "saved";
                }
                else if (edit.HasChanges && edit.Validation!.IsValid) status = "rejected";
            }
            var issue = edit.Validation!.Issues.FirstOrDefault();
            var time = edit.Fields.Routes.ByKey("pay").Policy.TimeoutMs;
            var cell = units.Bind(time, () => new(EditMode.Editable), culture);
            bool validInput = !edit.HasInvalidInput && edit.Validation.IsValid;
            if (!validInput) status = "invalid";
            return new EditState(true, validInput,
                edit.Fields.Routes.ByKey("pay").Policy.Retry.MaxAttempts.Value,
                edit.Original.Routes[0].Policy.Retry.MaxAttempts, calls, edit.HasChanges,
                edit.CanUndo, edit.CanRedo, status, issue?.GetMessage(culture) ?? "",
                cell.Text!, time.Value, edit.Original.Routes[0].Policy.TimeoutMs, time.InputError?.ToString());
        };
    }
#endif

    public async Task<Result> Run(Options options)
    {
        var language = CultureInfo.GetCultureInfo(options.Lang == "ja" ? "ja" : "en");
#if EDITING
        if (options.Action == "reset")
        {
            session = null;
            corrected = Revision(2);
        }
        else if (session == null && options.Saved is >= 1 and <= 5)
        {
            // Restore only a valid saved baseline from the shared URL. No save callback is run.
            // 共有 URL から有効な保存値だけを復元します。保存コールバックは呼びません。
            corrected = Revision(options.Saved.Value,
                options.SavedMs is >= 1 and <= 600000 ? options.SavedMs.Value : 2000);
            session = Start(corrected);
        }
        session ??= Start(History.A);
        var edit = await session(options, language);
#else
        var edit = await Task.FromResult(new EditState(false, true, 3, 3, 0, false, false, false, "ready", ""));
#endif
        var key = new Key(options.Pair, options.Scope, options.Reversed, options.Ms,
            options.Pair is "live-b" or "a-b" ? corrected : null);
        if (last != key) Compare(key);
        var view = Display(selected, language, options.Compact);
        // <snippet output>
        var report = view.RenderMarkdown();
        // </snippet>
        return new(view.ChangeCount, view.HiddenChangeCount, total,
            view.Changes.Select(item => Map(item, language)).ToArray(),
            rows, beforeRows, edit, report, selected.GetType().Name);
    }

    public async Task<string> RunJson(string input)
    {
        var options = JsonSerializer.Deserialize(input, Transport.Default.Input)
            ?? throw new ArgumentException("Expected an options object.", nameof(input));
        return JsonSerializer.Serialize(await Run(options), Transport.Default.Result);
    }
}
