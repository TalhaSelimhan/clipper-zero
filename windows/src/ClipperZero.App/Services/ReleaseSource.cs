using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace ClipperZero.App.Services;

/// <summary>
/// Finds updates in a list on GitHub Pages, next to the appcast of the macOS app, and downloads them from the GitHub release.
/// Velopack's own GitHub source only looks at the newest releases, where macOS releases could push the Windows ones out.
/// </summary>
internal sealed class ReleaseSource(IFileDownloader downloader) : IUpdateSource
{
    private const string Feed = "https://talhaselimhan.github.io/clipper-zero/windows";
    private const string Downloads = "https://github.com/TalhaSelimhan/clipper-zero/releases/download";

    public async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) =>
        VelopackAssetFeed.FromJson(await downloader.DownloadString($"{Feed}/releases.{channel}.json"));

    public Task DownloadReleaseEntry(
        IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
        downloader.DownloadFile(
            $"{Downloads}/windows-v{releaseEntry.Version}/{releaseEntry.FileName}", localFile, progress, cancelToken: cancelToken);
}
