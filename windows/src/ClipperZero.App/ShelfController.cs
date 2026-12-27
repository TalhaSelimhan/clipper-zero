using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using ClipperZero.App.Interop;
using ClipperZero.App.Views;
using ClipperZero.Core;
using Microsoft.Win32;

namespace ClipperZero.App;

/// <summary>
/// Runs the shelf: a tab comes out of the top edge of the screen when a drag starts anywhere, stretches towards it as
/// it approaches, opens when it comes near, keeps what is dropped, and opens again when the pointer rests on it.
/// </summary>
internal sealed class ShelfController : IDisposable
{
    /// <summary>
    /// How long the pointer has to rest on the tab before the shelf opens. Longer than on the Mac, because there are
    /// often browser tabs and window titles in this place.
    /// </summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(250);
    /// <summary>How long the pointer can be off the open shelf before it closes.</summary>
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(400);

    private readonly ShelfStore _store;
    private readonly Func<bool> _isPanelOpen;
    private readonly DragMonitor _drags = new();
    private readonly ShelfWindow _window;
    private readonly nint _hwnd;
    private readonly ShelfDropTarget _dropTarget;
    private readonly DispatcherTimer _hover;
    private readonly DispatcherTimer _pointerWatch;
    private readonly DispatcherTimer _fullScreenWatch;
    private DragSpeed _dragSpeed = new();
    private DateTime? _pointerLeftAt;
    private nint _monitor;
    private bool _isOwnDrag;
    private bool _cameBack;

    /// <param name="isPanelOpen">The shelf stays out of the way of the clipboard panel, which opens in the same place.</param>
    public ShelfController(ShelfStore store, Func<bool> isPanelOpen)
    {
        _store = store;
        _isPanelOpen = isPanelOpen;
        _window = new ShelfWindow(store);
        _hwnd = WindowPlacement.HandleOf(_window);
        WindowPlacement.MakeToolWindow(_window);
        WindowPlacement.NeverActivate(_window);
        _monitor = WindowPlacement.MonitorUnderCursor();

        _dropTarget = new ShelfDropTarget(_hwnd, () => _isOwnDrag);
        _dropTarget.Entered += OnDragEntered;
        _dropTarget.Left += OnDragLeft;
        _dropTarget.Dropped += OnDropped;
        OleDrag.RevokeDragDrop(_hwnd); // WPF registers its own for every window, and revokes this one when it closes
        OleDrag.RegisterDragDrop(_hwnd, _dropTarget);

        _drags.Started += OnDragStarted;
        _drags.Moved += OnDragMoved;
        _drags.Ended += OnDragEnded;

        _hover = new DispatcherTimer { Interval = HoverDelay };
        _hover.Tick += (_, _) => OpenIfPointerRests();
        _pointerWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _pointerWatch.Tick += (_, _) => CloseIfPointerLeft();
        _fullScreenWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fullScreenWatch.Tick += (_, _) => MakeWayForFullScreen();

        _window.MouseEnter += OnMouseEnter;
        _window.DragRequested += DragOut;
        _store.Changed += OnStoreChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        if (HoldsItems) GoTo(ShelfPhase.Closed);
    }

    internal ShelfWindow Window => _window;

    private bool HoldsItems => _store.Items.Count > 0;

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _store.Changed -= OnStoreChanged;
        _drags.Dispose();
        _hover.Stop();
        _pointerWatch.Stop();
        _fullScreenWatch.Stop();
        _window.Close();
    }

    /// <summary>Called when the clipboard panel opens.</summary>
    public void Withdraw()
    {
        if (_window.Phase != ShelfPhase.Closed) GoTo(ShelfPhase.Closed);
    }

    private void GoTo(ShelfPhase phase)
    {
        if (phase != ShelfPhase.Open)
        {
            _pointerWatch.Stop();
            _window.SetTargeted(false);
        }
        if (!_window.IsVisible && (phase != ShelfPhase.Closed || HoldsItems)) ShowWindow();
        _window.GoTo(phase);
        _fullScreenWatch.IsEnabled = phase == ShelfPhase.Closed && HoldsItems;
    }

    private void ShowWindow()
    {
        WindowPlacement.PlaceAtTopEdge(_window, _monitor);
        _window.Show();
        WindowPlacement.PlaceAtTopEdge(_window, _monitor); // again, because the size changes with the DPI of the new screen
        _window.UpdateLayout();
    }

    // ---- Drags ----

    private void OnDragStarted()
    {
        if (_isPanelOpen()) return;
        _dragSpeed = new DragSpeed();
        _hover.Stop();
        // An open shelf now follows the drag instead of the pointer.
        _pointerWatch.Stop();
        if (_window.Phase == ShelfPhase.Closed) ComeOut();
    }

    private void ComeOut()
    {
        var monitor = WindowPlacement.MonitorUnderCursor();
        if (WindowPlacement.IsFullScreenAppOn(monitor)) return;
        if (monitor != _monitor)
        {
            _monitor = monitor;
            if (_window.IsVisible) ShowWindow();
        }
        GoTo(ShelfPhase.Swollen);
    }

    private void OnDragMoved()
    {
        if (_window.Phase != ShelfPhase.Swollen) return;
        if (_isPanelOpen())
        {
            _window.PullTowards(null);
            return;
        }
        if (WindowPlacement.MonitorUnderCursor() != _monitor)
        {
            ComeOut();
            return;
        }

        var pointer = WindowPlacement.PointerFromTopEdge(_monitor);
        var (sway, ripple) = _dragSpeed.Update(pointer.X, FrameLoop.Now);
        var pull = ShelfGeometry.PullTowards(pointer);
        _window.PullTowards(pull);
        // More the closer the drag is.
        var closeness = Math.Sqrt(pull?.Strength ?? 0);
        _window.Wobble(sway * closeness, ripple * closeness);
    }

    private void OnDragEnded()
    {
        if (_window.Phase == ShelfPhase.Swollen) GoTo(ShelfPhase.Closed);
        else if (_window.Phase == ShelfPhase.Open) WatchPointer();
    }

    private void OnDragEntered(bool canKeep)
    {
        if (!canKeep)
        {
            // Something like text. The tab goes away and lets the drag through to what is behind it.
            GoTo(ShelfPhase.Closed);
            return;
        }
        _pointerWatch.Stop();
        _window.SetTargeted(true);
        if (_window.Phase == ShelfPhase.Open) return;
        if (!_isOwnDrag) _window.RefreshItems();
        GoTo(ShelfPhase.Open);
    }

    private void OnDragLeft()
    {
        if (_window.Phase == ShelfPhase.Open) GoTo(_drags.IsDragging ? ShelfPhase.Swollen : ShelfPhase.Closed);
    }

    private void OnDropped(IReadOnlyList<ShelfDrop> drops)
    {
        _cameBack = _isOwnDrag;
        _window.SetTargeted(false);
        if (drops.Count > 0) _store.Add(drops);
        // The pointer is still over the shelf, so it stays open until the pointer leaves.
        WatchPointer();
    }

    private void DragOut(IReadOnlyList<ShelfItem> items)
    {
        var present = items.Where(item => !item.IsMissing).ToList();
        if (present.Count == 0) return;

        _isOwnDrag = true;
        _cameBack = false;
        try
        {
            var isAccepted = ShelfDragSource.Drag(_hwnd, present);
            if (isAccepted && !_cameBack) _store.HandOver([.. present.Select(item => item.Id)]);
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"The items could not be dragged: {error.Message}");
        }
        finally
        {
            _isOwnDrag = false;
        }
        if (_window.Phase == ShelfPhase.Open) WatchPointer();
    }

    // ---- Pointer ----

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        if (CanOpenOnHover) _hover.Start();
    }

    private bool CanOpenOnHover =>
        _window.Phase == ShelfPhase.Closed && HoldsItems && !DragMonitor.IsAnyButtonDown && !_isPanelOpen();

    // The pointer can sit exactly on the rim, and the count tab is small.
    private bool IsPointerOverShelf => ShelfGeometry.Contains(_window.Phase, HoldsItems, WindowPlacement.PointerFromTopEdge(_monitor), margin: 4);

    private void OpenIfPointerRests()
    {
        _hover.Stop();
        if (!CanOpenOnHover || !IsPointerOverShelf) return;
        _window.RefreshItems();
        GoTo(ShelfPhase.Open);
        WatchPointer();
    }

    private void WatchPointer()
    {
        _pointerLeftAt = null;
        _pointerWatch.Start();
    }

    private void CloseIfPointerLeft()
    {
        if (IsPointerOverShelf) _pointerLeftAt = null;
        else if (_pointerLeftAt is not { } leftAt) _pointerLeftAt = DateTime.UtcNow;
        else if (DateTime.UtcNow - leftAt >= CloseDelay) GoTo(ShelfPhase.Closed);
    }

    // ---- Surroundings ----

    private void OnStoreChanged()
    {
        _window.ShowItems();
        GoTo(_window.Phase); // the count may need room now, or none any more
    }

    /// <summary>Only runs while the count tab is showing.</summary>
    private void MakeWayForFullScreen()
    {
        var hide = WindowPlacement.IsFullScreenAppOn(_monitor);
        if (hide && _window.IsVisible) _window.Hide();
        else if (!hide && !_window.IsVisible) ShowWindow();
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => _window.Dispatcher.BeginInvoke(() =>
    {
        _monitor = WindowPlacement.MonitorOf(_hwnd);
        if (_window.IsVisible) ShowWindow();
    });
}
