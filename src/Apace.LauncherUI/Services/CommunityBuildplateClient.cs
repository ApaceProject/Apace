using Apace.Buildplate.Community;
using Serilog;

namespace Apace.LauncherUI.Services;

// The panel's client for the community buildplate catalog (spec §4-§5): the
// HTTP half only — the code, URL and index rules live in Apace.Common
// (Apace.Buildplate.Community) so every consumer shares one source of truth.
public static class CommunityBuildplateClient
{
    // The default community index (spec §8): the catalog the community bot
    // publishes to the public GitHub catalog repo (ApaceProject/buildplates)
    // under <branch>/index.json — the dev branch here, read anonymously via
    // raw URLs. Its entries carry absolute file/thumbnail URLs.
    // Configurable via the panel settings (CommunityIndexUrl).
    public const string DefaultIndexUrl = "https://raw.githubusercontent.com/ApaceProject/buildplates/dev/index.json";

    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

    // Fetches the index and looks up the (already normalized) community code.
    // Returns null when the index is unreachable-as-missing or the code has
    // no entry — both are "Unknown community code" to the caller. Network
    // failures propagate as HttpRequestException for the caller to report.
    public static async Task<CommunityBuildplateIndexEntry?> FindEntryAsync(string communityCode, string indexUrl, CancellationToken cancellationToken = default)
    {
        using var response = await HttpClient.GetAsync(indexUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(cancellationToken);

        return CommunityBuildplates.FindEntry(CommunityBuildplates.ParseIndex(json), communityCode);
    }

    // Downloads a resolved plate file. The community files are small (≤ 1 MB
    // by design, spec §4) — maxBytes guards a broken/hostile URL.
    public static async Task<byte[]> DownloadFileAsync(string url, long maxBytes, CancellationToken cancellationToken = default)
    {
        using var response = await HttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long declaredLength && declaredLength > maxBytes)
        {
            throw new InvalidDataException($"The community buildplate file is too big ({declaredLength} bytes, max {maxBytes}).");
        }

        using var ms = new MemoryStream();
        await response.Content.CopyToAsync(ms, cancellationToken);

        if (ms.Length > maxBytes)
        {
            throw new InvalidDataException($"The community buildplate file is too big ({ms.Length} bytes, max {maxBytes}).");
        }

        return ms.ToArray();
    }

    // Counts one successful "Import by community code" on the plate's
    // download counter: POST {apiBaseUrl}/api/plates/<CODE>/import on the
    // community website API (the Discord bot's domain). Fire-and-forget by
    // contract — callers discard the result, and every failure (including
    // an unreachable API) is swallowed after a log line so a stats ping
    // can never disturb a finished import. 5 seconds cap, no retries.
    public static async Task PingImportAsync(string communityCode, string apiBaseUrl)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            string url = $"{apiBaseUrl.TrimEnd('/')}/api/plates/{Uri.EscapeDataString(communityCode)}/import";

            using var response = await HttpClient.PostAsync(url, content: null, cts.Token);

            if (!response.IsSuccessStatusCode)
            {
                Log.Debug($"The community import ping for {communityCode} answered HTTP {(int)response.StatusCode} — the counter may not have counted.");
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"The community import ping for {communityCode} failed: {ex.Message}");
        }
    }
}
