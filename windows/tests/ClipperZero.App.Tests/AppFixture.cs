using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using ClipperZero.App.Interop;
using ClipperZero.Core;
using Application = System.Windows.Application;

namespace ClipperZero.App.Tests;

/// <summary>
/// Runs the real app next to a second window that stands in for "some other app". Both share the real clipboard,
/// and the tests press real keys, so these tests need a signed-in Windows desktop that nobody else is using.
/// </summary>
public sealed class AppFixture : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-zero-app").FullName;
    private readonly Thread _appThread;
    private readonly Thread _otherThread;
    private Form _otherWindow = null!;
    private TextBox _otherText = null!;

    public AppFixture()
    {
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run(); // like Program.Main, which does not run here
        Environment.SetEnvironmentVariable("CLIPPERZERO_DATA_DIR", _folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "HasCompletedOnboarding": true }""");

        var started = new ManualResetEventSlim();
        _otherThread = StartThread(() =>
        {
            _otherText = new TextBox { Dock = DockStyle.Fill, Multiline = true };
            _otherWindow = new Form { Text = "Some other app", Width = 700, Height = 500, StartPosition = FormStartPosition.CenterScreen };
            _otherWindow.Controls.Add(_otherText);
            _otherWindow.Shown += (_, _) => started.Set();
            System.Windows.Forms.Application.Run(_otherWindow);
        });
        Assert.True(started.Wait(10_000), "The other window did not open.");

        started.Reset();
        Exception? startError = null;
        _appThread = StartThread(() =>
        {
            try
            {
                App = new App();
                App.InitializeComponent();
                App.Startup += (_, _) => App.Dispatcher.BeginInvoke(started.Set);
                App.Run();
            }
            catch (Exception error)
            {
                startError = error;
                started.Set();
            }
        });
        Assert.True(started.Wait(30_000), "The app did not start.");
        Assert.Null(startError);
        Assert.Equal("Clipper Zero", OnApp(() => App.Windows.OfType<Views.PanelWindow>().Single().Title));
    }

    internal App App { get; private set; } = null!;
    internal ClipStore Store => App.Store;
    public string DatabasePath => Path.Combine(_folder, "clips.db");

    internal Views.PanelWindow Panel => OnApp(() => App.Windows.OfType<Views.PanelWindow>().Single());
    public bool IsPanelOpen => OnApp(() => Panel.IsVisible);

    public T OnApp<T>(Func<T> action) => App.Dispatcher.Invoke(action);
    public void OnApp(Action action) => App.Dispatcher.Invoke(action);
    public T OnOther<T>(Func<T> action) => _otherWindow.Invoke(action);
    public void OnOther(Action action) => _otherWindow.Invoke(action);

    public string OtherText => OnOther(() => _otherText.Text);

    /// <summary>Empty history, closed windows, and the other app in front.</summary>
    public void Reset()
    {
        OnApp(() =>
        {
            Panel.HidePanel();
            foreach (var clip in Store.GetClips()) Store.DeleteClip(clip.Id);
            foreach (var snippet in Store.GetSnippets()) Store.DeleteSnippet(snippet.Id);
            foreach (var app in Store.GetExcludedApps()) Store.RemoveExcludedApp(app.AppId);
        });
        OnOther(() => _otherText.Clear());
        FocusOther();
        // The app ignores the same content for a second, and a test may start with what the last one ended with.
        Thread.Sleep(1100);
    }

    public void FocusOther()
    {
        OnOther(() =>
        {
            _otherWindow.WindowState = FormWindowState.Normal;
            _otherWindow.Activate();
            NativeMethods.SetForegroundWindow(_otherWindow.Handle);
            _otherText.Focus();
        });
        Eventually(() => NativeMethods.GetForegroundWindow() == OnOther(() => _otherWindow.Handle), "The other window did not come to the front.");
    }

    /// <summary>Copies in the other app and waits until the clip is in the history.</summary>
    public void Copy(DataObject data)
    {
        var before = Store.CountClips();
        OnOther(() => Clipboard.SetDataObject(data, copy: true, retryTimes: 10, retryDelay: 50));
        Eventually(() => Store.CountClips() == before + 1, "The copy was not recorded.");
    }

    public void Copy(string text) => Copy(new DataObject(DataFormats.UnicodeText, text));

    public void OpenPanel()
    {
        Press(Keys.ControlKey, Keys.ShiftKey, Keys.V);
        Eventually(() => IsPanelOpen && OnApp(() => Panel.IsActive), "The shortcut did not open the panel.");
        Thread.Sleep(200);
    }

    /// <summary>Presses the keys together, like a shortcut.</summary>
    public void Press(params Keys[] keys)
    {
        var inputs = keys.Select(key => Input(key, up: false)).Concat(keys.Reverse().Select(key => Input(key, up: true))).ToArray();
        Assert.Equal((uint)inputs.Length, NativeMethods.SendInput((uint)inputs.Length, inputs, Unsafe.SizeOf<NativeMethods.INPUT>()));
        Thread.Sleep(80);
    }

    public void Type(string letters)
    {
        foreach (var letter in letters) Press((Keys)char.ToUpperInvariant(letter));
    }

    public static void Eventually(Func<bool> condition, string failure)
    {
        for (var waited = 0; waited < 5000; waited += 50)
        {
            if (condition()) return;
            Thread.Sleep(50);
        }
        Screenshot("failure-" + Guid.NewGuid().ToString("N")[..6]);
        Assert.Fail(failure);
    }

    /// <summary>Saves the screen to the folder in CLIPPERZERO_SCREENSHOTS, if that is set.</summary>
    public static void Screenshot(string name)
    {
        if (Environment.GetEnvironmentVariable("CLIPPERZERO_SCREENSHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var screen = Screen.PrimaryScreen!.Bounds;
        using var bitmap = new Bitmap(screen.Width, screen.Height);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
        bitmap.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
    }

    public void Dispose()
    {
        OnApp(App.Shutdown);
        _appThread.Join(5000);
        OnOther(_otherWindow.Close);
        _otherThread.Join(5000);
        Directory.Delete(_folder, recursive: true);
    }

    private static NativeMethods.INPUT Input(Keys key, bool up) => new()
    {
        Type = 1,
        Union = new NativeMethods.INPUTUNION
        {
            Keyboard = new NativeMethods.KEYBDINPUT { VirtualKey = (ushort)key, Flags = (up ? 2u : 0) | (IsExtended(key) ? 1u : 0) },
        },
    };

    private static bool IsExtended(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Delete;

    private static Thread StartThread(Action action)
    {
        var thread = new Thread(() => action()) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }
}
