using System.Text;
using System.Text.RegularExpressions;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

/// <summary>Shared helpers for the QA test classes.</summary>
internal static class Qa
{
    /// <summary>Every persisted entity, serialized and sorted by kind then id. Activity is excluded (it is append-only).</summary>
    public static string State(ProjectStore store)
    {
        var sb = new StringBuilder();
        void Add(IEnumerable<IEntity> items)
        {
            foreach (var e in items.OrderBy(e => e.Id, StringComparer.Ordinal)) sb.Append(ProjectJson.Serialize(e)).Append('\n');
        }
        Add(store.Workspaces.Values);
        Add(store.Boards.Values);
        Add(store.Lists.Values);
        Add(store.Cards.Values);
        Add(store.Templates.Values);
        return sb.ToString();
    }

    /// <summary>Runs <paramref name="op"/>, then checks undo restores the exact prior state and redo the exact result.</summary>
    public static void AssertUndoRedo(TestApp app, Action op)
    {
        var before = State(app.Store);
        op();
        var after = State(app.Store);
        Assert.NotEqual(before, after);
        Assert.True(app.Store.Undo());
        Assert.Equal(before, State(app.Store));
        Assert.True(app.Store.Redo());
        Assert.Equal(after, State(app.Store));
        Assert.True(app.Store.Undo());
        Assert.Equal(before, State(app.Store));
    }

    public static TaskCard Card(this TestApp app, string id) => app.Store.FindCard(id)!;

    public static Board CurrentBoard(this TestApp app) => app.Store.FindBoard(app.Board.Id)!;

    public static TaskCard AddCard(this TestApp app, string list, string title, int? index = null) =>
        app.Cards.Create(app.List(list).Id, title, index);

    public static List<string> TitlesIn(this TestApp app, string list) =>
        app.Store.ActiveCardsIn(app.List(list).Id).Select(c => c.Title).ToList();

    public static string LabelId(this TestApp app, string name) => app.CurrentBoard().Labels.First(l => l.Name == name).Id;

    public static List<ActivityEntry> ActivityOf(this TestApp app, TaskCard card) =>
        app.Store.ActivityOf(card.BoardId).Where(a => a.CardId == card.Id).ToList();

    /// <summary>True when no HTML tag in <paramref name="html"/> is executable or carries an event handler / script URL.</summary>
    public static void AssertSafeHtml(string html)
    {
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"href\s*=\s*""?\s*(javascript|data|vbscript):", RegexOptions.IgnoreCase), html);
        foreach (Match tag in Regex.Matches(html, @"<[^>]*>"))
        {
            Assert.DoesNotMatch(new Regex(@"\son\w+\s*=", RegexOptions.IgnoreCase), tag.Value);
            Assert.DoesNotMatch(new Regex(@"javascript:", RegexOptions.IgnoreCase), tag.Value);
        }
        // Every tag must be one of the few the renderer is allowed to emit.
        foreach (Match tag in Regex.Matches(html, @"<\/?([a-zA-Z0-9]+)"))
        {
            Assert.Contains(tag.Groups[1].Value.ToLowerInvariant(),
                new[] { "p", "br", "h3", "h4", "h5", "ul", "ol", "li", "blockquote", "pre", "code", "strong", "em", "del", "a", "hr" });
        }
    }

    public static AutomationRule Rule(RuleTrigger trigger, RuleAction action, string? triggerList = null, string? actionList = null, string? label = null, int days = 1) =>
        new() { Trigger = trigger, Action = action, TriggerListId = triggerList, ActionListId = actionList, ActionLabelId = label, Days = days };
}
