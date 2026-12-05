using FileAnalysisService.Services;
using FileAnalysisService.Storage;
using Microsoft.AspNetCore.Mvc;
using VyshBuild.Contracts;
using VyshBuild.Infrastructure;

namespace FileAnalysisService.Controllers;

[ApiController]
public class ReportsController : ControllerBase
{
    private readonly BuildService _builds;
    private readonly ReportStorage _reports;

    public ReportsController(BuildService builds, ReportStorage reports)
    {
        _builds = builds;
        _reports = reports;
    }

    [HttpPost("analyses")]
    public async Task<ActionResult<BuildReport>> Analyze(AnalyzeRequest request, CancellationToken cancellationToken)
    {
        Submission? submission = request.Submission;
        if (submission == null)
        {
            throw new ApiException(400, "Укажите сведения о сдаче.");
        }
        CheckSubmission(submission);
        BuildReport report = await _builds.AnalyzeAsync(submission, cancellationToken);
        return CreatedAtAction(nameof(GetReport), new { reportId = report.Id }, report);
    }

    [HttpGet("reports/{reportId:guid}")]
    public async Task<ActionResult<BuildReport>> GetReport(Guid reportId, CancellationToken cancellationToken)
    {
        SubmissionResponse? item = await _reports.GetAsync(reportId, cancellationToken);
        if (item == null)
        {
            throw new ApiException(404, "Отчёт не найден.");
        }
        return Ok(item.Report);
    }

    [HttpGet("assignments/{assignmentId}/reports")]
    public async Task<ActionResult<AssignmentReportsResponse>> GetAssignment(
        string assignmentId, CancellationToken cancellationToken)
    {
        AssignmentReportsResponse result = await _builds.GetAssignmentAsync(assignmentId, cancellationToken);
        return Ok(result);
    }

    private void CheckSubmission(Submission submission)
    {
        if (submission.Id == Guid.Empty || submission.ArtifactId == Guid.Empty)
        {
            throw new ApiException(400, "Укажите ID сдачи и артефакта.");
        }
        if (string.IsNullOrWhiteSpace(submission.StudentId) || submission.StudentId.Length > 100)
        {
            throw new ApiException(400, "Укажите студента: от 1 до 100 символов.");
        }
        if (!AssignmentIdRules.IsValid(submission.AssignmentId))
        {
            throw new ApiException(400, "Некорректный ID задания.");
        }
        if (submission.SubmittedAt == default)
        {
            throw new ApiException(400, "Укажите время сдачи.");
        }
    }
}
