using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace IconGrid.Helpers.Updates;

/// <summary>One available update, resolved from a GitHub release.</summary>
public sealed record UpdateInfo(
    string Version,
    string TagName,
    string DisplayName,
    string Notes,
    string ZipUrl,
    string ZipSha256,
    string SetupUrl,
    string ReleasePageUrl,
    DateTime PublishedAtUtc);

/// <summary>
/// Checks GitHub Releases for a newer IconGrid build and downloads the portable ZIP.
///
/// Design notes:
/// * The ZIP is used for updates (it is the 1:1 publish output); <c>Setup.exe</c> stays the
///   first-install path because it configures the FPS/ETW access as well.
/// * Nothing is written unless an update actually exists: the small state file
///   (<c>%APPDATA%\IconGrid\update-state.json</c>) is rewritten at most once per day and only
///   holds the last check timestamp, the ETag and the version the user skipped.
/// * Only release assets hosted under this repository's download path are accepted, and the
///   package is verified against its SHA256 before it is unpacked.
/// </summary>
public sealed class UpdateService
{
    private const string ReleasesApiUrl = "https://api.github.com/repos/Maxithx/IconGrid/releases";
    private const string ReleaseDownloadPrefix = "https://github.com/Maxithx/IconGrid/releases/download/";
    private const int MaxPackageBytes = 512 * 1024 * 1024;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly string _statePath;
    private readonly string _updatesRoot;
    private UpdateState _state;

    public UpdateService(string? appDataDirectory = null)
    {
        var baseDirectory = appDataDirectory ??
                            Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                "IconGrid");
        Directory.CreateDirectory(baseDirectory);

        _statePath = Path.Combine(baseDirectory, "update-state.json");
        _updatesRoot = Path.Combine(baseDirectory, "updates");
        _state = LoadState(_statePath);
    }

    private static string? _feedOverride;

    /// <summary>
    /// Optional test feed: a local JSON file (or an http(s) URL) in GitHub-release shape. Read
    /// from the <c>ICONGRID_UPDATE_FEED</c> environment variable, or set at runtime from the
    /// Diagnostics section so the whole update flow can be tested without publishing a release.
    /// </summary>
    public static string? FeedOverride
    {
        get => _feedOverride ?? Environment.GetEnvironmentVariable("ICONGRID_UPDATE_FEED");
        set => _feedOverride = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public bool AutoCheckEnabled
    {
        get => _state.AutoCheckEnabled;
        set
        {
            if (_state.AutoCheckEnabled == value)
            {
                return;
            }

            _state.AutoCheckEnabled = value;
            SaveState();
        }
    }

    public string? SkippedVersion
    {
        get => _state.SkippedVersion;
        set
        {
            if (string.Equals(_state.SkippedVersion, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _state.SkippedVersion = value;
            SaveState();
        }
    }

    /// <summary>
    /// Looks for a newer release. When <paramref name="force"/> is false the daily cache is
    /// honoured and no network request is made.
    /// </summary>
    public async Task<UpdateInfo?> CheckAsync(
        string currentVersion, bool allowPrerelease, bool force, CancellationToken cancellationToken = default)
    {
        if (!SemVer.TryParse(currentVersion, out var current))
        {
            current = default;
        }

        if (!force && DateTime.UtcNow - _state.LastCheckUtc < CheckInterval)
        {
            return null;
        }

        var fetched = await FetchReleasesAsync(allowPrerelease, cancellationToken).ConfigureAwait(false);
        if (fetched == null)
        {
            return null;   // 304 Not Modified or unreachable
        }

        var releases = fetched.Value.Releases;
        _state.LastCheckUtc = DateTime.UtcNow;
        _state.ETag = fetched.Value.ETag;
        SaveState();

        SemVer? skipped = null;
        if (SemVer.TryParse(SkippedVersion, out var skippedVersion))
        {
            skipped = skippedVersion;
        }

        var newest = releases
            .Where(release => release.Version.CompareTo(current) > 0)
            .Where(release => skipped == null || !release.Version.Equals(skipped.Value))
            .OrderByDescending(release => release.Version)
            .FirstOrDefault();

        return newest?.Info;
    }

    /// <summary>
    /// Downloads and verifies the portable ZIP, unpacks it into a staging folder and returns the
    /// folder that is ready to be applied over the installation.
    /// </summary>
    public async Task<UpdateInstallPackage> DownloadAsync(
        UpdateInfo info, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        var versionDirectory = Path.Combine(_updatesRoot, info.Version);
        Directory.CreateDirectory(versionDirectory);

        var fileName = info.ZipUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(new Uri(info.ZipUrl).LocalPath)
            : Path.GetFileName(info.ZipUrl);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"IconGrid-{info.Version}-win-x64.zip";
        }

        var packagePath = Path.Combine(versionDirectory, fileName);
        var expectedHash = info.ZipSha256;

        if (string.IsNullOrWhiteSpace(expectedHash) && File.Exists(packagePath + ".sha256"))
        {
            expectedHash = ReadHashFile(packagePath + ".sha256");
        }

        if (!File.Exists(packagePath) || !HashMatches(packagePath, expectedHash))
        {
            await DownloadFileAsync(info.ZipUrl, packagePath, progress, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                expectedHash = ReadHashFileFromUrl(info.ZipUrl + ".sha256", cancellationToken);
            }

            if (!HashMatches(packagePath, expectedHash))
            {
                File.Delete(packagePath);
                throw new InvalidDataException("The downloaded update package failed its SHA256 check.");
            }
        }

        var stagingDirectory = Path.Combine(versionDirectory, "staging");
        if (Directory.Exists(stagingDirectory))
        {
            Directory.Delete(stagingDirectory, recursive: true);
        }

        System.IO.Compression.ZipFile.ExtractToDirectory(packagePath, stagingDirectory);

        if (!File.Exists(Path.Combine(stagingDirectory, "IconGrid.exe")) ||
            !File.Exists(Path.Combine(stagingDirectory, "IconGrid.dll")))
        {
            throw new InvalidDataException("The update package does not contain IconGrid.exe and IconGrid.dll.");
        }

        progress?.Report(1d);
        return new UpdateInstallPackage(stagingDirectory, packagePath);
    }
    /// <summary>True when the automatic daily check may run now.</summary>
    public bool ShouldAutoCheck()
        => AutoCheckEnabled && DateTime.UtcNow - _state.LastCheckUtc >= CheckInterval;

    private sealed record ReleaseCandidate(SemVer Version, UpdateInfo Info);

    private async Task<(List<ReleaseCandidate> Releases, string? ETag)?> FetchReleasesAsync(
        bool allowPrerelease, CancellationToken cancellationToken)
    {
        var feed = FeedOverride;

        try
        {
            if (!string.IsNullOrWhiteSpace(feed) && File.Exists(feed))
            {
                // Test feed: a local file in GitHub-release shape (array or single object).
                var localJson = await File.ReadAllTextAsync(feed, cancellationToken).ConfigureAwait(false);
                return (ParseReleases(localJson, allowPrerelease: true), "test-feed");
            }

            var requestUrl = string.IsNullOrWhiteSpace(feed) ? ReleasesApiUrl : feed;
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            if (string.IsNullOrWhiteSpace(feed) && !string.IsNullOrWhiteSpace(_state.ETag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", _state.ETag);
            }

            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return (ParseReleases(json, allowPrerelease), response.Headers.ETag?.Tag);
        }
        catch
        {
            // No network, rate limit, DNS problem: an update check must never surface an error.
            return null;
        }
    }

    private static List<ReleaseCandidate> ParseReleases(string json, bool allowPrerelease)
    {
        var results = new List<ReleaseCandidate>();
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in root.EnumerateArray())
            {
                AddRelease(element, allowPrerelease, results);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            AddRelease(root, allowPrerelease, results);
        }

        return results;
    }


    private static void AddRelease(JsonElement release, bool allowPrerelease, List<ReleaseCandidate> results)
    {
        if (release.ValueKind != JsonValueKind.Object || GetBool(release, "draft"))
        {
            return;
        }

        if (GetBool(release, "prerelease") && !allowPrerelease)
        {
            return;
        }

        var tag = GetString(release, "tag_name");
        if (!SemVer.TryParse(tag, out var version))
        {
            return;
        }

        var zipUrl = string.Empty;
        var setupUrl = string.Empty;
        var sha256 = string.Empty;

        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = GetString(asset, "name") ?? string.Empty;
                if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var url = GetString(asset, "browser_download_url") ?? string.Empty;
                if (name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipUrl = url;
                    sha256 = ReadDigest(asset);
                }
                else if (name.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase))
                {
                    setupUrl = url;
                }
            }
        }

        if (string.IsNullOrEmpty(zipUrl) || !IsAllowedPackageUrl(zipUrl))
        {
            return;
        }

        var published = DateTime.MinValue;
        if (DateTime.TryParse(GetString(release, "published_at"), out var parsed))
        {
            published = parsed.ToUniversalTime();
        }

        results.Add(new ReleaseCandidate(version, new UpdateInfo(
            Version: version.ToString(),
            TagName: tag ?? version.ToString(),
            DisplayName: GetString(release, "name") ?? ("IconGrid " + version),
            Notes: GetString(release, "body") ?? string.Empty,
            ZipUrl: zipUrl,
            ZipSha256: sha256,
            SetupUrl: setupUrl,
            ReleasePageUrl: GetString(release, "html_url") ?? string.Empty,
            PublishedAtUtc: published)));
    }

    private static string ReadDigest(JsonElement asset)
    {
        var digest = GetString(asset, "digest");
        if (string.IsNullOrWhiteSpace(digest))
        {
            return string.Empty;
        }

        var colon = digest.IndexOf(':');
        return colon >= 0 ? digest[(colon + 1)..].Trim() : digest.Trim();
    }

    private static bool GetBool(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Only this repository's release downloads (or a local path in test mode) are accepted.</summary>
    private static bool IsAllowedPackageUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (url.StartsWith(ReleaseDownloadPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Test feed: file:// or a plain local path.
        return url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(url);
    }


    private async Task DownloadFileAsync(
        string url, string destination, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!IsAllowedPackageUrl(url))
        {
            throw new InvalidOperationException("The update package URL is not on the IconGrid release host.");
        }

        var tempPath = destination + ".part";
        if (File.Exists(tempPath))
        {
            File.Delete(tempPath);
        }

        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            // Test feed: copy from disk so the whole flow can be verified without a release.
            var localPath = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                ? new Uri(url).LocalPath
                : url;
            File.Copy(localPath, tempPath, overwrite: true);
            progress?.Report(1d);
            File.Move(tempPath, destination, overwrite: true);
            return;
        }

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        var buffer = new byte[80 * 1024];
        long bytesRead = 0;
        int read;
        using (var target = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                   80 * 1024, useAsync: true))
        {
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                bytesRead += read;
                if (bytesRead > MaxPackageBytes)
                {
                    throw new InvalidDataException("The update package is larger than expected.");
                }

                if (totalBytes > 0)
                {
                    progress?.Report(Math.Clamp(bytesRead / (double)totalBytes, 0d, 1d));
                }
            }

            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, destination, overwrite: true);
    }

    private string ReadHashFileFromUrl(string url, CancellationToken cancellationToken)
    {
        try
        {
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var localPath = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                    ? new Uri(url).LocalPath
                    : url;
                return ReadHashText(File.Exists(localPath) ? File.ReadAllText(localPath) : string.Empty);
            }

            using var response = Http.GetAsync(url, cancellationToken).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return string.Empty;
            }

            var content = response.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            return ReadHashText(content);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadHashFile(string path)
    {
        try
        {
            return ReadHashText(File.ReadAllText(path));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadHashText(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, "[0-9a-fA-F]{64}");
        return match.Success ? match.Value : string.Empty;
    }

    private static bool HashMatches(string path, string expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedHash) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("IconGrid", AppVersionShort()));
        return client;
    }

    private static string AppVersionShort()
    {
        var version = typeof(UpdateService).Assembly.GetName().Version;
        return version?.ToString() ?? "1.0";
    }

    private static UpdateState LoadState(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new UpdateState();
            }

            return JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(path)) ?? new UpdateState();
        }
        catch
        {
            return new UpdateState();
        }
    }

    private void SaveState()
    {
        try
        {
            File.WriteAllText(_statePath, JsonSerializer.Serialize(_state));
        }
        catch
        {
            // Update bookkeeping must never break the app.
        }
    }

    private sealed class UpdateState
    {
        public DateTime LastCheckUtc { get; set; } = DateTime.MinValue;
        public string? ETag { get; set; }
        public string? SkippedVersion { get; set; }
        public bool AutoCheckEnabled { get; set; } = true;
    }
}

/// <summary>A verified, unpacked update that is ready to be applied.</summary>
public sealed record UpdateInstallPackage(string StagingDirectory, string PackagePath);


