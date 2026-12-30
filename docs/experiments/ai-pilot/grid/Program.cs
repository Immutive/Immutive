using System.Globalization;
using Host;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
await app.StartAsync();
File.WriteAllText("endpoint.txt", app.Urls.Single());
await app.WaitForShutdownAsync();

[GenerateStructureSchema("routes"), GenerateStructureEdits]
public sealed record Routes(System.Collections.Immutable.ImmutableArray<Trip> Trips);
public sealed record Trip([property: StructureSchemaKey] int Id, string Origin, string Destination, int Zone);
