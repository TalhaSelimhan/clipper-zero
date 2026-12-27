using System.Diagnostics;
using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace ClipperZero.App.Services;

internal enum UpdateStatus
{
    Idle,
    Checking,
    Downloading,
    UpToDate,
    Ready,
    Failed,
}

/// <summary>Looks for a new version, downloads it, and installs it when the app restarts. Use it on the UI thread.</summary>
internal sealed class UpdateService
{
    /// <summary>Set this to a folder with packages to update from there, for example in tests.</summary>
    private const string FeedVariable = "CLIPPERZERO_UPDATE_FEED";

    /// <summary>Tells the new version that it was started by an update, so that a failing one is not tried again and again.</summary>
    private const string UpdatedArgument = "--updated";

    private readonly UpdateManager _manager = Environment.GetEnvironmentVariable(FeedVariable) is { Length: > 0 } folder
        ? new UpdateManager(folder)
        : new UpdateManager(new ReleaseSource(new HttpClientFileDownloader()));

    private VelopackAsset? _ready;

    public event Action? Changed;

    /// <summary>False for a build that was not installed with the installer. There is nothing to replace then.</summary>
    public bool IsSupported => _manager.IsInstalled;

    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString() ?? Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    public UpdateStatus Status { get; private set; }

    /// <summary>The version that is downloaded and waits for a restart.</summary>
    public string? ReadyVersion => _ready?.Version.ToString();

    public async Task CheckAsync()
    {
        if (!IsSupported || Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Ready) return;
        try
        {
            SetStatus(UpdateStatus.Checking);
            if (await _manager.CheckForUpdatesAsync() is not { } update)
            {
                SetStatus(UpdateStatus.UpToDate);
                return;
            }

            SetStatus(UpdateStatus.Downloading);
            await _manager.DownloadUpdatesAsync(update);
            _ready = update.TargetFullRelease;
            Trace.TraceInformation($"Version {ReadyVersion} is ready to install.");
            SetStatus(UpdateStatus.Ready);
        }
        catch (Exception error)
        {
            // Being offline is the usual reason, but a server or a full disk can fail in many other ways.
            Trace.TraceWarning($"The update did not work: {error}");
            SetStatus(UpdateStatus.Failed);
        }
    }

    /// <summary>Installs the downloaded version as soon as this app has closed, and starts it. The caller closes the app.</summary>
    public void InstallAfterExit()
    {
        if (_ready is not null) _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: true, [UpdatedArgument]);
    }

    /// <summary>
    /// Installs a version that was downloaded earlier, if there is one. When this returns true, the caller has to close the app.
    /// </summary>
    public bool InstallWaitingUpdate()
    {
        if (!IsSupported || Environment.GetCommandLineArgs().Contains(UpdatedArgument)) return false;
        _ready = _manager.UpdatePendingRestart;
        if (_ready is null) return false;

        Trace.TraceInformation($"Installing version {ReadyVersion}.");
        InstallAfterExit();
        return true;
    }

    private void SetStatus(UpdateStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
