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
    [RequestFormLimits(ValueLengthLimit = 1024, ValueCountLimit = 4)]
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

        if (form.Purpose is not ("resume" or "onboarding") || Request.Form.Files.Count != 1)
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_input");
        }

        using var content = form.File.OpenReadStream();
        var purpose = form.Purpose == "resume" ? DocumentPurpose.Resume : DocumentPurpose.Onboarding;
        var result = await documents.UploadAsync(actor, form.OwnerId!.Value, purpose, form.File.FileName,
            content, form.File.Length, cancellationToken, form.OnboardingId);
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

    [HttpGet("{id:guid}/download")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/pdf", "image/png", "image/jpeg",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await documents.DownloadAsync(actor, id, cancellationToken);
        if (result is Result<DocumentDownload>.Success success)
        {
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(success.Value.Content, success.Value.MediaType, success.Value.FileName);
        }

        return ToHttp(result);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await documents.DeleteAsync(actor, id, cancellationToken);
        return result is Result<bool>.Success ? NoContent() : ToHttp(result);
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

    [HttpGet("/api/v1/onboardings/{onboardingId:guid}/documents")]
    [ProducesResponseType<PagedResult<DocumentMetadata>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ForOnboarding(Guid onboardingId, [FromQuery] PageRequest page, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await documents.ListAsync(actor, page, cancellationToken, onboardingId));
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
            "document_not_clean" => StatusCodes.Status409Conflict,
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

    [FromForm(Name = "onboardingId")]
    public Guid? OnboardingId { get; init; }
}
