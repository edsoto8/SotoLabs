using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>
/// Fractional ordering: each item has a double position and a move only changes the moved item, so a
/// move writes one record. When neighbouring positions get too close the siblings are renumbered.
/// </summary>
public static class Ordering
{
    public const double Step = 1024;
    private const double MinGap = 1e-6;

    /// <summary>Position for appending after the given siblings.</summary>
    public static double After(IEnumerable<double> positions)
    {
        var max = double.NaN;
        foreach (var p in positions) max = double.IsNaN(max) ? p : Math.Max(max, p);
        return double.IsNaN(max) ? Step : max + Step;
    }

    /// <summary>Position for prepending before the given siblings.</summary>
    public static double Before(IEnumerable<double> positions)
    {
        var min = double.NaN;
        foreach (var p in positions) min = double.IsNaN(min) ? p : Math.Min(min, p);
        return double.IsNaN(min) ? Step : min - Step;
    }

    /// <summary>
    /// Places <paramref name="item"/> at <paramref name="index"/> among <paramref name="siblings"/>
    /// (which must not contain the item and must be in display order). Renumbers the siblings through
    /// the scope if there is no room.
    /// </summary>
    public static void Place<T>(ChangeScope scope, T item, IReadOnlyList<T> siblings, int index, Func<T, double> get, Action<T, double> set)
        where T : class, IEntity
    {
        index = Math.Clamp(index, 0, siblings.Count);

        // Already in place: keep the position so the operation is a no-op.
        var current = get(item);
        var afterPrevious = index == 0 || get(siblings[index - 1]) < current;
        var beforeNext = index == siblings.Count || current < get(siblings[index]);
        if (afterPrevious && beforeNext) return;

        double position;
        if (siblings.Count == 0) position = Step;
        else if (index == 0) position = get(siblings[0]) - Step;
        else if (index == siblings.Count) position = get(siblings[^1]) + Step;
        else
        {
            var a = get(siblings[index - 1]);
            var b = get(siblings[index]);
            if (b - a > MinGap) position = a + (b - a) / 2;
            else
            {
                // No room: renumber everything, leaving a gap at index.
                for (var i = 0; i < siblings.Count; i++)
                {
                    var target = (i < index ? i + 1 : i + 2) * Step;
                    if (get(siblings[i]) != target)
                    {
                        scope.Touch(siblings[i]);
                        set(siblings[i], target);
                    }
                }
                position = (index + 1) * Step;
            }
        }
        scope.Touch(item);
        set(item, position);
    }
}
