using ClipperZero.Core;

namespace ClipperZero.Core.Tests;

public sealed class PanelViewModelTests : IDisposable
{
    private readonly TestWorld _world = new();

    public void Dispose() => _world.Dispose();

    private PanelViewModel Panel => _world.Panel;

    [Fact]
    public void Clips_load_in_pages_while_moving_down()
    {
        for (var i = 0; i < 120; i++) _world.Copy($"clip {i}");
        Panel.Reset();
        Assert.Equal("50 of 120 clips", Panel.FooterText);

        for (var i = 0; i < 119; i++) Panel.MoveSelection(1);
        Assert.Equal(119, Panel.SelectedIndex);
        Assert.Equal("clip 0", Panel.SelectedItem!.Clip!.PreviewText);
        Assert.Equal("120 clips", Panel.FooterText);

        Panel.MoveSelection(1);
        Assert.Equal(119, Panel.SelectedIndex);
    }

    [Fact]
    public void Search_covers_snippets_and_clips_with_snippets_first()
    {
        _world.Copy("deploy notes");
        _world.Copy("other");
        _world.Store.AddSnippet("Deploy", "make release");

        Panel.SearchText = "DEPLOY";
        Assert.Equal("2 results", Panel.FooterText);
        Assert.NotNull(Panel.Items[0].Snippet);
        Assert.Equal("deploy notes", Panel.Items[1].Clip!.PreviewText);
    }

    [Fact]
    public async Task Search_finds_secure_clips_by_label_but_never_by_content()
    {
        _world.Copy("AKIAIOSFODNN7EXAMPLE");
        _world.Store.AddSnippet("Door", "code 4711");
        Panel.Segment = PanelSegment.Snippets;
        await Panel.ToggleSecureAsync();

        Panel.SearchText = "aws key";
        Assert.Single(Panel.Items);
        Panel.SearchText = "IOSFODNN";
        Assert.Empty(Panel.Items);
        Panel.SearchText = "4711";
        Assert.Empty(Panel.Items);
        Panel.SearchText = "door";
        Assert.Single(Panel.Items);
    }

    [Theory]
    [InlineData("IMAGE", "image")]
    [InlineData("İSTANBUL", "istanbul")]
    [InlineData("ılık", "ILIK")]
    [InlineData("résumé", "resume")]
    [InlineData("100% sure_thing", "% sure_")]
    public void Search_ignores_case_and_accents_in_any_system_language(string text, string query)
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.True(TextSearch.Contains(text, query));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void The_selection_follows_its_item_when_something_new_is_copied()
    {
        _world.Copy("a");
        _world.Copy("b");
        Panel.Reset();
        Panel.MoveSelection(1);
        _world.Copy("c");
        Assert.Equal("a", Panel.SelectedItem!.Clip!.PreviewText);
    }

    [Fact]
    public void Deleting_selects_the_neighbour()
    {
        _world.Copy("a");
        _world.Copy("b");
        Panel.Reset();
        Panel.MoveSelection(1);
        Panel.DeleteSelected();
        Assert.Equal("b", Panel.SelectedItem!.Clip!.PreviewText);
        Panel.DeleteSelected();
        Assert.Null(Panel.SelectedItem);
        Panel.DeleteSelected();
        Panel.MoveSelection(1);
    }

    [Fact]
    public void Using_an_item_moves_it_to_the_top()
    {
        _world.Copy("a");
        _world.Copy("b");
        Panel.Reset();
        _world.Clock.Advance(TimeSpan.FromSeconds(1));
        Panel.MarkUsed(Panel.Items[1]);
        Assert.Equal(["a", "b"], _world.Store.GetClips().Select(clip => clip.PreviewText));

        foreach (var name in new[] { "x", "y", "z" }) _world.Store.AddSnippet(name, name);
        Panel.Segment = PanelSegment.Snippets;
        Panel.MarkUsed(Panel.Items[2]);
        Assert.Equal(["z", "x", "y"], _world.Store.GetSnippets().Select(snippet => snippet.Name));
        _world.Store.MoveSnippet(_world.Store.GetSnippets()[0].Id, 1);
        Assert.Equal(["x", "z", "y"], _world.Store.GetSnippets().Select(snippet => snippet.Name));
        _world.Store.MoveSnippet(_world.Store.GetSnippets()[0].Id, -1);
        Assert.Equal(["x", "z", "y"], _world.Store.GetSnippets().Select(snippet => snippet.Name));
    }

    [Fact]
    public void Snippets_are_added_from_the_panel_only_when_complete()
    {
        Panel.BeginAddSnippet();
        Assert.False(Panel.IsAddingSnippet);

        Panel.Segment = PanelSegment.Snippets;
        Panel.BeginAddSnippet();
        Panel.NewSnippetName = "Greeting";
        Assert.False(Panel.SaveNewSnippet());
        Assert.True(Panel.IsAddingSnippet);

        Panel.NewSnippetValue = " Hello there ";
        Assert.True(Panel.SaveNewSnippet());
        Assert.False(Panel.IsAddingSnippet);
        Assert.Equal("Hello there", Assert.Single(Panel.Items).Snippet!.Value);
    }

    [Fact]
    public void Clearing_history_keeps_pinned_clips_and_snippets()
    {
        _world.Copy("a");
        _world.Copy("b");
        Panel.TogglePin();
        var pinned = Assert.Single(_world.Store.GetPinnedClips()).PreviewText;
        _world.Store.AddSnippet("s", "s");

        _world.Store.ClearHistory();
        Assert.Equal(pinned, Assert.Single(_world.Store.GetClips()).PreviewText);
        Assert.Single(_world.Store.GetSnippets());
    }
}
