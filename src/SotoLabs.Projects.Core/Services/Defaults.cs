using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Default lists, labels and the built-in board templates.</summary>
public static class Defaults
{
    public static readonly IReadOnlyList<string> Lists = ["Backlog", "To Do", "In Progress", "Review", "Done"];

    public static List<Label> Labels() =>
    [
        new() { Name = "Bug", Color = "red" },
        new() { Name = "Feature", Color = "green" },
        new() { Name = "Enhancement", Color = "sky" },
        new() { Name = "Documentation", Color = "blue" },
        new() { Name = "Research", Color = "purple" },
        new() { Name = "Maintenance", Color = "orange" },
        new() { Name = "Testing", Color = "yellow" },
        new() { Name = "Personal", Color = "pink" },
    ];

    /// <summary>"Moves into the last list → complete" and "moves out of it → incomplete", with list indexes as ids.</summary>
    public static List<AutomationRule> DoneRules(int doneIndex) =>
    [
        new() { Trigger = RuleTrigger.CardEntersList, TriggerListId = doneIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), Action = RuleAction.MarkComplete },
        new() { Trigger = RuleTrigger.CardLeavesList, TriggerListId = doneIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), Action = RuleAction.MarkIncomplete },
    ];

    public const string BasicTemplateId = "builtin-basic";

    public static IReadOnlyList<BoardTemplate> BuiltInTemplates { get; } = CreateBuiltIns();

    private static List<BoardTemplate> CreateBuiltIns()
    {
        BoardTemplate Make(string id, string name, string description, string color, params string[] lists) => new()
        {
            Id = id,
            Name = name,
            Description = description,
            IsBuiltIn = true,
            BackgroundColor = color,
            Lists = [.. lists],
            Labels = Labels(),
            Rules = DoneRules(lists.Length - 1),
        };

        var software = Make("builtin-software", "Software Development", "Plan, build, review and ship features.", "indigo",
            "Backlog", "Ready for Development", "In Development", "Code Review", "QA Testing", "Ready for Release", "Done");
        software.CustomFields =
        [
            new() { Name = "Story points", Type = CustomFieldType.Number, ShowOnCard = true },
            new() { Name = "Sprint", Type = CustomFieldType.Text },
            new() { Name = "GitHub issue", Type = CustomFieldType.Url },
            new() { Name = "Release version", Type = CustomFieldType.Text },
        ];

        var bugs = Make("builtin-bugs", "Bug Tracking", "Triage and fix reported defects.", "red",
            "Reported", "Triaged", "Investigating", "In Progress", "Testing", "Resolved");
        bugs.CustomFields =
        [
            new() { Name = "Environment", Type = CustomFieldType.Dropdown, Options = ["Production", "Staging", "Development"], ShowOnCard = true },
            new() { Name = "Ticket number", Type = CustomFieldType.Text },
        ];

        var project = Make("builtin-project", "Project Management", "Track a project from planning to completion.", "teal",
            "Planning", "Not Started", "In Progress", "Blocked", "Review", "Completed");
        project.CustomFields =
        [
            new() { Name = "Estimated hours", Type = CustomFieldType.Number, ShowOnCard = true },
            new() { Name = "Actual hours", Type = CustomFieldType.Number },
        ];

        return
        [
            Make(BasicTemplateId, "Basic Kanban", "Backlog, To Do, In Progress, Review and Done.", "blue", [.. Lists]),
            software,
            Make("builtin-personal", "Personal Task Management", "Capture and schedule your own tasks.", "green",
                "Inbox", "Today", "This Week", "Upcoming", "Done"),
            project,
            Make("builtin-learning", "Learning Roadmap", "Work through topics until they are mastered.", "purple",
                "Topics to Learn", "Currently Learning", "Practice", "Review", "Mastered"),
            WithoutRules(Make("builtin-weekly", "Weekly Planning", "Plan the week day by day.", "orange",
                "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Weekend")),
            bugs,
        ];
    }

    private static BoardTemplate WithoutRules(BoardTemplate template)
    {
        // Moving to "Weekend" should not complete a card.
        template.Rules = [];
        return template;
    }
}
