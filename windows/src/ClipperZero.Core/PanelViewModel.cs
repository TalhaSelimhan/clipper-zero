using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ClipperZero.Core;

/// <summary>One row of the panel: either a clip or a snippet.</summary>
public sealed record PanelItem
{
    public PanelItem(Clip clip) => Clip = clip;
    public PanelItem(Snippet snippet) => Snippet = snippet;

    public Clip? Clip { get; }
    public Snippet? Snippet { get; }
    public Guid Id => Clip?.Id ?? Snippet!.Id;
    public bool IsSecure => Clip?.IsSecure ?? Snippet!.IsSecure;
}

public enum PanelSegment
{
    Clips,
    Snippets,
}

/// <summary>State and commands of the floating panel. It knows nothing about WPF, so it can be tested anywhere.</summary>
public sealed class PanelViewModel(ClipStore store, SecureItems secureItems) : INotifyPropertyChanged
{
    private const int PageSize = 50;

    private string _searchText = "";
    private PanelSegment _segment;
    private int _selectedIndex;
    private bool _isExpanded;
    private bool _isAddingSnippet;
    private string _newSnippetName = "";
    private string _newSnippetValue = "";
    private int _displayLimit = PageSize;
    private int _clipCount;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<PanelItem> Items { get; private set; } = [];

    public bool IsSearching => SearchText.Length > 0;

    public PanelItem? SelectedItem => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value)) StartOver();
        }
    }

    public PanelSegment Segment
    {
        get => _segment;
        set
        {
            if (Set(ref _segment, value)) StartOver();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => Set(ref _selectedIndex, Math.Clamp(value, 0, Math.Max(0, Items.Count - 1)));
    }

    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public bool IsAddingSnippet { get => _isAddingSnippet; private set => Set(ref _isAddingSnippet, value); }
    public string NewSnippetName { get => _newSnippetName; set => Set(ref _newSnippetName, value); }
    public string NewSnippetValue { get => _newSnippetValue; set => Set(ref _newSnippetValue, value); }

    /// <summary>True when Ctrl+N makes sense, which is also when the footer offers it instead of pinning.</summary>
    public bool CanAddSnippet => Segment == PanelSegment.Snippets && !IsSearching;

    public string FooterText
    {
        get
        {
            if (IsSearching) return Items.Count == 1 ? "1 result" : $"{Items.Count} results";
            if (Segment == PanelSegment.Snippets) return Items.Count == 1 ? "1 snippet" : $"{Items.Count} snippets";
            if (Items.Count < _clipCount) return $"{Items.Count} of {_clipCount} clips";
            return _clipCount == 1 ? "1 clip" : $"{_clipCount} clips";
        }
    }

    /// <summary>Back to the state of a freshly opened panel.</summary>
    public void Reset()
    {
        _searchText = "";
        _segment = PanelSegment.Clips;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(Segment));
        CancelAddSnippet();
        StartOver();
    }

    /// <summary>Reads the list again. The selection stays on the same item if it is still there.</summary>
    public void Refresh()
    {
        var selected = SelectedItem?.Id;
        LoadItems();
        var index = Items.ToList().FindIndex(item => item.Id == selected);
        if (index < 0)
        {
            IsExpanded = false;
            index = Math.Clamp(SelectedIndex, 0, Math.Max(0, Items.Count - 1));
        }
        _selectedIndex = index;
        OnPropertyChanged(nameof(SelectedIndex));
    }

    public void MoveSelection(int offset)
    {
        if (Items.Count == 0) return;
        if (SelectedIndex + offset >= Items.Count - 5) LoadMore();
        SelectedIndex += offset;
    }

    /// <summary>Shows the next page of clips, if there is one.</summary>
    public void LoadMore()
    {
        if (IsSearching || Segment != PanelSegment.Clips || Items.Count >= _clipCount) return;
        _displayLimit += PageSize;
        Refresh();
    }

    public void TogglePin()
    {
        if (SelectedItem?.Clip is { } clip) store.SetPinned(clip.Id, !clip.IsPinned);
    }

    public void DeleteSelected()
    {
        if (SelectedItem is not { } item) return;
        if (item.Clip is not null) store.DeleteClip(item.Id);
        else store.DeleteSnippet(item.Id);
    }

    public Task ToggleSecureAsync() => SelectedItem is { } item ? secureItems.ToggleSecureAsync(item) : Task.CompletedTask;

    /// <summary>Moves an item that was just pasted or copied to the top of its list.</summary>
    public void MarkUsed(PanelItem item)
    {
        if (item.Clip is not null) store.TouchClip(item.Id);
        else store.PromoteSnippet(item.Id);
    }

    public void BeginAddSnippet()
    {
        if (CanAddSnippet) IsAddingSnippet = true;
    }

    public void CancelAddSnippet()
    {
        IsAddingSnippet = false;
        NewSnippetName = "";
        NewSnippetValue = "";
    }

    /// <summary>Returns false, and keeps the form open, while a field is empty.</summary>
    public bool SaveNewSnippet()
    {
        var name = NewSnippetName.Trim();
        var value = NewSnippetValue.Trim();
        if (name.Length == 0 || value.Length == 0) return false;
        store.AddSnippet(name, value);
        CancelAddSnippet();
        return true;
    }

    private void StartOver()
    {
        _displayLimit = PageSize;
        IsExpanded = false;
        if (!CanAddSnippet) CancelAddSnippet();
        LoadItems();
        _selectedIndex = 0;
        OnPropertyChanged(nameof(SelectedIndex));
    }

    private void LoadItems()
    {
        if (IsSearching)
        {
            Items =
            [
                .. store.GetSnippets(SearchText).Select(snippet => new PanelItem(snippet)),
                .. store.GetClips(SearchText).Select(clip => new PanelItem(clip)),
            ];
        }
        else if (Segment == PanelSegment.Snippets)
        {
            Items = [.. store.GetSnippets().Select(snippet => new PanelItem(snippet))];
        }
        else
        {
            _clipCount = store.CountClips();
            Items = [.. store.GetClips(limit: _displayLimit).Select(clip => new PanelItem(clip))];
        }

        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(FooterText));
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(CanAddSnippet));
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
