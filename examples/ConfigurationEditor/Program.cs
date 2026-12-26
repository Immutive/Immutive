using ConfigurationEditor;

if (args is ["--compare", "snapshots"]) { Comparison.Snapshots(); return; }
if (args is ["--compare"]) { Comparison.Run(); return; }
if (args is ["--check"]) { await Checks.Run(); return; }

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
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
