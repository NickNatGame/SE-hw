using System.ComponentModel.DataAnnotations;
using ApiGateway.Services;
using Microsoft.AspNetCore.Mvc;
using VyshBuild.Contracts;
using VyshBuild.Infrastructure;

namespace ApiGateway.Controllers;

public class SubmissionForm
{
    [Required, StringLength(100)]
    public string StudentId { get; set; } = "";

    [Required, StringLength(100)]
    public string AssignmentId { get; set; } = "";

    [Required]
    public IFormFile File { get; set; } = null!;
}

[ApiController]
public class SubmissionsController : ControllerBase
{
    private readonly SubmissionService _submissions;
    private readonly AnalysisClient _analysis;
    private readonly StoreClient _store;

    public SubmissionsController(SubmissionService submissions, AnalysisClient analysis, StoreClient store)
    {
        _submissions = submissions;
        _analysis = analysis;
        _store = store;
    }

    [HttpPost("submissions")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(UploadPolicy.MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadPolicy.MaxRequestSizeBytes)]
    public async Task<ActionResult<SubmissionResponse>> Submit(
        [FromForm] SubmissionForm form, CancellationToken cancellationToken)
    {
        SubmissionResponse result = await _submissions.SubmitAsync(
            form.StudentId, form.AssignmentId, form.File, cancellationToken);
        return CreatedAtAction(nameof(GetSubmission), new { id = result.Submission.Id }, result);
    }

    [HttpGet("submissions/{id:guid}")]
    public async Task<ActionResult<SubmissionResponse>> GetSubmission(Guid id, CancellationToken cancellationToken)
    {
        SubmissionResponse result = await _submissions.GetAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost("submissions/{id:guid}/analyze")]
    public async Task<ActionResult<SubmissionResponse>> Retry(Guid id, CancellationToken cancellationToken)
    {
        SubmissionResponse result = await _submissions.RetryAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpGet("reports/{reportId:guid}")]
    public async Task<ActionResult<BuildReport>> GetReport(Guid reportId, CancellationToken cancellationToken)
    {
        BuildReport report = await _analysis.GetReportAsync(reportId, cancellationToken);
        return Ok(report);
    }

    [HttpGet("assignments/{assignmentId}/reports")]
    public async Task<ActionResult<AssignmentReportsResponse>> GetAssignment(
        string assignmentId, CancellationToken cancellationToken)
    {
        AssignmentReportsResponse result = await _submissions.GetAssignmentAsync(assignmentId, cancellationToken);
        return Ok(result);
    }

    [HttpGet("artifacts/{artifactId:guid}/content")]
    public async Task<IActionResult> Download(Guid artifactId, CancellationToken cancellationToken)
    {
        ArtifactFile file = await _store.DownloadAsync(artifactId, cancellationToken);
        return File(file.Content, "application/octet-stream", file.FileName);
    }
}
