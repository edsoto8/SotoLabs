using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// The single list of commands. Keyboard shortcuts, the command palette, toolbar buttons and
/// context menus all look commands up here by id.
/// </summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<string, ExplorerCommand> commands = new(StringComparer.Ordinal);
    private readonly List<ExplorerCommand> ordered = [];

    public IReadOnlyList<ExplorerCommand> All => ordered;

    public void Register(ExplorerCommand command)
    {
        if (!commands.TryAdd(command.Id, command)) throw new InvalidOperationException($"Command '{command.Id}' is already registered.");
        ordered.Add(command);
    }

    public void Clear()
    {
        commands.Clear();
        ordered.Clear();
    }

    public ExplorerCommand? Find(string id) => commands.GetValueOrDefault(id);

    /// <summary>Runs a command if it exists and is available. Returns false otherwise.</summary>
    public async Task<bool> ExecuteAsync(string id, CommandInvocation invocation)
    {
        if (!commands.TryGetValue(id, out var command) || !command.Available) return false;
        await command.Execute(invocation);
        Executed?.Invoke(command, invocation);
        return true;
    }

    /// <summary>Raised after a command ran (history uses it for "recently used").</summary>
    public event Action<ExplorerCommand, CommandInvocation>? Executed;

    public IEnumerable<string> Categories => ordered.Select(c => c.Category).Distinct();
}
