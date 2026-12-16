using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SotoLabs;
using SotoLabs.Notepad.Services;
using SotoLabs.Projects.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddProjectsApp();

// Notepad: stateless text services are singletons; state and browser interop are per app instance.
builder.Services.AddSingleton<EncodingService>();
builder.Services.AddSingleton<LineEndingService>();
builder.Services.AddSingleton<SearchService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<EditorStatusStore>();
builder.Services.AddScoped<EditorInteropService>();
builder.Services.AddScoped<FileService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<SettingsService>();

await builder.Build().RunAsync();
