using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SotoLabs;
using SotoLabs.Blog.Services;
using SotoLabs.Explorer.Services;
using SotoLabs.Notepad.Services;
using SotoLabs.Projects.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddProjectsApp();

// Blog: reads the post index and posts generated at build time into wwwroot/blog-data.
builder.Services.AddScoped<BlogService>();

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

// File Explorer: read-only file explorer. Everything is per app instance (scoped); file handles
// stay in JavaScript and C# refers to them by mounted-location id + relative path.
builder.Services.AddScoped<BrowserFileSystemService>();
builder.Services.AddScoped<IReadOnlyFileSystem>(sp => sp.GetRequiredService<BrowserFileSystemService>());
builder.Services.AddScoped<BrowserKeyValueStore>();
builder.Services.AddScoped<IKeyValueStore>(sp => sp.GetRequiredService<BrowserKeyValueStore>());
builder.Services.AddScoped<IIndexStore, JsIndexStore>();
builder.Services.AddScoped<NavigationService>();
builder.Services.AddScoped<ExplorerInterop>();
builder.Services.AddScoped<ExplorerSettingsService>();
builder.Services.AddScoped<BookmarkService>();
builder.Services.AddScoped<HistoryService>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<MountService>();
builder.Services.AddScoped<CommandRegistry>();
builder.Services.AddScoped<KeyboardShortcutService>();
builder.Services.AddScoped<PreviewService>();
builder.Services.AddScoped<FileIndexService>();
builder.Services.AddScoped<FileSearchService>();
builder.Services.AddScoped<QuickOpenService>();
builder.Services.AddScoped<DirectoryAnalysisService>();

await builder.Build().RunAsync();
