using ClipperZero.App.Services;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace ClipperZero.App.Tests;

public sealed class ReleaseSourceTests
{
    private const string Feed = """
        { "Assets": [ { "PackageId": "TSelim.ClipperZero", "Version": "0.2.0", "Type": "Full",
                        "FileName": "TSelim.ClipperZero-0.2.0-full.nupkg", "SHA1": "", "SHA256": "", "Size": 1 } ] }
        """;

    [Fact]
    public async Task The_list_comes_from_the_website_and_the_package_from_its_own_release()
    {
        var downloader = new FakeDownloader();
        var source = new ReleaseSource(downloader);
        var logger = new NullVelopackLogger();

        var feed = await source.GetReleaseFeed(logger, "TSelim.ClipperZero", "win");
        await source.DownloadReleaseEntry(logger, feed.Assets.Single(), "package", _ => { });

        Assert.Equal(
        [
            "https://talhaselimhan.github.io/clipper-zero/windows/releases.win.json",
            "https://github.com/TalhaSelimhan/clipper-zero/releases/download/windows-v0.2.0/TSelim.ClipperZero-0.2.0-full.nupkg",
        ], downloader.Urls);
    }

    private sealed class FakeDownloader : IFileDownloader
    {
        public List<string> Urls { get; } = [];

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout, CancellationToken cancelToken)
        {
            Urls.Add(url);
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout) => throw new NotSupportedException();

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout)
        {
            Urls.Add(url);
            return Task.FromResult(Feed);
        }
    }
}
