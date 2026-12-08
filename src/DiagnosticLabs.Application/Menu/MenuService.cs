using DiagnosticLabs.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.Menu;

public sealed record MenuItem(int ModuleId, string Name);

/// <param name="CanReorder">The Lab Results group: its items can be dragged into each user's own order on their PC.</param>
public sealed record MenuGroup(string Name, IReadOnlyList<MenuItem> Items, bool CanReorder = false);

public interface IMenuService
{
    /// <summary>The navigation menu for the signed-in user: only active modules they may open.</summary>
    Task<IReadOnlyList<MenuGroup>> GetMenuAsync(CancellationToken cancellationToken = default);
}

public sealed class MenuService(IAppDbContext db, ICurrentUser currentUser) : IMenuService
{
    public async Task<IReadOnlyList<MenuGroup>> GetMenuAsync(CancellationToken cancellationToken = default)
    {
        // Lab Results is the group the built-in result modules belong to (its name is the client's to change).
        var labResultsTypeId = await db.Modules.AsNoTracking()
            .Where(m => m.Id == ModuleIds.Urinalysis)
            .Select(m => (int?)m.ModuleTypeId)
            .FirstOrDefaultAsync(cancellationToken);

        var modules = await db.Modules
            .AsNoTracking()
            .Where(m => m.IsActive && m.ModuleType.IsActive && m.Id != ModuleIds.ChangePassword)
            .OrderBy(m => m.ModuleType.SortOrder).ThenBy(m => m.SortOrder)
            .Select(m => new { m.Id, m.ModuleName, GroupId = m.ModuleType.Id, Group = m.ModuleType.ModuleTypeName, m.ModuleType.IsAdmin })
            .ToListAsync(cancellationToken);

        return modules
            .Where(m => currentUser.CanAccess(m.Id) && (!m.IsAdmin || currentUser.IsAdmin))
            .GroupBy(m => (m.GroupId, m.Group))
            .Select(g => new MenuGroup(g.Key.Group, [.. g.Select(m => new MenuItem(m.Id, m.ModuleName))], g.Key.GroupId == labResultsTypeId))
            .ToList();
    }
}
