using BusinessDataManagement;

if (args is ["--compare", "orders", var path]) { Comparison.Readers(path); return; }
if (args is ["--compare", "equivalent", var first]) { OrderIndexes.Equivalent(first == "hand"); return; }
if (args is ["--compare", "collections"]) { OrderIndexes.Run(); return; }
if (args is ["--compare", "snapshots"]) { Comparison.Snapshots(); return; }
if (args is ["--compare"]) { Comparison.Run(); return; }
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
