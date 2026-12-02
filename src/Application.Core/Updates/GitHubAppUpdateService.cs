using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Application.Core.Updates;

public static class AppVersionHelper
{
    public const string DefaultVersion = "0.0.2";
    public const string GitHubOwner = "MohamedDaboub";
    public const string GitHubRepo = "SoftwareManager";

    public static string CurrentVersion
    {
        get
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(AppVersionHelper).Assembly;
            var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                int plus = infoVer.IndexOf('+');
                return plus > 0 ? infoVer[..plus] : infoVer;
            }

            var ver = asm.GetName().Version;
            return ver != null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : DefaultVersion;
        }
    }

    public static bool IsNightlyBuild =>
        CurrentVersion.Contains("nightly", StringComparison.OrdinalIgnoreCase) ||
        CurrentVersion.Contains('-', StringComparison.Ordinal);

    public static UpdateChannel ParseChannel(string? channel) =>
        string.Equals(channel?.Trim(), "Nightly", StringComparison.OrdinalIgnoreCase)
            ? UpdateChannel.Nightly
            : UpdateChannel.Stable;
}

public sealed partial class GitHubAppUpdateService : IAppUpdateService
{
    private readonly HttpClient _httpClient;
    private readonly string _releasesEndpoint;

    [GeneratedRegex(@"v?(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:-(?<pre>[0-9A-Za-z\.\-]+))?", RegexOptions.Compiled)]
    private static partial Regex SemVerRegex();

    [GeneratedRegex(@"nightly[-.]?(?<date>\d{8})(?:[-.](?<rev>\d+))?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NightlyDateRegex();

    public GitHubAppUpdateService(HttpClient? httpClient = null, string? customReleasesEndpoint = null)
    {
        _httpClient = httpClient ?? CreateDefaultHttpClient();
        _releasesEndpoint = customReleasesEndpoint ??
            $"https://api.github.com/repos/{AppVersionHelper.GitHubOwner}/{AppVersionHelper.GitHubRepo}/releases?per_page=25";
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SoftwareManager", "0.0.2"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        UpdateChannel channel,
        string? currentVersionOverride = null,
        CancellationToken ct = default)
    {
        string currentVersion = string.IsNullOrWhiteSpace(currentVersionOverride)
            ? AppVersionHelper.CurrentVersion
            : currentVersionOverride.Trim();

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _releasesEndpoint);
            if (!req.Headers.UserAgent.Any())
                req.Headers.UserAgent.Add(new ProductInfoHeaderValue("SoftwareManager", "0.0.2"));

            using var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AppUpdateCheckResult(
                    currentVersion,
                    channel,
                    false,
                    null,
                    DateTimeOffset.UtcNow,
                    $"HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            var rawReleases = await JsonSerializer.DeserializeAsync<List<GitHubReleaseDto>>(stream, JsonOpts, ct)
                              ?? new List<GitHubReleaseDto>();

            return EvaluateReleases(rawReleases, channel, currentVersion);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(
                currentVersion,
                channel,
                false,
                null,
                DateTimeOffset.UtcNow,
                ex.Message);
        }
    }

    public static AppUpdateCheckResult EvaluateReleasesFromJson(
        string json,
        UpdateChannel channel,
        string currentVersion)
    {
        var raw = JsonSerializer.Deserialize<List<GitHubReleaseDto>>(json, JsonOpts) ?? new List<GitHubReleaseDto>();
        return EvaluateReleases(raw, channel, currentVersion);
    }

    private static AppUpdateCheckResult EvaluateReleases(
        IEnumerable<GitHubReleaseDto> rawReleases,
        UpdateChannel channel,
        string currentVersion)
    {
        var candidates = rawReleases
            .Where(r => !r.Draft)
            .Select(r => ToAppReleaseInfo(r, currentVersion))
            .Where(r => channel == UpdateChannel.Nightly || (!r.IsPrerelease && !r.IsNightly))
            .OrderByDescending(r => r.NormalizedVersion, Comparer<string>.Create(CompareSemanticVersions))
            .ThenByDescending(r => r.PublishedAt)
            .ToList();

        var latest = candidates.FirstOrDefault();
        bool available = latest != null && latest.IsNewer;

        return new AppUpdateCheckResult(
            currentVersion,
            channel,
            available,
            latest,
            DateTimeOffset.UtcNow);
    }

    private static AppReleaseInfo ToAppReleaseInfo(GitHubReleaseDto dto, string currentVersion)
    {
        string tag = (dto.TagName ?? string.Empty).Trim();
        bool isNightly = tag.Contains("nightly", StringComparison.OrdinalIgnoreCase) ||
                         (dto.Name?.Contains("nightly", StringComparison.OrdinalIgnoreCase) ?? false);
        bool isPre = dto.Prerelease || isNightly;

        string normalized = NormalizeTagVersion(tag, dto.PublishedAt);
        bool isNewer = CompareSemanticVersions(normalized, NormalizeTagVersion(currentVersion, null)) > 0;

        var preferredAsset = SelectPreferredAsset(dto.Assets);
        var shaAsset = dto.Assets?.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));

        return new AppReleaseInfo(
            TagName: tag,
            Title: string.IsNullOrWhiteSpace(dto.Name) ? tag : dto.Name.Trim(),
            NormalizedVersion: normalized,
            IsPrerelease: isPre,
            IsNightly: isNightly,
            PublishedAt: dto.PublishedAt,
            ReleaseNotes: dto.Body ?? string.Empty,
            HtmlUrl: dto.HtmlUrl ?? $"https://github.com/{AppVersionHelper.GitHubOwner}/{AppVersionHelper.GitHubRepo}/releases",
            DownloadUrl: preferredAsset?.BrowserDownloadUrl,
            AssetFileName: preferredAsset?.Name,
            AssetSizeBytes: preferredAsset?.Size,
            Sha256DownloadUrl: shaAsset?.BrowserDownloadUrl,
            IsNewer: isNewer);
    }

    private static GitHubAssetDto? SelectPreferredAsset(List<GitHubAssetDto>? assets)
    {
        if (assets == null || assets.Count == 0) return null;

        return assets.FirstOrDefault(a => a.Name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
               ?? assets.FirstOrDefault(a => a.Name?.EndsWith(".msix", StringComparison.OrdinalIgnoreCase) == true)
               ?? assets.FirstOrDefault(a => a.Name?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true &&
                                             !a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));
    }

    public static string NormalizeTagVersion(string? tag, DateTimeOffset? publishedAt)
    {
        if (string.IsNullOrWhiteSpace(tag)) return "0.0.0";
        string cleaned = tag.Trim();

        var sem = SemVerRegex().Match(cleaned);
        if (sem.Success)
        {
            string baseVer = $"{sem.Groups["maj"].Value}.{sem.Groups["min"].Value}.{sem.Groups["pat"].Value}";
            string pre = sem.Groups["pre"].Value;
            return string.IsNullOrEmpty(pre) ? baseVer : $"{baseVer}-{pre}";
        }

        // Fallback for pure date nightly tags like "nightly-20261202"
        var nMatch = NightlyDateRegex().Match(cleaned);
        if (nMatch.Success)
        {
            string date = nMatch.Groups["date"].Value;
            string rev = nMatch.Groups["rev"].Success ? nMatch.Groups["rev"].Value : "0";
            return $"0.0.2-nightly.{date}.{rev}";
        }

        if (publishedAt.HasValue)
            return $"0.0.2-nightly.{publishedAt.Value:yyyyMMddHHmm}";

        return cleaned.TrimStart('v', 'V');
    }

    public static int CompareSemanticVersions(string? left, string? right)
    {
        var (lMaj, lMin, lPat, lPre) = ParseParts(left);
        var (rMaj, rMin, rPat, rPre) = ParseParts(right);

        int c = lMaj.CompareTo(rMaj);
        if (c != 0) return c;
        c = lMin.CompareTo(rMin);
        if (c != 0) return c;
        c = lPat.CompareTo(rPat);
        if (c != 0) return c;

        // Per SemVer: stable (no prerelease) > prerelease
        if (string.IsNullOrEmpty(lPre) && string.IsNullOrEmpty(rPre)) return 0;
        if (string.IsNullOrEmpty(lPre)) return 1;
        if (string.IsNullOrEmpty(rPre)) return -1;

        var lTokens = lPre.Split('.', '-', StringSplitOptions.RemoveEmptyEntries);
        var rTokens = rPre.Split('.', '-', StringSplitOptions.RemoveEmptyEntries);
        int max = Math.Max(lTokens.Length, rTokens.Length);

        for (int i = 0; i < max; i++)
        {
            if (i >= lTokens.Length) return -1;
            if (i >= rTokens.Length) return 1;

            bool lIsNum = long.TryParse(lTokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long lNum);
            bool rIsNum = long.TryParse(rTokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long rNum);

            if (lIsNum && rIsNum)
            {
                int cmp = lNum.CompareTo(rNum);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = string.Compare(lTokens[i], rTokens[i], StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
            }
        }

        return 0;
    }

    private static (int Maj, int Min, int Pat, string Pre) ParseParts(string? ver)
    {
        if (string.IsNullOrWhiteSpace(ver)) return (0, 0, 0, string.Empty);
        var m = SemVerRegex().Match(ver.Trim());
        if (!m.Success) return (0, 0, 0, ver.Trim());
        int.TryParse(m.Groups["maj"].Value, out int maj);
        int.TryParse(m.Groups["min"].Value, out int min);
        int.TryParse(m.Groups["pat"].Value, out int pat);
        return (maj, min, pat, m.Groups["pre"].Value);
    }

    public async Task<string?> DownloadAndVerifyUpdateAsync(
        AppReleaseInfo release,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            return null;

        string updatesDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SoftwareManager", "Updates", SanitizeFileName(release.TagName));
        Directory.CreateDirectory(updatesDir);

        string fileName = SanitizeFileName(release.AssetFileName ?? $"SoftwareManager-{release.TagName}.zip");
        string destPath = Path.Combine(updatesDir, fileName);

        using (var resp = await _httpClient.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long? totalBytes = resp.Content.Headers.ContentLength;

            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                totalRead += read;
                if (totalBytes is > 0)
                {
                    progress?.Report(Math.Clamp((double)totalRead / totalBytes.Value * 100.0, 0, 100));
                }
            }
        }

        progress?.Report(100);

        // Vérifier l'empreinte SHA-256 si le fichier .sha256 est disponible dans la release
        if (!string.IsNullOrWhiteSpace(release.Sha256DownloadUrl))
        {
            try
            {
                string expectedText = await _httpClient.GetStringAsync(release.Sha256DownloadUrl, ct);
                string expectedHash = expectedText.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (expectedHash.Length == 64)
                {
                    await using var fs = File.OpenRead(destPath);
                    byte[] actualBytes = await SHA256.HashDataAsync(fs, ct);
                    string actualHex = Convert.ToHexString(actualBytes);
                    if (!actualHex.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(destPath); } catch { }
                        throw new InvalidOperationException("La vérification SHA-256 du paquet téléchargé a échoué.");
                    }
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch
            {
                // Ignorer si le .sha256 distant n'a pas pu être récupéré
            }
        }

        return destPath;
    }

    public bool TryLaunchDownloadedUpdate(string downloadedFilePath, out string message)
    {
        if (string.IsNullOrWhiteSpace(downloadedFilePath) || !File.Exists(downloadedFilePath))
        {
            message = "Le paquet de mise à jour téléchargé est introuvable.";
            return false;
        }

        string ext = Path.GetExtension(downloadedFilePath).ToLowerInvariant();
        if (ext is ".exe" or ".msi" or ".msix")
        {
            Process.Start(new ProcessStartInfo(downloadedFilePath) { UseShellExecute = true });
            message = "L'installateur de mise à jour a été lancé.";
            return true;
        }

        if (ext == ".zip")
        {
            string stageDir = Path.Combine(Path.GetDirectoryName(downloadedFilePath)!, "extracted");
            if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(downloadedFilePath, stageDir, overwriteFiles: true);

            // Handle single nested subfolder if zip contains one root directory
            string sourceRoot = stageDir;
            var dirs = Directory.GetDirectories(stageDir);
            var files = Directory.GetFiles(stageDir);
            if (files.Length == 0 && dirs.Length == 1)
                sourceRoot = dirs[0];

            string targetDir = AppContext.BaseDirectory.TrimEnd('\\');
            int currentPid = Environment.ProcessId;
            string scriptPath = Path.Combine(Path.GetDirectoryName(downloadedFilePath)!, "apply-update.ps1");

            string psScript = $@"
$ErrorActionPreference = 'SilentlyContinue'
Wait-Process -Id {currentPid} -Timeout 30
Start-Sleep -Milliseconds 600
Copy-Item -Path ""{sourceRoot}\*"" -Destination ""{targetDir}"" -Recurse -Force
$exe = Join-Path ""{targetDir}"" ""Application.UI.exe""
if (Test-Path $exe) {{ Start-Process -FilePath $exe }}
";
            File.WriteAllText(scriptPath, psScript);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = true
            });

            message = "Mise à jour prête : l'application va redémarrer pour appliquer la nouvelle version.";
            return true;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{downloadedFilePath}\"") { UseShellExecute = true });
        message = "Dossier de téléchargement ouvert.";
        return true;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset PublishedAt { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    public sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }
}
