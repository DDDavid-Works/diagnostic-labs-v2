namespace DiagnosticLabs.Application.Menu;

/// <summary>
/// The order a user dragged the Lab Results menu into on one PC. The order is a list of module ids kept on that PC only (not in the
/// database); these rules turn it into the menu on show and back.
/// </summary>
public static class MenuOrder
{
    /// <summary>
    /// The items in the saved order. An item the saved order does not know (a form made since) keeps its place after the known ones, in the
    /// database order; a saved id that is not on show (switched off, or no permission today) is passed over.
    /// </summary>
    public static IReadOnlyList<MenuItem> Apply(IReadOnlyList<MenuItem> items, IReadOnlyList<int> saved)
    {
        if (saved.Count == 0)
            return items;

        var rank = new Dictionary<int, int>();
        for (var i = 0; i < saved.Count; i++)
            rank.TryAdd(saved[i], i);

        return [.. items
            .Select((item, index) => (item, index))
            .OrderBy(x => rank.TryGetValue(x.item.ModuleId, out var r) ? r : int.MaxValue)
            .ThenBy(x => x.index)
            .Select(x => x.item)];
    }

    /// <summary>
    /// The order to save after the user moved an item: the order on show, with the saved ids that are not on show kept after the id they
    /// followed before, so a module that comes back (permission given again) returns to its old place.
    /// </summary>
    public static IReadOnlyList<int> Merge(IReadOnlyList<int> saved, IReadOnlyList<int> shown)
    {
        var result = shown.Distinct().ToList();
        int? previous = null;
        foreach (var id in saved.Distinct())
        {
            if (!result.Contains(id))
            {
                var at = previous is { } p ? result.IndexOf(p) + 1 : 0;
                result.Insert(at, id);
            }

            previous = id;
        }

        return result;
    }
}
