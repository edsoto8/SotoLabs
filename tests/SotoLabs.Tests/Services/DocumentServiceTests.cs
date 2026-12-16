using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class DocumentServiceTests
{
    private readonly DocumentService service = new();
    private int changes;

    public DocumentServiceTests()
    {
        service.Changed += () => changes++;
    }

    private static NotepadDocument Doc(string id) => new() { Id = id, Name = id };

    private static DocumentSnapshot Snap(string id) => new() { Id = id, Name = id };

    private string Order() => string.Join(",", service.Documents.Select(d => d.Id));

    private void AddAll(params string[] ids)
    {
        foreach (var id in ids) service.Add(Doc(id));
    }

    [Fact]
    public void Starts_empty()
    {
        Assert.Empty(service.Documents);
        Assert.Null(service.ActiveId);
        Assert.Null(service.Active);
        Assert.Null(service.Neighbor(1));
        Assert.Null(service.PopClosed());
    }

    [Fact]
    public void Add_inserts_after_active_and_activates()
    {
        AddAll("a", "b", "c");
        Assert.Equal("a,b,c", Order());
        Assert.Equal("c", service.ActiveId);

        service.Activate("a");
        service.Add(Doc("d"));
        Assert.Equal("a,d,b,c", Order());
        Assert.Equal("d", service.ActiveId);
        Assert.Same(service.Find("d"), service.Active);
    }

    [Fact]
    public void Add_without_activate_keeps_active_unless_none()
    {
        service.Add(Doc("a"), activate: false);
        Assert.Equal("a", service.ActiveId); // first document always becomes active

        service.Add(Doc("b"), activate: false);
        Assert.Equal("a", service.ActiveId);
        Assert.Equal("a,b", Order());
    }

    [Fact]
    public void Add_at_explicit_index_is_clamped()
    {
        AddAll("a", "b");
        service.Add(Doc("c"), index: 0);
        service.Add(Doc("d"), index: 99);
        service.Add(Doc("e"), index: -5);
        Assert.Equal("e,c,a,b,d", Order());
    }

    [Fact]
    public void Add_duplicate_id_throws()
    {
        AddAll("a");
        Assert.Throws<InvalidOperationException>(() => service.Add(Doc("a")));
        Assert.Single(service.Documents);
    }

    [Fact]
    public void Activate_returns_false_for_unknown_or_already_active()
    {
        AddAll("a", "b");
        changes = 0;
        Assert.False(service.Activate("b"));
        Assert.False(service.Activate("zzz"));
        Assert.Equal(0, changes);
        Assert.True(service.Activate("a"));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Remove_active_activates_right_neighbor()
    {
        AddAll("a", "b", "c");
        service.Activate("b");
        service.Remove("b");
        Assert.Equal("a,c", Order());
        Assert.Equal("c", service.ActiveId);
    }

    [Fact]
    public void Remove_active_last_tab_activates_left_neighbor()
    {
        AddAll("a", "b", "c");
        service.Remove("c");
        Assert.Equal("b", service.ActiveId);
    }

    [Fact]
    public void Remove_inactive_keeps_active()
    {
        AddAll("a", "b", "c");
        service.Remove("a");
        Assert.Equal("c", service.ActiveId);
        Assert.Equal("b,c", Order());
    }

    [Fact]
    public void Remove_only_tab_clears_active()
    {
        AddAll("a");
        service.Remove("a");
        Assert.Null(service.ActiveId);
        Assert.Empty(service.Documents);
    }

    [Fact]
    public void Remove_unknown_is_a_silent_no_op()
    {
        AddAll("a");
        changes = 0;
        service.Remove("zzz");
        Assert.Equal(0, changes);
        Assert.Equal("a", Order());
    }

    [Fact]
    public void Move_reorders_and_clamps()
    {
        AddAll("a", "b", "c", "d");
        service.Move("a", 2);
        Assert.Equal("b,c,a,d", Order());
        service.Move("d", -10);
        Assert.Equal("d,b,c,a", Order());
        service.Move("d", 100);
        Assert.Equal("b,c,a,d", Order());
    }

    [Fact]
    public void Move_to_same_index_or_unknown_id_does_not_notify()
    {
        AddAll("a", "b");
        changes = 0;
        service.Move("a", 0);
        service.Move("zzz", 1);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Move_does_not_change_active()
    {
        AddAll("a", "b", "c");
        service.Move("c", 0);
        Assert.Equal("c", service.ActiveId);
    }

    [Theory]
    [InlineData("a", "c", true, "b,c,a,d")]
    [InlineData("a", "c", false, "b,a,c,d")]
    [InlineData("d", "a", false, "d,a,b,c")]
    [InlineData("d", "a", true, "a,d,b,c")]
    [InlineData("b", "d", true, "a,c,d,b")]
    public void MoveRelative(string id, string target, bool after, string expected)
    {
        AddAll("a", "b", "c", "d");
        service.MoveRelative(id, target, after);
        Assert.Equal(expected, Order());
    }

    [Fact]
    public void MoveRelative_ignores_self_and_unknown_ids()
    {
        AddAll("a", "b");
        changes = 0;
        service.MoveRelative("a", "a", true);
        service.MoveRelative("a", "zzz", true);
        service.MoveRelative("zzz", "a", true);
        Assert.Equal("a,b", Order());
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Neighbor_wraps_in_both_directions()
    {
        AddAll("a", "b", "c");
        service.Activate("c");
        Assert.Equal("a", service.Neighbor(1));
        Assert.Equal("b", service.Neighbor(-1));
        service.Activate("a");
        Assert.Equal("c", service.Neighbor(-1));
        Assert.Equal("b", service.Neighbor(1));
        Assert.Equal("a", service.Neighbor(3));
        Assert.Equal("c", service.Neighbor(-4));
    }

    [Fact]
    public void Neighbor_with_single_tab_is_itself()
    {
        AddAll("a");
        Assert.Equal("a", service.Neighbor(1));
        Assert.Equal("a", service.Neighbor(-1));
    }

    [Fact]
    public void PushClosed_caps_at_ten_and_returns_evicted_ids()
    {
        for (var i = 1; i <= DocumentService.MaxClosedDocuments; i++)
        {
            Assert.Empty(service.PushClosed(Snap($"c{i}")));
        }

        Assert.Equal(["c1"], service.PushClosed(Snap("c11")));
        Assert.Equal(["c2"], service.PushClosed(Snap("c12")));
        Assert.Equal(10, service.ClosedDocuments.Count);
        Assert.Equal("c12", service.ClosedDocuments[0].Id);
        Assert.Equal("c3", service.ClosedDocuments[^1].Id);
    }

    [Fact]
    public void PushClosed_same_id_moves_to_front_without_duplicate()
    {
        service.PushClosed(Snap("a"));
        service.PushClosed(Snap("b"));
        service.PushClosed(Snap("a"));
        Assert.Equal(["a", "b"], service.ClosedDocuments.Select(c => c.Id));
    }

    [Fact]
    public void PopClosed_returns_most_recent_first()
    {
        service.PushClosed(Snap("a"));
        service.PushClosed(Snap("b"));
        service.PushClosed(Snap("c"));
        Assert.Equal("c", service.PopClosed()!.Id);
        Assert.Equal("b", service.PopClosed()!.Id);
        Assert.Equal("a", service.PopClosed()!.Id);
        Assert.Null(service.PopClosed());
    }

    [Fact]
    public void ClearClosed_empties_list()
    {
        service.PushClosed(Snap("a"));
        service.ClearClosed();
        Assert.Empty(service.ClosedDocuments);
    }

    [Fact]
    public void Load_uses_requested_active_id_when_present()
    {
        service.Load([Doc("a"), Doc("b")], "b", [Snap("x")]);
        Assert.Equal("a,b", Order());
        Assert.Equal("b", service.ActiveId);
        Assert.Equal("x", service.ClosedDocuments.Single().Id);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData(null)]
    public void Load_falls_back_to_first_document(string? activeId)
    {
        service.Load([Doc("a"), Doc("b")], activeId, []);
        Assert.Equal("a", service.ActiveId);
    }

    [Fact]
    public void Load_with_no_documents_has_no_active()
    {
        AddAll("old");
        service.Load([], "old", []);
        Assert.Empty(service.Documents);
        Assert.Null(service.ActiveId);
    }

    [Fact]
    public void Load_replaces_state_and_caps_closed()
    {
        AddAll("old");
        service.PushClosed(Snap("oldClosed"));
        service.Load([Doc("a")], "a", Enumerable.Range(0, 15).Select(i => Snap($"c{i}")));
        Assert.Equal("a", Order());
        Assert.Equal(10, service.ClosedDocuments.Count);
        Assert.Equal("c0", service.ClosedDocuments[0].Id);
    }

    [Fact]
    public void Changed_fires_for_every_mutation()
    {
        service.Add(Doc("a"));                // 1
        service.Add(Doc("b"));                // 2
        service.Activate("a");                // 3
        service.Move("a", 1);                 // 4
        service.MoveRelative("a", "b", false); // 5
        service.PushClosed(Snap("x"));        // 6
        service.PopClosed();                  // 7
        service.ClearClosed();                // 8
        service.Remove("a");                  // 9
        service.Load([], null, []);           // 10
        service.NotifyChanged();              // 11
        Assert.Equal(11, changes);
    }

    [Fact]
    public void ModifiedDocuments_lists_text_or_format_changes()
    {
        service.Add(new NotepadDocument { Id = "a", TextModified = true });
        service.Add(new NotepadDocument { Id = "b" });
        service.Add(new NotepadDocument { Id = "c", FormatModified = true });
        Assert.Equal(["a", "c"], service.ModifiedDocuments.Select(d => d.Id));
    }

    [Fact]
    public void ToSession_captures_documents_active_and_closed()
    {
        service.Add(new NotepadDocument { Id = "a", Name = "a.txt", Encoding = TextEncoding.Utf16Be });
        service.Add(Doc("b"));
        service.PushClosed(Snap("x"));
        service.Activate("a");

        var session = service.ToSession();
        Assert.Equal("a", session.ActiveDocumentId);
        Assert.Equal(["a", "b"], session.Documents.Select(d => d.Id));
        Assert.Equal(TextEncoding.Utf16Be, session.Documents[0].Encoding);
        Assert.Equal("x", session.ClosedDocuments.Single().Id);
        Assert.Equal(EditorSession.CurrentSchemaVersion, session.SchemaVersion);
    }

    [Fact]
    public void CreateUntitled_uses_requested_format()
    {
        var doc = service.CreateUntitled(TextEncoding.Windows1252, LineEnding.Lf);
        Assert.Equal(TextEncoding.Windows1252, doc.Encoding);
        Assert.Equal(LineEnding.Lf, doc.LineEnding);
        Assert.True(doc.IsUntitled);
        Assert.Equal(NotepadDocument.UntitledName, doc.Name);
        Assert.Empty(service.Documents); // not added automatically
    }
}
