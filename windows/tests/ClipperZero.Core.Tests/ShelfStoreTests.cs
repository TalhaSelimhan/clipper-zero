namespace ClipperZero.Core.Tests;

public sealed class ShelfStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipper-zero-shelf").FullName;
    private readonly string _data, _documents, _temporary;

    public ShelfStoreTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;
        _documents = Directory.CreateDirectory(Path.Combine(_root, "documents")).FullName;
        _temporary = Directory.CreateDirectory(Path.Combine(_root, "temporary")).FullName;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ShelfStore Open() => new(_data, _temporary);

    private static ShelfDrop MakeFile(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, name);
        return new ShelfDrop(name, path);
    }

    [Fact]
    public void Items_stay_after_a_restart_with_the_newest_first()
    {
        var file = MakeFile(_documents, "a.txt");
        var store = Open();
        Assert.True(store.Add([file]));
        Assert.True(store.Add([new ShelfDrop("Example", "https://example.com", IsLink: true)]));

        var items = Open().Items;
        Assert.Equal(["Example", "a.txt"], items.Select(item => item.Name));
        Assert.Equal(file.Target, items[1].Target);
        Assert.False(items[0].IsMissing);
    }

    [Fact]
    public void Files_dropped_together_are_one_group_and_the_same_file_counts_twice()
    {
        var store = Open();
        var (a, b) = (MakeFile(_documents, "a.txt"), MakeFile(_documents, "b.txt"));
        store.Add([a, b]);
        store.Add([a]);
        Assert.Equal([1, 2], store.Groups.Select(group => group.Items.Count));

        store.Remove([store.Groups[1].Items[0].Id]);
        Assert.Equal(["a.txt", "b.txt"], store.Items.Select(item => item.Name));
        Assert.True(File.Exists(a.Target));
    }

    [Fact]
    public void Temporary_files_and_folders_are_copied()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temporary, "folder", "inner")).Parent!.FullName;
        MakeFile(Path.Combine(folder, "inner"), "deep.txt");
        var store = Open();
        store.Add([MakeFile(_temporary, "shot.png"), new ShelfDrop("folder", folder)]);
        Directory.Delete(_temporary, recursive: true);

        Assert.All(store.Items, item => Assert.False(item.IsMissing));
        Assert.Equal("shot.png", File.ReadAllText(store.Items[0].Target));
        Assert.Equal("deep.txt", File.ReadAllText(Path.Combine(store.Items[1].Target, "inner", "deep.txt")));

        var copy = store.Items[0].Target;
        store.Remove([store.Items[0].Id]);
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void A_copy_that_was_handed_over_stays_until_the_next_start()
    {
        var store = Open();
        store.Add([MakeFile(_temporary, "shot.png")]);
        var copy = store.Items[0].Target;
        store.HandOver([store.Items[0].Id]);
        Assert.Empty(store.Items);
        Assert.True(File.Exists(copy));
        Open();
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void A_deleted_original_is_missing_and_a_file_that_is_not_there_is_not_kept()
    {
        var store = Open();
        var file = MakeFile(_documents, "a.txt");
        store.Add([file]);
        File.Delete(file.Target);
        Assert.True(store.Items[0].IsMissing);
        Assert.False(store.Add([file]));
        Assert.Single(store.Items);
    }

    [Fact]
    public void An_unreadable_list_is_set_aside()
    {
        File.WriteAllText(Path.Combine(_data, "shelf.json"), "{ nonsense");
        Assert.Empty(Open().Items);
        Assert.Equal("{ nonsense", File.ReadAllText(Path.Combine(_data, "shelf.unreadable.json")));
    }
}
