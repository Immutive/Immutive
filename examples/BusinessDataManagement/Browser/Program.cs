using BusinessDataManagement;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddSingleton<BrowserStorage>();
builder.Services.AddSingleton(services => services.GetRequiredService<BrowserStorage>().Current
    ?? throw new InvalidOperationException("Open the database before displaying orders."));
await builder.Build().RunAsync();

namespace BusinessDataManagement
{
    // Workspace resolves the same Store service as on Server, only after OPFS is ready.
    internal sealed class BrowserStorage(IJSRuntime js)
    {
        internal Store? Current { get; private set; }
        internal async Task OpenAsync() => Current = await Store.OpenAsync(js);
    }
}
