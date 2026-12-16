using ApiGateway.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using VyshBuild.Contracts;
using VyshBuild.Infrastructure;

namespace ApiGateway.Pages;

[RequestSizeLimit(UploadPolicy.MaxRequestSizeBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = UploadPolicy.MaxRequestSizeBytes)]
public class IndexModel : PageModel
{
    private readonly SubmissionService _submissions;

    [BindProperty]
    public string? StudentId { get; set; }

    [BindProperty]
    public string? UploadAssignmentId { get; set; }

    [BindProperty]
    public IFormFile? UploadedFile { get; set; }

    public string? ReportAssignmentId { get; private set; }
    public SubmissionResponse? LastSubmission { get; private set; }
    public AssignmentReportsResponse? Summary { get; private set; }
    public string? ErrorMessage { get; private set; }
    public int? ErrorStatus { get; private set; }
    public string? SummaryError { get; private set; }
    public Guid? RetrySubmissionId { get; private set; }
    public Guid? SavedArtifactId { get; private set; }

    public IndexModel(SubmissionService submissions)
    {
        _submissions = submissions;
    }

    public async Task OnGetAsync(string? assignmentId, CancellationToken cancellationToken)
    {
        ReportAssignmentId = assignmentId?.Trim();
        await LoadReportsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostUploadAsync(CancellationToken cancellationToken)
    {
        ReportAssignmentId = UploadAssignmentId?.Trim();
        if (UploadedFile == null)
        {
            ErrorMessage = "Выберите файл с исходниками.";
            return Page();
        }

        try
        {
            LastSubmission = await _submissions.SubmitAsync(
                StudentId ?? "", UploadAssignmentId ?? "", UploadedFile, cancellationToken);
        }
        catch (ApiException exception)
        {
            ShowError(exception);
        }

        await LoadReportsAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostRetryAsync(
        Guid submissionId, string? assignmentId, CancellationToken cancellationToken)
    {
        ReportAssignmentId = assignmentId?.Trim();
        try
        {
            LastSubmission = await _submissions.RetryAsync(submissionId, cancellationToken);
            ReportAssignmentId = LastSubmission.Submission.AssignmentId;
        }
        catch (ApiException exception)
        {
            ShowError(exception);
        }

        await LoadReportsAsync(cancellationToken);
        return Page();
    }

    private async Task LoadReportsAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ReportAssignmentId))
        {
            return;
        }
        try
        {
            Summary = await _submissions.GetAssignmentAsync(ReportAssignmentId, cancellationToken);
        }
        catch (ApiException exception)
        {
            SummaryError = exception.Message;
        }
    }

    private void ShowError(ApiException exception)
    {
        ErrorMessage = exception.Message;
        ErrorStatus = exception.StatusCode;

        if (exception.Extensions.TryGetValue("submissionId", out object? submissionValue))
        {
            if (Guid.TryParse(submissionValue?.ToString(), out Guid id))
            {
                RetrySubmissionId = id;
            }
        }
        if (exception.Extensions.TryGetValue("artifactId", out object? artifactValue))
        {
            if (Guid.TryParse(artifactValue?.ToString(), out Guid id))
            {
                SavedArtifactId = id;
            }
        }
    }

    public string GetStatusClass(BuildReport? report)
    {
        if (report == null) return "pending";
        if (report.IsSuccessful) return "success";
        return "failed";
    }

    public string GetStatusLabel(BuildReport? report)
    {
        if (report == null) return "Ожидает проверки";
        if (report.IsSuccessful) return "Проверка пройдена";
        return "Проверка не пройдена";
    }
}
