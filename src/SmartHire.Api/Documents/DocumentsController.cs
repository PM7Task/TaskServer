using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Documents;

namespace SmartHire.Api.Documents;

[ApiController]
[Authorize]
[Route("api/v1/documents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
public sealed class DocumentsController(IDocuments documents) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(IDocuments.MaxFileSize + 16 * 1024)]
    [RequestFormLimits(ValueLengthLimit = 1024, ValueCountLimit = 3)]
    [ProducesResponseType<DocumentMetadata>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Upload([FromForm] UploadDocumentForm form, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        if (form.Purpose != "resume" || Request.Form.Files.Count != 1)
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_input");
        }

        using var content = form.File.OpenReadStream();
        var result = await documents.UploadAsync(actor, form.OwnerId!.Value, DocumentPurpose.Resume, form.File.FileName,
            content, form.File.Length, cancellationToken);
        return result is Result<DocumentMetadata>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value) : ToHttp(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<DocumentMetadata>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await documents.GetAsync(actor, id, cancellationToken));
    }

    [HttpGet("/api/v1/me/documents")]
    [ProducesResponseType<PagedResult<DocumentMetadata>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Mine([FromQuery] PageRequest page, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await documents.ListAsync(actor, page, cancellationToken));
    }

    private IActionResult ToHttp<T>(Result<T> result)
    {
        if (result is Result<T>.Success success)
        {
            return Ok(success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "forbidden" => StatusCodes.Status403Forbidden,
            "not_found" => StatusCodes.Status404NotFound,
            "file_too_large" => StatusCodes.Status413PayloadTooLarge,
            "invalid_media" => StatusCodes.Status415UnsupportedMediaType,
            "service_unavailable" => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}

public sealed class UploadDocumentForm
{
    [Required]
    [FromForm(Name = "file")]
    public required IFormFile File { get; init; }

    [Required]
    [FromForm(Name = "purpose")]
    public string? Purpose { get; init; }

    [Required]
    [FromForm(Name = "ownerId")]
    public Guid? OwnerId { get; init; }
}
