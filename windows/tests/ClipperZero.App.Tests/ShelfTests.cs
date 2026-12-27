using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Forms;
using ClipperZero.App.Interop;
using ClipperZero.Core;
using DataFormats = System.Windows.Forms.DataFormats;
using DataObject = System.Windows.Forms.DataObject;

namespace ClipperZero.App.Tests;

/// <summary>Drags with the real pointer. In the same class as the other tests, because there can only be one app at a time.</summary>
public sealed partial class AppTests
{
    private static readonly int ScreenMiddle = Screen.PrimaryScreen!.Bounds.Width / 2;
    private static readonly Point OnTheShelf = new(ScreenMiddle, 60);
    private static readonly string SomeFile = Environment.ProcessPath!;

    private ShelfPhase Phase => _app.OnApp(() => _app.App.Shelf!.Window.Phase);
    private IReadOnlyList<ShelfItem> ShelfItems => _app.OnApp(() => _app.App.ShelfItems.Items.ToList());

    [Fact]
    public void A_file_can_be_dropped_on_the_shelf_and_dragged_out_again()
    {
        DropOnShelf(Files(SomeFile), check: () =>
        {
            AppFixture.MoveMouse(new Point(ScreenMiddle - 100, 200), 200);
            AppFixture.Eventually(() => Phase == ShelfPhase.Swollen, "The tab did not come out.");
            Thread.Sleep(300);
            AppFixture.Screenshot("shelf-tab-reaches");
        });
        Assert.Equal(SomeFile, Assert.Single(ShelfItems).Target);
        Thread.Sleep(600);
        AppFixture.Screenshot("shelf-open");

        CloseShelf();
        AppFixture.Screenshot("shelf-count");
        OpenShelfByHovering();
        DragFirstTileTo(_app.Pad.Middle);
        AppFixture.Eventually(() => _app.Pad.Received is not null, "The file did not arrive.");
        Assert.Equal([SomeFile], _app.Pad.Received!.Files!);
        AppFixture.Eventually(() => ShelfItems.Count == 0, "The item stayed on the shelf.");
        AppFixture.Eventually(() => !_app.OnApp(() => _app.App.Shelf!.Window.IsVisible), "The empty shelf stayed on the screen.");
        Assert.True(File.Exists(SomeFile));
    }

    [Fact]
    public void Files_dropped_together_stay_together()
    {
        var files = Directory.GetFiles(Path.GetDirectoryName(SomeFile)!).Take(4).ToArray();
        DropOnShelf(Files(files));
        Thread.Sleep(600);
        AppFixture.Screenshot("shelf-group");
        Assert.Single(_app.OnApp(() => _app.App.ShelfItems.Groups));

        AppFixture.MoveMouse(FirstTile);
        AppFixture.PressMouse();
        AppFixture.ReleaseMouse();
        Thread.Sleep(500);
        AppFixture.Screenshot("shelf-group-expanded");
        Assert.Equal(4, _app.OnApp(() => Tiles().Count()));
        _app.OnApp(() => _app.App.Shelf!.Window.ShowItems()); // rebuilding keeps it expanded
        Assert.Equal(4, _app.OnApp(() => Tiles().Count()));
    }

    [Fact]
    public void An_item_can_be_dropped_back_on_the_shelf()
    {
        DropOnShelf(Files(SomeFile));
        Thread.Sleep(500);
        AppFixture.MoveMouse(FirstTile);
        AppFixture.PressMouse();
        AppFixture.MoveMouse(new Point(ScreenMiddle, 400));
        AppFixture.Eventually(() => Phase == ShelfPhase.Swollen, "The shelf did not close behind the drag.");
        AppFixture.MoveMouse(OnTheShelf);
        AppFixture.Eventually(() => Phase == ShelfPhase.Open, "The shelf did not open for its own item.");
        AppFixture.ReleaseMouse();
        Thread.Sleep(300);
        Assert.Single(ShelfItems);
        CloseShelf();
    }

    [Fact]
    public void Links_are_kept_with_the_title_of_their_page()
    {
        const string Address = "https://example.com/page?q=1";
        var descriptor = new byte[4 + 592];
        descriptor[0] = 1;
        Encoding.Unicode.GetBytes("An example page.url").CopyTo(descriptor, 4 + 72);
        var link = new DataObject();
        link.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes(Address + "\0")));
        link.SetData("FileGroupDescriptorW", new MemoryStream(descriptor));
        DropOnShelf(link);

        var item = Assert.Single(ShelfItems);
        Assert.Equal(("An example page", Address, true), (item.Name, item.Target, item.IsLink));
        Thread.Sleep(500);
        AppFixture.Screenshot("shelf-link");
        DragFirstTileTo(_app.Pad.Middle);
        AppFixture.Eventually(() => _app.Pad.Received is not null, "The link did not arrive.");
        Assert.Equal(Address, _app.Pad.Received!.Text);
        Assert.Contains("UniformResourceLocatorW", _app.Pad.Received.Formats);
    }

    [Fact]
    public void A_drag_that_the_shelf_cannot_keep_is_let_through()
    {
        StartDrag(new DataObject(DataFormats.UnicodeText, "only text"));
        AppFixture.MoveMouse(OnTheShelf);
        Thread.Sleep(400);
        Assert.Equal(ShelfPhase.Closed, Phase);
        AppFixture.ReleaseMouse();
        Thread.Sleep(200);
        Assert.Empty(ShelfItems);
    }

    [Fact]
    public void Moving_a_window_or_a_drag_that_ends_elsewhere_leaves_nothing_behind()
    {
        var title = _app.OnOther(() => new Point(_app.Pad.Left + 100, _app.Pad.Top + 12));
        AppFixture.MoveMouse(title);
        AppFixture.PressMouse();
        AppFixture.MoveMouse(new Point(title.X + 60, title.Y - 60));
        Assert.Equal(ShelfPhase.Closed, Phase);
        AppFixture.MoveMouse(title);
        AppFixture.ReleaseMouse();
        Thread.Sleep(200);

        StartDrag(Files(SomeFile));
        AppFixture.Eventually(() => Phase == ShelfPhase.Swollen, "The tab did not come out.");
        AppFixture.MoveMouse(_app.Pad.Middle);
        AppFixture.ReleaseMouse();
        AppFixture.Eventually(() => !_app.OnApp(() => _app.App.Shelf!.Window.IsVisible), "The tab stayed on the screen.");
    }

    [Fact]
    public void Files_go_from_and_to_Explorer()
    {
        // Not in the temporary folder, because the shelf copies files from there.
        var root = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "clipper-zero-test-" + Guid.NewGuid().ToString("N")[..6]));
        var from = root.CreateSubdirectory("from-folder").FullName;
        var to = root.CreateSubdirectory("to-folder").FullName;
        var file = Path.Combine(from, "picture.png");
        using (var picture = new Bitmap(320, 200))
        {
            using (var graphics = Graphics.FromImage(picture)) graphics.Clear(Color.Coral);
            picture.Save(file);
        }
        try
        {
            var explorer = OpenExplorer(from);
            var item = explorer.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.NameProperty, "picture")))
                ?? explorer.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            var bounds = item.Current.BoundingRectangle;
            AppFixture.MoveMouse(new Point((int)bounds.X + 30, (int)(bounds.Y + bounds.Height / 2)));
            AppFixture.PressMouse();
            Thread.Sleep(100);
            AppFixture.MoveMouse(new Point(ScreenMiddle + 60, 150), 400);
            AppFixture.Eventually(() => Phase == ShelfPhase.Swollen, "The tab did not come out for a drag in Explorer.");
            Thread.Sleep(300);
            AppFixture.Screenshot("shelf-explorer-near");
            AppFixture.MoveMouse(OnTheShelf);
            AppFixture.Eventually(() => Phase == ShelfPhase.Open, "The shelf did not open for a drag from Explorer.");
            Thread.Sleep(500);
            AppFixture.Screenshot("shelf-explorer-over");
            AppFixture.ReleaseMouse();
            AppFixture.Eventually(() => ShelfItems.Count == 1, "The file was not kept.");
            Assert.True(File.Exists(file));
            CloseShelf();
            CloseExplorer(explorer);

            explorer = OpenExplorer(to);
            OpenShelfByHovering();
            Thread.Sleep(800);
            AppFixture.Screenshot("shelf-preview");
            var window = explorer.Current.BoundingRectangle;
            DragFirstTileTo(new Point((int)(window.X + window.Width * 0.6), (int)(window.Y + window.Height * 0.7)));
            AppFixture.Eventually(() => File.Exists(Path.Combine(to, "picture.png")), "The file did not arrive in Explorer.");
            AppFixture.Eventually(() => ShelfItems.Count == 0, "The item stayed on the shelf.");
            // On the same disk Explorer moves files, as it does when they are dragged from another Explorer window.
            AppFixture.Eventually(() => !File.Exists(file), "The original was copied, not moved.");
            CloseExplorer(explorer);
        }
        finally
        {
            Thread.Sleep(500);
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Turning_the_shelf_off_keeps_its_items()
    {
        DropOnShelf(Files(SomeFile));
        _app.OnApp(() => _app.App.EnableShelf(false));
        Assert.Null(_app.OnApp(() => _app.App.Shelf));
        Assert.Single(ShelfItems);
        _app.OnApp(() => _app.App.EnableShelf(true));
        Assert.True(_app.OnApp(() => _app.App.Shelf!.Window.IsVisible));
        CloseShelf();
    }

    // ---- Steps ----

    private static DataObject Files(params string[] paths)
    {
        var data = new DataObject();
        data.SetFileDropList([.. paths]);
        return data;
    }

    private void StartDrag(DataObject data)
    {
        _app.OnOther(() =>
        {
            _app.Pad.Offer = data;
            _app.Pad.Received = null;
            _app.Pad.Show();
        });
        AppFixture.MoveMouse(_app.Pad.Middle, 100);
        AppFixture.PressMouse();
        Thread.Sleep(100);
        AppFixture.MoveMouse(new Point(_app.Pad.Middle.X + 30, _app.Pad.Middle.Y - 40), 100);
    }

    private void DropOnShelf(DataObject data, Action? check = null)
    {
        StartDrag(data);
        check?.Invoke();
        AppFixture.MoveMouse(OnTheShelf);
        AppFixture.Eventually(() => Phase == ShelfPhase.Open, "The shelf did not open.");
        AppFixture.ReleaseMouse();
        AppFixture.Eventually(() => ShelfItems.Count > 0, "Nothing was kept.");
        _app.OnOther(() => _app.Pad.Offer = null);
    }

    private void CloseShelf()
    {
        AppFixture.MoveMouse(new Point(ScreenMiddle + 200, 500));
        AppFixture.Eventually(() => Phase == ShelfPhase.Closed, "The shelf did not close.");
        Thread.Sleep(500);
    }

    private void OpenShelfByHovering()
    {
        AppFixture.MoveMouse(new Point(ScreenMiddle, 5));
        AppFixture.Eventually(() => Phase == ShelfPhase.Open, "Resting on the count did not open the shelf.");
        Thread.Sleep(500);
    }

    private IEnumerable<Views.ShelfTile> Tiles() => Descendants(_app.App.Shelf!.Window).OfType<Views.ShelfTile>();

    private Point FirstTile => _app.OnApp(() =>
    {
        var tile = Tiles().First();
        var middle = tile.PointToScreen(new System.Windows.Point(tile.ActualWidth / 2, tile.ActualHeight / 2));
        return new Point((int)middle.X, (int)middle.Y);
    });

    private void DragFirstTileTo(Point target)
    {
        AppFixture.MoveMouse(FirstTile);
        AppFixture.PressMouse();
        AppFixture.MoveMouse(target, 500);
        Thread.Sleep(200);
        AppFixture.ReleaseMouse();
    }

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject parent)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static AutomationElement OpenExplorer(string folder)
    {
        Process.Start("explorer.exe", folder);
        AutomationElement? window = null;
        var name = Path.GetFileName(folder);
        AppFixture.Eventually(() =>
        {
            window = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "CabinetWClass"))
                .Cast<AutomationElement>().FirstOrDefault(candidate => candidate.Current.Name.Contains(name));
            return window is not null;
        }, "Explorer did not open.");
        var hwnd = window!.Current.NativeWindowHandle;
        NativeMethods.SetWindowPos(hwnd, 0, 300, 220, 700, 480, 0x4);
        NativeMethods.SetForegroundWindow(hwnd);
        Thread.Sleep(1500);
        return window;
    }

    private static void CloseExplorer(AutomationElement window)
    {
        const uint WM_CLOSE = 0x10;
        var hwnd = window.Current.NativeWindowHandle;
        PostMessage(hwnd, WM_CLOSE, 0, 0);
        AppFixture.Eventually(() => !IsWindow(hwnd), "Explorer did not close.");
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint hwnd);
}
