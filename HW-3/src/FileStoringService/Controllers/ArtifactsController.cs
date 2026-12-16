using FileStoringService.Storage;
using Microsoft.AspNetCore.Mvc;
using VyshBuild.Contracts;

namespace FileStoringService.Controllers;

[ApiController]
[Route("artifacts")]
public class ArtifactsController : ControllerBase
{
    private readonly IArtifactStore _store;

    public ArtifactsController(IArtifactStore store)
    {
        _store = store;
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(UploadLimits.MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestSizeBytes)]
    public async Task<ActionResult<Artifact>> Upload(
        IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length > UploadLimits.MaxFileSizeBytes)
        {
            throw new ArtifactTooLargeException();
        }

        using Stream content = file.OpenReadStream();
        Artifact artifact = await _store.SaveAsync(content, file.FileName, cancellationToken);
        return CreatedAtAction(nameof(GetMetadata), new { id = artifact.Id }, artifact);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<Artifact>> GetMetadata(Guid id, CancellationToken cancellationToken)
    {
        Artifact? artifact = await _store.GetAsync(id, cancellationToken);
        if (artifact == null)
        {
            return NotFound(new ProblemDetails { Status = 404, Title = "Артефакт не найден." });
        }
        return Ok(artifact);
    }

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        ArtifactContent? artifact = await _store.OpenReadAsync(id, cancellationToken);
        if (artifact == null)
        {
            return NotFound(new ProblemDetails { Status = 404, Title = "Артефакт не найден." });
        }

        return File(artifact.Content, "application/octet-stream", artifact.Metadata.FileName);
    }
}
