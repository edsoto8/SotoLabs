using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Core;

public class CommandRegistryTests
{
    private readonly CommandRegistry registry = new();
    private readonly List<string> ran = [];

    private ExplorerCommand Cmd(string id, string category = "General", Func<bool>? when = null) => new()
    {
        Id = id,
        Title = id,
        Category = category,
        IsAvailable = when,
        Execute = inv =>
        {
            ran.Add($"{id}:{inv.Source}");
            return Task.CompletedTask;
        },
    };

    [Fact]
    public void Commands_are_kept_in_registration_order_and_found_by_id()
    {
        registry.Register(Cmd("b"));
        registry.Register(Cmd("a"));
        Assert.Equal(["b", "a"], registry.All.Select(c => c.Id));
        Assert.Equal("a", registry.Find("a")!.Id);
        Assert.Null(registry.Find("A"));
        Assert.Null(registry.Find("missing"));
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        registry.Register(Cmd("a"));
        var ex = Assert.Throws<InvalidOperationException>(() => registry.Register(Cmd("a")));
        Assert.Contains("'a'", ex.Message);
        Assert.Single(registry.All);
    }

    [Fact]
    public async Task ExecuteAsync_runs_available_commands_and_raises_Executed()
    {
        registry.Register(Cmd("a"));
        var executed = new List<(string, string)>();
        registry.Executed += (c, inv) => executed.Add((c.Id, inv.Source));
        Assert.True(await registry.ExecuteAsync("a", CommandInvocation.Palette));
        Assert.Equal(["a:palette"], ran);
        Assert.Equal([("a", "palette")], executed);
    }

    [Fact]
    public async Task ExecuteAsync_refuses_unknown_and_unavailable_commands()
    {
        var available = false;
        registry.Register(Cmd("guarded", when: () => available));
        var executed = 0;
        registry.Executed += (_, _) => executed++;
        Assert.False(await registry.ExecuteAsync("missing", CommandInvocation.Button));
        Assert.False(await registry.ExecuteAsync("guarded", CommandInvocation.Button));
        Assert.Empty(ran);
        Assert.Equal(0, executed);
        available = true;
        Assert.True(await registry.ExecuteAsync("guarded", new CommandInvocation("key", "list", 1)));
        Assert.Equal(["guarded:key"], ran);
    }

    [Fact]
    public void Categories_are_distinct_in_first_seen_order_and_Clear_empties_the_registry()
    {
        registry.Register(Cmd("a", "Navigation"));
        registry.Register(Cmd("b", "View"));
        registry.Register(Cmd("c", "Navigation"));
        Assert.Equal(["Navigation", "View"], registry.Categories);
        registry.Clear();
        Assert.Empty(registry.All);
        Assert.Null(registry.Find("a"));
        registry.Register(Cmd("a"));
        Assert.Single(registry.All);
    }

    [Fact]
    public void Command_defaults_and_context_descriptions()
    {
        var c = Cmd("x");
        Assert.True(c.Available);
        Assert.Equal(CommandContext.Global, c.Context);
        Assert.True(c.InPalette);
        Assert.Empty(c.DefaultKeys(isMac: false));
        Assert.Equal("File list", CommandContext.Describe(CommandContext.List));
        Assert.Equal("Anywhere", CommandContext.Describe(CommandContext.Global));
        Assert.Equal("Anywhere", CommandContext.Describe("unknown"));
        Assert.Equal(5, CommandContext.All.Length);
    }
}
