using BusinessDataManagement;

if (args is ["--compare", "orders", var path]) { Comparison.Readers(path); return; }
if (args is ["--compare", "collections"]) { OrderIndexes.Run(); return; }
if (args is ["--compare", "snapshots"]) { Comparison.Snapshots(); return; }
if (args is ["--compare"]) { Comparison.Run(); return; }
if (args is ["--check-planning"])
{
    PlanningChecks.Run();
    EvidenceChecks.Run();
    DerivedChecks.Run();

#if ORDER_REFERENCE
    OrderPlanningChecks.Run();
    ReferenceChecks.Run();
#endif
    await PlanPersistenceChecks.Run();
    return;
}
if (args is ["--check-flow"]) { ConsentTests.Run(); await WorkflowTests.Run(); return; }
if (args is ["--check"]) { await Checks.Run(); return; }

if (args is ["--seed-browser"])
{
    const string seedPath = "catalogue.db";
    File.Open(seedPath, FileMode.CreateNew).Dispose();
    _ = new Store(seedPath);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
int minimum = builder.Configuration.GetValue("Intake:MinimumReplacement", 1);
if (minimum is < 1 or > 100) throw new InvalidOperationException("Intake:MinimumReplacement must be 1..100");
int pack = builder.Configuration.GetValue("Intake:ReductionPack", 1);
if (pack is < 1 or > 100) throw new InvalidOperationException("Intake:ReductionPack must be 1..100");
builder.Services.AddSingleton(new IntakePolicy(minimum, pack));
builder.Services.AddSingleton(new Store(builder.Configuration["InventoryPath"] ?? "inventory.db"));
var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/tokens.css", () => Asset("tokens.css", "text/css"));
app.MapGet("/app.css", () => Asset("app.css", "text/css"));
app.MapGet("/app.js", () => Asset("app.js", "text/javascript"));
app.MapGet("/immutive.png", () => Asset("immutive.png", "image/png"));
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

static IResult Asset(string name, string type) =>
    Results.Stream(typeof(App).Assembly.GetManifestResourceStream(name)!, type);

internal sealed record IntakePolicy(int MinimumReplacement, int ReductionPack);
