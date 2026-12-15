using Asp.Versioning;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using Serilog;
using Apace.ApiServer.Types;
using Apace.ApiServer.Utils;
using Apace.Common;

namespace Apace.ApiServer.Controllers.EarthApi;

//Wheres the resource pack?
[ApiVersion("1.1")]
[Route("api/v{version:apiVersion}/resourcepacks/2020.1217.02/default")]
[Route("1/api/v{version:apiVersion}/resourcepacks/2020.1217.02/default")]
internal sealed class ResourcePackController : ControllerBase
{
    internal const string DefaultVersion = "2020.1214.04";

    [HttpGet]
    public IActionResult Get()
    {
        if (!Program.ResourcePackPrefixedRoute && Request.Path.StartsWithSegments("/1"))
        {
            return NotFound();
        }

        // The served pack can be re-injected while the server runs (the
        // content self-heal on the tappable-generator start); clients only
        // re-download the pack when the announced version moves, so re-read
        // it from the pack on every request - the size+mtime sidecar cache
        // makes this cheap. An explicit --resource-pack-version pin always
        // wins over the manifest.
        string version = Program.ResourcePackVersion;
        if (!Program.ResourcePackVersionPinned
            && TryReadManifestVersion(
                Path.GetFullPath(Path.Combine(Program.staticData.Directory, "resourcepacks/vanilla.zip")),
                out string manifestVersion))
        {
            version = manifestVersion;
        }

        string resp = Json.Serialize(new EarthApiResponse(new ResourcePackResponse[]{
            Describe(version)
        }));
        return Content(resp, "application/json");
    }

    internal static ResourcePackResponse Describe(string version)
    {
        if (!TryParseVersion(version, out int[] parsed))
        {
            version = DefaultVersion;
            parsed = [2020, 1214, 4];
        }

        return new ResourcePackResponse(
            0,
            parsed,
            "availableresourcepack/resourcepacks/dba38e59-091a-4826-b76a-a08d7de5a9e2-1301b0c257a311678123b9e7325d0d6c61db3c35",
            version,
            "dba38e59-091a-4826-b76a-a08d7de5a9e2"
        );
    }

    internal static bool TryReadManifestVersion(string packPath, out string version)
    {
        version = "";
        string sidecar = packPath + ".version";
        try
        {
            var info = new FileInfo(packPath);
            if (!info.Exists)
            {
                return false;
            }

            string key = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            if (System.IO.File.Exists(sidecar))
            {
                string[] cached = System.IO.File.ReadAllLines(sidecar);
                if (cached.Length == 2 && cached[0] == key && TryParseVersion(cached[1], out _))
                {
                    version = cached[1];
                    return true;
                }
            }

            string temp = Path.GetTempFileName();
            try
            {
                using (var outer = System.IO.Compression.ZipFile.OpenRead(packPath))
                {
                    var inner = outer.GetEntry("genoa.mcpack");
                    if (inner is null)
                    {
                        return false;
                    }

                    using var innerStream = inner.Open();
                    using var target = new FileStream(temp, FileMode.Create, FileAccess.Write);
                    innerStream.CopyTo(target);
                }

                using var archive = System.IO.Compression.ZipFile.OpenRead(temp);
                var manifest = archive.GetEntry("manifest.json");
                if (manifest is null)
                {
                    return false;
                }

                using var manifestStream = manifest.Open();
                using var document = System.Text.Json.JsonDocument.Parse(manifestStream);
                var numbers = document.RootElement.GetProperty("header").GetProperty("version").EnumerateArray().Select(element => element.GetInt32()).ToArray();
                if (numbers.Length != 3)
                {
                    return false;
                }

                version = $"{numbers[0]}.{numbers[1]}.{numbers[2]:00}";
            }
            finally
            {
                System.IO.File.Delete(temp);
            }

            try
            {
                System.IO.File.WriteAllLines(sidecar, [key, version]);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            version = "";
            return false;
        }
    }

    internal static bool TryParseVersion(string? version, out int[] parsed)
    {
        parsed = [];
        string[] parts = (version ?? "").Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        int[] numbers = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        parsed = numbers;
        return true;
    }
}

//Heres the resource pack!
[Route("cdn/availableresourcepack/resourcepacks/dba38e59-091a-4826-b76a-a08d7de5a9e2-1301b0c257a311678123b9e7325d0d6c61db3c35")]
public class ResourcePackCdnController : ControllerBase
{
    private const string ResourcePackFileName = "dba38e59-091a-4826-b76a-a08d7de5a9e2-1301b0c257a311678123b9e7325d0d6c61db3c35";

    [HttpGet, HttpHead]
    public async Task<Results<BadRequest, FileStreamHttpResult>> Get()
    {
        //resource packs are distributed as renamed zip files containing an MCpack
        string resourcePackFilePath = Path.GetFullPath(Path.Combine(Program.staticData.Directory, @"resourcepacks/vanilla.zip"));

        if (!System.IO.File.Exists(resourcePackFilePath))
        {
            Log.Error("[Resourcepacks] Error! Resource pack file not found.");
            return TypedResults.BadRequest(); //we cannot serve you.
        }

        var fileInfo = new FileInfo(resourcePackFilePath);

        // The previous implementation read the entire pack into memory and
        // served it as one buffer: an interrupted download could not be
        // resumed and had to start over, and concurrent downloads multiplied
        // the memory usage. Serving the file as a stream with range support
        // and caching headers makes downloads resumable and cacheable.
        //
        // The entity tag is derived from the pack's size and modification
        // time, so it changes exactly when the pack file on disk changes and
        // clients only redownload an actually modified pack (HTTP 304
        // otherwise).
        string etag = $"\"{fileInfo.Length:x8}-{fileInfo.LastWriteTimeUtc.Ticks:x8}\"";

        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileName = ResourcePackFileName }.ToString();

        Stream stream = new FileStream(resourcePackFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);

        return TypedResults.Stream(
            stream,
            "application/octet-stream",
            fileDownloadName: null,
            lastModified: fileInfo.LastWriteTimeUtc,
            entityTag: new EntityTagHeaderValue(etag),
            enableRangeProcessing: true
        );
    }
}
