using ConfigurationEditor;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Workspace>("#editor");
await builder.Build().RunAsync();
