using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

public enum CardSort
{
    TitleAscending,
    PriorityDescending,
    DueDateAscending,
    CreatedNewest,
    CreatedOldest,
    UpdatedNewest,
}

/// <summary>List (column) operations.</summary>
public sealed class ListService(ProjectStore store)
{
    public BoardList Create(string boardId, string name, int? index = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A list needs a name.", nameof(name));
        _ = store.FindBoard(boardId) ?? throw new ArgumentException("Unknown board.", nameof(boardId));
        return store.Mutate("Add list", scope => CreateIn(scope, boardId, name, index));
    }

    internal static BoardList CreateIn(ChangeScope scope, string boardId, string name, int? index = null)
    {
        var siblings = scope.Store.ActiveListsOf(boardId);
        var list = new BoardList { BoardId = boardId, Name = name.Trim() };
        scope.Add(list);
        Ordering.Place(scope, list, siblings, index ?? siblings.Count, l => l.Position, (l, p) => l.Position = p);
        scope.Log(boardId, null, ActivityAction.ListCreated, list.Name);
        return list;
    }

    public void Rename(BoardList list, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == list.Name) return;
        store.Mutate("Rename list", scope => scope.Touch(list).Name = name.Trim());
    }

    public void SetWipLimit(BoardList list, int? limit) =>
        store.Mutate("Change WIP limit", scope => scope.Touch(list).WipLimit = limit is > 0 ? limit : null);

    /// <summary>Collapsing is a view preference, so it is saved but not undoable.</summary>
    public void ToggleCollapsed(BoardList list) =>
        store.Mutate("Collapse list", scope => { scope.Touch(list).IsCollapsed = !list.IsCollapsed; }, undoable: false);

    /// <summary>Moves a list to <paramref name="index"/> among the active lists of its board.</summary>
    public void Move(BoardList list, int index) =>
        store.Mutate("Move list", scope =>
        {
            var siblings = store.ActiveListsOf(list.BoardId).Where(l => l.Id != list.Id).ToList();
            Ordering.Place(scope, list, siblings, index, l => l.Position, (l, p) => l.Position = p);
        });

    public int IndexOf(BoardList list)
    {
        var lists = store.ActiveListsOf(list.BoardId);
        for (var i = 0; i < lists.Count; i++)
        {
            if (lists[i].Id == list.Id) return i;
        }
        return -1;
    }

    /// <summary>Moves a list with all its cards to another board (appended at the end).</summary>
    public void MoveToBoard(BoardList list, string boardId, int? index = null) =>
        store.Mutate("Move list to board", scope =>
        {
            if (boardId == list.BoardId) return;
            var source = store.FindBoard(list.BoardId);
            var target = store.FindBoard(boardId) ?? throw new ArgumentException("Unknown board.", nameof(boardId));
            var cards = store.CardsIn(list.Id).ToList();
            var siblings = store.ActiveListsOf(boardId);
            scope.Touch(list);
            list.BoardId = boardId;
            Ordering.Place(scope, list, siblings, index ?? siblings.Count, l => l.Position, (l, p) => l.Position = p);
            scope.Touch(target);
            foreach (var card in cards)
            {
                scope.Touch(card);
                card.LabelIds = CardOps.MapLabels(scope, source, target, card.LabelIds);
                card.CustomFieldValues = CardOps.MapFields(source, target, card.CustomFieldValues);
                card.BoardId = boardId;
                card.Number = target.NextCardNumber++;
                card.AutomationMarks.Clear();
            }
        });

    public BoardList Duplicate(BoardList list, string? targetBoardId = null) =>
        store.Mutate("Copy list", scope =>
        {
            var boardId = targetBoardId ?? list.BoardId;
            var index = boardId == list.BoardId ? IndexOf(list) + 1 : store.ActiveListsOf(boardId).Count;
            var copy = CreateIn(scope, boardId, boardId == list.BoardId ? list.Name + " (copy)" : list.Name, index);
            copy.WipLimit = list.WipLimit;
            var i = 0;
            foreach (var card in store.ActiveCardsIn(list.Id).ToList())
            {
                CardOps.Copy(scope, card, copy, i++);
            }
            return copy;
        });

    public void Archive(BoardList list) =>
        store.Mutate("Archive list", scope =>
        {
            scope.Touch(list);
            list.IsArchived = true;
            list.ArchivedAt = scope.Now;
            scope.Log(list.BoardId, null, ActivityAction.ListArchived, list.Name);
        });

    public void Restore(BoardList list) =>
        store.Mutate("Restore list", scope =>
        {
            var siblings = store.ActiveListsOf(list.BoardId);
            scope.Touch(list);
            list.IsArchived = false;
            list.ArchivedAt = null;
            // Keep its original position unless that collides with an active list.
            if (siblings.Any(l => l.Position == list.Position))
                list.Position = Ordering.After(siblings.Select(l => l.Position));
            scope.Log(list.BoardId, null, ActivityAction.ListRestored, list.Name);
        });

    /// <summary>Permanently deletes a list and all its cards.</summary>
    public void Delete(BoardList list) =>
        store.Mutate("Delete list", scope =>
        {
            foreach (var card in store.CardsIn(list.Id).ToList()) scope.Remove(card);
            scope.Remove(list);
        });

    public int MoveAllCards(BoardList from, string toListId)
    {
        var target = store.FindList(toListId) ?? throw new ArgumentException("Unknown list.", nameof(toListId));
        if (target.Id == from.Id) return 0;
        return store.Mutate("Move all cards", scope =>
        {
            var cards = store.ActiveCardsIn(from.Id).ToList();
            var start = store.ActiveCardsIn(target.Id).Count;
            for (var i = 0; i < cards.Count; i++) CardOps.Move(scope, cards[i], target, start + i);
            return cards.Count;
        });
    }

    public int ArchiveAllCards(BoardList list) =>
        store.Mutate("Archive all cards", scope =>
        {
            var cards = store.ActiveCardsIn(list.Id).ToList();
            foreach (var card in cards) CardOps.Archive(scope, card, true);
            return cards.Count;
        });

    /// <summary>Re-orders the cards of a list once. Only on explicit request; nothing re-sorts automatically.</summary>
    public void SortCards(BoardList list, CardSort sort) =>
        store.Mutate("Sort cards", scope =>
        {
            var cards = store.ActiveCardsIn(list.Id);
            IEnumerable<TaskCard> ordered = sort switch
            {
                CardSort.TitleAscending => cards.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase),
                CardSort.PriorityDescending => cards.OrderByDescending(c => c.Priority),
                CardSort.DueDateAscending => cards.OrderBy(c => c.DueDate is null).ThenBy(c => DueDates.DueMoment(c)),
                CardSort.CreatedNewest => cards.OrderByDescending(c => c.CreatedAt),
                CardSort.CreatedOldest => cards.OrderBy(c => c.CreatedAt),
                CardSort.UpdatedNewest => cards.OrderByDescending(c => c.UpdatedAt),
                _ => cards,
            };
            var position = Ordering.Step;
            foreach (var card in ordered.ToList())
            {
                if (card.Position != position) scope.Touch(card).Position = position;
                position += Ordering.Step;
            }
        });
}
