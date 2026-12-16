using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Components;

/// <summary>bUnit context with the services Notepad components inject.</summary>
public abstract class NotepadTestContext : BunitContext
{
    protected NotepadTestContext()
    {
        // EditorInteropService never imports its module in tests, so every call is a no-op;
        // Loose mode covers anything that still reaches IJSRuntime.
        JSInterop.Mode = JSRuntimeMode.Loose;
        // Registered as an instance: the container does not dispose it, which matters because
        // EditorInteropService is IAsyncDisposable-only and xUnit disposes the context synchronously.
        Services.AddSingleton(new EditorInteropService(JSInterop.JSRuntime));
        Services.AddSingleton<EditorStatusStore>();
    }
}
