using System.Text.Json;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;

namespace SotoLabs.Tests.Explorer.Core;

/// <summary>
/// A scripted stand-in for the browser: "import" returns this object as the module, and each call
/// answers with JSON configured per function name (deserialized into whatever type .NET expects,
/// including private DTOs). Every call is recorded so tests can assert what was asked of JS.
/// </summary>
internal sealed class FakeJsModule : IJSRuntime, IJSObjectReference
{
    private readonly Dictionary<string, Func<object?[], string>> responses = new(StringComparer.Ordinal);

    public List<(string Identifier, object?[] Args)> Calls { get; } = [];

    public IEnumerable<string> Identifiers => Calls.Select(c => c.Identifier);

    public FakeJsModule On(string identifier, string json) => On(identifier, _ => json);

    public FakeJsModule On(string identifier, Func<object?[], string> json)
    {
        responses[identifier] = json;
        return this;
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        args ??= [];
        Calls.Add((identifier, args));
        if (identifier == "import") return ValueTask.FromResult((TValue)(object)this);
        if (typeof(TValue) == typeof(IJSVoidResult)) return ValueTask.FromResult(default(TValue)!);
        if (!responses.TryGetValue(identifier, out var respond)) throw new InvalidOperationException($"No scripted answer for '{identifier}'.");
        return ValueTask.FromResult(JsonSerializer.Deserialize<TValue>(respond(args), JsonSerializerOptions.Web)!);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
