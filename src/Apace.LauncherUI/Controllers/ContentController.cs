// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;

namespace Apace.LauncherUI.Controllers;

/// <summary>
/// The REST surface of the 1.20.4 content pipeline for tools that do not use
/// the panel pages: the current content definition plus its status, a
/// validated save of a new definition (invalid JSON is refused and never
/// reaches the disk), and running the same apply pipeline the Content page's
/// Apply button runs.
/// </summary>
[ApiController]
[Authorize(Policy = Permissions.EditServerOptions)]
[Route("api/content")]
internal sealed class ContentController : ControllerBase
{
    /// <summary>Transport + body ceiling for an uploaded definition (the JSON itself is a few KB).</summary>
    internal const int MaxDefinitionBytes = 1024 * 1024;

    /// <summary>
    /// The current definition JSON (the raw file on the data volume, or the
    /// serialized built-in default when no content-update.json exists) plus
    /// the status the Content page shows: exists, the mob/item/blockmapping
    /// counts and whether the served pack already carries the content. When
    /// the file is invalid the counts are null and <see cref="ContentStatusDto.Error"/>
    /// carries the validation message.
    /// </summary>
    [HttpGet]
    public IActionResult Get()
    {
        try
        {
            return Ok(BuildStatus());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the content definition failed");
            return Problem($"Could not read the content definition: {ex.Message}");
        }
    }

    /// <summary>
    /// Saves a definition JSON body (the definition itself, not a wrapper
    /// object) to content-update.json - but only after it passes the exact
    /// validation the Content page runs; an invalid definition is refused
    /// with 400 and never reaches the disk. The response is the refreshed
    /// status, the same shape GET returns.
    /// </summary>
    [HttpPut]
    [RequestSizeLimit(MaxDefinitionBytes)]
    public async Task<IActionResult> Put(CancellationToken cancellationToken)
    {
        string json;
        using (var reader = new StreamReader(Request.Body))
        {
            json = await reader.ReadToEndAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return BadRequest("A content definition JSON body is required.");
        }

        if (json.Length > MaxDefinitionBytes)
        {
            return BadRequest($"The content definition exceeds the {MaxDefinitionBytes} character limit.");
        }

        if (!ClientContentPackBuilder.TryValidateDefinitionJson(json, out _, out string? error))
        {
            return BadRequest(error);
        }

        try
        {
            await System.IO.File.WriteAllTextAsync(ClientContentPackBuilder.ContentDefinitionPath, json, cancellationToken);
            Log.Information("Content definition saved through the REST API: {Path}", ClientContentPackBuilder.ContentDefinitionPath);
            return Ok(BuildStatus());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Saving the content definition failed");
            return Problem($"Could not save the content definition: {ex.Message}");
        }
    }

    /// <summary>
    /// Runs the same pipeline the Content page's Apply button runs: the
    /// tappable spawn pool, the served pack injection (idempotent) and the
    /// bridge registry patches, with the log lines collected for the caller.
    /// </summary>
    [HttpPost("apply")]
    public async Task<IActionResult> Apply(CancellationToken cancellationToken)
    {
        var log = new List<string>();
        try
        {
            await ClientContentPackBuilder.ApplyContentAsync(line => log.Add(line), cancellationToken);
            return Ok(new ContentApplyResultDto(Succeeded: true, Error: null, log));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Applying the content definition failed");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new ContentApplyResultDto(Succeeded: false, Error: ex.Message, log));
        }
    }

    /// <summary>
    /// Bumps the served pack's manifest version so every client redownloads
    /// the pack on its next sync - the Content page's "Push pack to all
    /// clients" button. No content changes, no re-injection: the pack
    /// already carries the saved definition.
    /// </summary>
    [HttpPost("push")]
    public async Task<IActionResult> Push(CancellationToken cancellationToken)
    {
        var log = new List<string>();
        try
        {
            await ClientContentPackBuilder.PushServedPackToClientsAsync(line => log.Add(line), cancellationToken);
            return Ok(new ContentApplyResultDto(Succeeded: true, Error: null, log));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Pushing the served pack to the clients failed");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new ContentApplyResultDto(Succeeded: false, Error: ex.Message, log));
        }
    }

    /// <summary>Reads the definition state the same way the Content page does.</summary>
    private ContentStatusDto BuildStatus()
    {
        bool exists = System.IO.File.Exists(ClientContentPackBuilder.ContentDefinitionPath);
        string json = exists
            ? System.IO.File.ReadAllText(ClientContentPackBuilder.ContentDefinitionPath)
            : ClientContentPackBuilder.SerializeDefinition(ClientContentPackBuilder.DefaultContentDefinition());

        ContentDefinition? definition = null;
        string? error = null;
        if (!exists)
        {
            // exactly what LoadContentDefinition falls back to
            definition = ClientContentPackBuilder.DefaultContentDefinition();
        }
        else if (ClientContentPackBuilder.TryValidateDefinitionJson(json, out definition, out error))
        {
            // definition is set by the out parameter
        }

        return new ContentStatusDto(
            json,
            exists,
            error,
            definition?.Mobs.Count,
            definition?.Items.Count,
            definition?.BlockMappings.Count,
            definition is not null && ClientContentPackBuilder.ServedPackHasModernMobs());
    }

    internal sealed record ContentStatusDto(
        string Definition,
        bool Exists,
        string? Error,
        int? Mobs,
        int? Items,
        int? BlockMappings,
        bool ServedPackHasModernMobs);

    internal sealed record ContentApplyResultDto(bool Succeeded, string? Error, IReadOnlyList<string> Log);
}
