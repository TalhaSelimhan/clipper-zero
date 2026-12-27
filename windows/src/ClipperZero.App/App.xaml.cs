using System.Diagnostics;
using System.Media;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ClipperZero.App.Interop;
using ClipperZero.App.Services;
using ClipperZero.App.Views;
using ClipperZero.Core;

namespace ClipperZero.App;

public partial class App : Application
{
    /// <summary>Set this to keep the data somewhere else, for example in tests.</summary>
    private const string DataFolderVariable = "CLIPPERZERO_DATA_DIR";

    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showSignalWait;
    private MessageWindow _messages = null!;
    private CaptureService _capture = null!;
    private DispatcherTimer _captureDelay = null!;
    private DispatcherTimer _cleanup = null!;
    private DispatcherTimer _updateCheck = null!;
    private IReadOnlyList<SourceApp> _copySources = [];
    private SoundPlayer? _pop;
    private TrayIcon? _tray;
    private PanelViewModel _panelModel = null!;
    private PanelWindow _panel = null!;
    private ShelfController? _shelf;
    private TrayFlyout _flyout = null!;
    private SettingsWindow? _settingsWindow;

    internal static new App Current => (App)Application.Current;

    internal AppSettings Settings { get; private set; } = null!;
    internal ClipStore Store { get; private set; } = null!;
    internal SecureItems SecureItems { get; private set; } = null!;
    internal PasteService Paste { get; private set; } = null!;
    internal UpdateService Updates { get; private set; } = null!;
    internal ShelfStore ShelfItems { get; private set; } = null!;
    internal ShelfController? Shelf => _shelf;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var folder = Environment.GetEnvironmentVariable(DataFolderVariable) is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clipper Zero");
        Directory.CreateDirectory(folder);
        if (!ClaimSingleInstance(folder))
        {
            Shutdown();
            return;
        }

        Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(folder, "log.txt")) { TraceOutputOptions = TraceOptions.DateTime });
        Trace.AutoFlush = true;
        DispatcherUnhandledException += (_, error) => Trace.TraceError($"Unhandled error: {error.Exception}");

        Updates = new UpdateService();
        if (Updates.InstallWaitingUpdate())
        {
            Shutdown();
            return;
        }

        Settings = AppSettings.Load(Path.Combine(folder, "settings.json"));
        Store = ClipStore.Open(Path.Combine(folder, "clips.db"));
        SecureItems = new SecureItems(
            Store,
            new SecretBox(Path.Combine(folder, "master.key"), new DpapiKeyProtector()),
            new CooldownAuthenticator(new WindowsHelloAuthenticator(ActiveWindowHandle)),
            Settings,
            ImageTools.MakeThumbnail);
        _capture = new CaptureService(Store, SecureItems, Settings, ImageTools.MakeThumbnail);
        _messages = new MessageWindow();
        Paste = new PasteService(SecureItems, _messages.Handle);
        ShelfItems = new ShelfStore(folder);
        _panelModel = new PanelViewModel(Store, SecureItems);
        _panel = new PanelWindow(_panelModel, Settings.OpenPanelFromTopEdge);
        _flyout = new TrayFlyout();

        if (Settings.HasCompletedOnboarding) StartServices();
        else ShowOnboarding();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shelf?.Dispose();
        _tray?.Dispose();
        _messages?.Dispose();
        Store?.Dispose();
        _showSignalWait?.Unregister(null);
        _showSignal?.Dispose();
        base.OnExit(e);
    }

    internal void TogglePanel()
    {
        if (_panel.IsOpen) _panel.HidePanel();
        else ShowPanel();
    }

    private void ShowPanel()
    {
        _shelf?.Withdraw();
        _panel.ShowPanel();
    }

    internal void ChoosePanel(bool opensFromTopEdge)
    {
        if (Settings.OpenPanelFromTopEdge == opensFromTopEdge) return;
        Settings.OpenPanelFromTopEdge = opensFromTopEdge;
        Settings.Save();
        _panel.Discard();
        _panel = new PanelWindow(_panelModel, opensFromTopEdge);
    }

    /// <summary>What is on the shelf stays there while it is off.</summary>
    internal void EnableShelf(bool isEnabled)
    {
        Settings.ShelfEnabled = isEnabled;
        Settings.Save();
        ApplyShelfSetting();
    }

    private void ApplyShelfSetting()
    {
        if (Settings.ShelfEnabled == _shelf is not null) return;
        _shelf?.Dispose();
        _shelf = Settings.ShelfEnabled ? new ShelfController(ShelfItems, () => _panel.IsOpen) : null;
    }

    internal void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    internal void RestartToUpdate()
    {
        Updates.InstallAfterExit();
        Shutdown();
    }

    /// <summary>Uses a new hotkey right away. The old one stays if another app has already taken the new one.</summary>
    internal bool ChangeHotkey(HotkeyGesture gesture)
    {
        if (!_messages.SetHotkey(gesture))
        {
            _messages.SetHotkey(HotkeyGesture.Parse(Settings.Hotkey));
            return false;
        }
        Settings.Hotkey = gesture.ToString();
        Settings.Save();
        return true;
    }

    /// <summary>Off while the user records a new hotkey, because the current one would not reach the settings window.</summary>
    internal void SuspendHotkey(bool suspend) => _messages.SetHotkey(suspend ? null : HotkeyGesture.Parse(Settings.Hotkey));

    private void ShowOnboarding()
    {
        var onboarding = new OnboardingWindow();
        onboarding.Closed += (_, _) =>
        {
            Settings.HasCompletedOnboarding = true;
            Settings.Save();
            StartServices();
        };
        onboarding.Show();
        onboarding.Activate();
    }

    private void StartServices()
    {
        _tray = new TrayIcon(() => _flyout.Toggle(), TogglePanel, OpenSettings, Shutdown);
        ApplyShelfSetting();

        // Office apps change the clipboard several times for one copy. Read it once things have settled.
        _captureDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _captureDelay.Tick += (_, _) => CaptureClipboard();
        _messages.ClipboardChanged += () =>
        {
            _copySources = SourceApps.Current(); // now, because the user may switch apps in the meantime
            _captureDelay.Stop();
            _captureDelay.Start();
        };
        if (!_messages.ListenToClipboard()) Trace.TraceError("Clipboard changes cannot be received.");

        Store.DeleteExpiredClips();
        _cleanup = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _cleanup.Tick += (_, _) => Store.DeleteExpiredClips();
        _cleanup.Start();

        Updates.Changed += () =>
        {
            if (Updates.Status == UpdateStatus.Ready) _tray.OfferUpdate(Updates.ReadyVersion!, RestartToUpdate);
        };
        _updateCheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) }; // not while Windows is still busy signing in
        _updateCheck.Tick += (_, _) =>
        {
            _updateCheck.Interval = TimeSpan.FromHours(12);
            if (Settings.CheckForUpdates) _ = Updates.CheckAsync();
        };
        _updateCheck.Start();

        _messages.HotkeyPressed += TogglePanel;
        var gesture = HotkeyGesture.Parse(Settings.Hotkey) ?? HotkeyGesture.Default;
        if (!_messages.SetHotkey(gesture))
        {
            _tray.Notify($"{gesture} is already in use", "Another app has this shortcut. You can choose a different one in Settings.");
        }
    }

    private void CaptureClipboard()
    {
        _captureDelay.Stop();
        if (_capture.IsExcluded(_copySources)) return;
        if (SystemClipboard.Read(_messages.Handle) is not { } raw) return;

        var result = _capture.Capture(raw, _copySources.FirstOrDefault());
        if (Settings.PlaySoundOnCopy && result is (CaptureResult.Added or CaptureResult.AddedSecure)) PlayPop();
    }

    private void PlayPop()
    {
        _pop ??= new SoundPlayer(GetResourceStream(new Uri("pack://application:,,,/ClipperZero;component/Assets/pop.wav")).Stream);
        _pop.Play();
    }

    private static nint ActiveWindowHandle() =>
        Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive) is { } window
            ? new WindowInteropHelper(window).Handle
            : 0;

    /// <summary>A second start does not run another copy. It opens the panel of the first one.</summary>
    private bool ClaimSingleInstance(string folder)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..16];
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\ClipperZero-{id}", out var isFirst);
        if (!isFirst)
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            _showSignal.Set();
            return false;
        }

        _showSignalWait = ThreadPool.RegisterWaitForSingleObject(
            _showSignal,
            (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (_tray is not null) ShowPanel();
            }),
            null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }
}
