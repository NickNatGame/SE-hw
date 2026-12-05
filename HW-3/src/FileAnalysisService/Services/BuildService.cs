using FileAnalysisService.Storage;
using VyshBuild.Contracts;
using VyshBuild.Infrastructure;

namespace FileAnalysisService.Services;

public class BuildService
{
    private readonly StoreClient _store;
    private readonly ReportStorage _reports;

    public BuildService(StoreClient store, ReportStorage reports)
    {
        _store = store;
        _reports = reports;
    }

    public async Task<BuildReport> AnalyzeAsync(Submission submission, CancellationToken cancellationToken)
    {
        SubmissionResponse? existing = await _reports.GetAsync(submission.Id, cancellationToken);
        if (existing != null)
        {
            return GetSavedReport(existing, submission);
        }

        ArtifactFile file = await _store.DownloadAsync(submission.ArtifactId, cancellationToken);
        BuildStatus status;
        List<string> details = new List<string>();
        if (file.Content.Length > 0)
        {
            status = BuildStatus.Succeeded;
            details.Add($"Файл не пустой: {file.Content.Length} байт. Эвристическая проверка пройдена.");
        }
        else
        {
            status = BuildStatus.Failed;
            details.Add("Файл пустой. Эвристическая проверка не пройдена.");
        }

        BuildReport report = new BuildReport(submission.Id, submission.Id, status, details, DateTimeOffset.UtcNow);
        SubmissionResponse item = new SubmissionResponse(submission, report);
        SubmissionResponse saved = await _reports.SaveAsync(item, cancellationToken);
        return GetSavedReport(saved, submission);
    }

    public async Task<AssignmentReportsResponse> GetAssignmentAsync(string id, CancellationToken cancellationToken)
    {
        List<SubmissionResponse> allReports = await _reports.GetAllAsync(cancellationToken);
        List<SubmissionResponse> result = new List<SubmissionResponse>();
        int successful = 0;
        int failed = 0;
        foreach (SubmissionResponse item in allReports)
        {
            if (item.Submission.AssignmentId != id)
            {
                continue;
            }
            if (item.Report == null)
            {
                throw new InvalidDataException("Сохранённая проверка не содержит отчёт.");
            }
            if (item.Report.IsSuccessful)
            {
                successful++;
            }
            else
            {
                failed++;
            }
            result.Add(item);
        }

        result.Sort((first, second) => first.Submission.SubmittedAt.CompareTo(second.Submission.SubmittedAt));
        return new AssignmentReportsResponse(id, result.Count, successful, failed, 0, result);
    }

    private bool HasSameData(Submission first, Submission second)
    {
        return first.Id == second.Id
            && first.StudentId == second.StudentId
            && first.AssignmentId == second.AssignmentId
            && first.ArtifactId == second.ArtifactId
            && first.SubmittedAt == second.SubmittedAt;
    }

    private BuildReport GetSavedReport(SubmissionResponse item, Submission submission)
    {
        if (!HasSameData(item.Submission, submission))
        {
            throw new ApiException(409, "Этот ID сдачи уже связан с другими данными.");
        }
        if (item.Report == null)
        {
            throw new InvalidDataException("Сохранённая проверка не содержит отчёт.");
        }
        return item.Report;
    }
}
