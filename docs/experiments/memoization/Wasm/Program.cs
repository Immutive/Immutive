using Wasm;
using System;
using System.Globalization;
using System.IO;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var log = new StringWriter();
Console.SetOut(log);
Console.SetError(log);
Cases.Apps();
builder.RootComponents.Add<Probe>("#probe");
Probe.Results = log.ToString();
await builder.Build().RunAsync();
