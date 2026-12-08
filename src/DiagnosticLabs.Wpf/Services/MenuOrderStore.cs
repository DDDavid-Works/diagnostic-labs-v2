using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DiagnosticLabs.Wpf.Services;

/// <summary>The order the Lab Results menu was dragged into, kept on this PC only (per Windows user), never in the database.</summary>
public interface IMenuOrderStore
{
    /// <summary>The saved module ids in order; empty when nothing was saved or the file cannot be read.</summary>
    IReadOnlyList<int> Load();

    /// <summary>Saves the order; an empty list forgets it (back to the default order).</summary>
    void Save(IReadOnlyList<int> moduleIds);
}

/// <summary>
/// Keeps the order in <c>%LOCALAPPDATA%\DiagnosticLabs\menu-order.json</c>, beside the logs, so an update of the program leaves it alone.
/// A missing or damaged file means the default order; a file that cannot be written is logged, never shown as an error.
/// </summary>
public sealed class MenuOrderStore(ILogger<MenuOrderStore> logger, string? path = null) : IMenuOrderStore
{
    private readonly string _path = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiagnosticLabs", "menu-order.json");

    private sealed record Saved(List<int>? LabResults);

    public IReadOnlyList<int> Load()
    {
        try
        {
            if (!File.Exists(_path))
                return [];

            return JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path))?.LabResults ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "The menu order on this PC could not be read; the default order is used");
            return [];
        }
    }

    public void Save(IReadOnlyList<int> moduleIds)
    {
        try
        {
            if (moduleIds.Count == 0)
            {
                File.Delete(_path);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(new Saved([.. moduleIds])));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The menu order could not be saved on this PC");
        }
    }
}
