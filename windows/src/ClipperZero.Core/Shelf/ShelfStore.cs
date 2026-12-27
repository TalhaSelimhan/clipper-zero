using System.Diagnostics;
using System.Text.Json;

namespace ClipperZero.Core;

/// <summary>A file or link that was dropped on the shelf.</summary>
/// <param name="Target">The path of a file or folder, or the address of a link.</param>
public sealed record ShelfDrop(string Name, string Target, bool IsLink = false);

/// <summary>Something the shelf is holding until it is dragged out again.</summary>
/// <param name="Target">The original file, or the shelf's own copy if the original was temporary. For a link, its address.</param>
/// <param name="DropId">Shared by files that were dropped together. Null for one that was dropped on its own.</param>
public sealed record ShelfItem(Guid Id, string Name, string Target, bool IsLink, Guid? DropId, DateTimeOffset AddedAt)
{
    public bool IsMissing => !IsLink && !Path.Exists(Target);
}

/// <summary>The items of one drop that are still on the shelf.</summary>
public sealed record ShelfGroup(Guid Id, IReadOnlyList<ShelfItem> Items);

/// <summary>
/// The items on the shelf, newest first. They live in their own small file and not in the clipboard history, which
/// deletes its oldest entries past a limit. The shelf must never lose items that way.
/// </summary>
public sealed class ShelfStore
{
    private readonly string _path;
    /// <summary>Holds the shelf's own copies of temporary files, each in a folder named after its item.</summary>
    private readonly string _copies;
    private readonly string _temporaryFolder;
    private List<ShelfItem> _items = [];

    /// <param name="folder">Where the shelf keeps its list and its copies.</param>
    /// <param name="temporaryFolder">Files in here are copied, because they get cleaned up without the user asking.</param>
    public ShelfStore(string folder, string? temporaryFolder = null)
    {
        _path = Path.Combine(folder, "shelf.json");
        _copies = Path.Combine(folder, "shelf");
        _temporaryFolder = Path.GetFullPath(temporaryFolder ?? Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Load();
    }

    public event Action? Changed;

    public IReadOnlyList<ShelfItem> Items => _items;

    /// <summary>The items as they were dropped, with files that arrived together in one group.</summary>
    public IReadOnlyList<ShelfGroup> Groups =>
        [.. _items.GroupBy(item => item.DropId ?? item.Id).Select(group => new ShelfGroup(group.Key, [.. group]))];

    /// <summary>Adds what was dropped, also if the same file is already on the shelf. Returns false if nothing could be kept.</summary>
    public bool Add(IReadOnlyList<ShelfDrop> drops)
    {
        Guid? dropId = drops.Count > 1 ? Guid.NewGuid() : null;
        var added = drops.Select(drop => MakeItem(drop, dropId)).OfType<ShelfItem>().ToList();
        if (added.Count == 0) return false;
        _items.InsertRange(0, added);
        SaveAndNotify();
        return true;
    }

    /// <summary>Takes items off the shelf because the user does not want them there. The original files are not touched.</summary>
    public void Remove(IReadOnlyCollection<Guid> ids)
    {
        HandOver(ids);
        foreach (var id in ids) DeleteCopy(CopyFolder(id));
    }

    /// <summary>
    /// Takes items off the shelf because another app has accepted them. That app may still be reading the files, so a
    /// copy that the shelf made stays until the app starts again.
    /// </summary>
    public void HandOver(IReadOnlyCollection<Guid> ids)
    {
        if (_items.RemoveAll(item => ids.Contains(item.Id)) > 0) SaveAndNotify();
    }

    public void Clear() => Remove([.. _items.Select(item => item.Id)]);

    private ShelfItem? MakeItem(ShelfDrop drop, Guid? dropId)
    {
        var id = Guid.NewGuid();
        var target = drop.Target;
        if (!drop.IsLink)
        {
            try
            {
                target = Path.GetFullPath(target);
                if (!Path.Exists(target)) return null;
                if (target.StartsWith(_temporaryFolder, StringComparison.OrdinalIgnoreCase)) target = Copy(target, CopyFolder(id));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Trace.TraceWarning($"A dropped file could not be kept: {error.Message}");
                DeleteCopy(CopyFolder(id));
                return null;
            }
        }
        return new ShelfItem(id, drop.Name, target, drop.IsLink, dropId, DateTimeOffset.UtcNow);
    }

    // ---- Copies ----

    private string CopyFolder(Guid id) => Path.Combine(_copies, id.ToString("N"));

    private static string Copy(string source, string folder)
    {
        var target = Path.Combine(folder, Path.GetFileName(Path.TrimEndingDirectorySeparator(source)));
        Directory.CreateDirectory(folder);
        if (File.Exists(source))
        {
            File.Copy(source, target);
            return target;
        }

        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
        return target;
    }

    /// <summary>Only ever called for folders that the shelf made, never for an original.</summary>
    private static void DeleteCopy(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Still in use. The next start tries again.
        }
    }

    // ---- Storage ----

    private void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            _items = JsonSerializer.Deserialize<List<ShelfItem>>(File.ReadAllBytes(_path)) ?? [];
        }
        catch (JsonException error)
        {
            Trace.TraceError($"The shelf could not be read: {error.Message}");
            // The next save would overwrite the list, so set it aside. The copies stay too.
            File.Move(_path, Path.ChangeExtension(_path, ".unreadable.json"), overwrite: true);
            return;
        }

        if (!Directory.Exists(_copies)) return;
        var used = _items.Select(item => CopyFolder(item.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Directory.GetDirectories(_copies).Where(folder => !used.Contains(folder))) DeleteCopy(folder);
    }

    private void SaveAndNotify()
    {
        try
        {
            var temporary = _path + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(_items));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError($"The shelf could not be saved: {error.Message}");
        }
        Changed?.Invoke();
    }
}
