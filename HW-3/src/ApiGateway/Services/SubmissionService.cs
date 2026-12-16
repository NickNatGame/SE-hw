using ApiGateway.Storage;
using VyshBuild.Contracts;
using VyshBuild.Infrastructure;

namespace ApiGateway.Services;

public class SubmissionService
{
    private readonly StoreClient _store;
    private readonly AnalysisClient _analysis;
    private readonly SubmissionStorage _submissions;

    public SubmissionService(StoreClient store, AnalysisClient analysis, SubmissionStorage submissions)
    {
        _store = store;
        _analysis = analysis;
        _submissions = submissions;
    }

    public async Task<SubmissionResponse> SubmitAsync(
        string studentId, string assignmentId, IFormFile file, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(studentId) || studentId.Length > 100)
        {
            throw new ApiException(400, "Укажите студента: от 1 до 100 символов.");
        }
        if (!AssignmentIdRules.IsValid(assignmentId))
        {
            throw new ApiException(400, "ID задания: от 1 до 100 символов, без слешей и управляющих символов; значения . и .. запрещены.");
        }
        if (file.Length > UploadPolicy.MaxFileSizeBytes)
        {
            throw new ApiException(413, "Размер файла не должен превышать 10 МиБ.");
        }

        string fileName = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ApiException(400, "Укажите корректное имя файла.");
        }
        foreach (char symbol in fileName)
        {
            if (char.IsControl(symbol))
            {
                throw new ApiException(400, "Укажите корректное имя файла.");
            }
        }

        using Stream content = file.OpenReadStream();
        Artifact artifact = await _store.UploadAsync(content, fileName, cancellationToken);
        Submission submission = new Submission(Guid.NewGuid(), studentId.Trim(), assignmentId.Trim(),
            artifact.Id, DateTimeOffset.UtcNow);

        try
        {
            await _submissions.SaveAsync(submission, cancellationToken);
        }
        catch (IOException)
        {
            throw CreateStorageError(artifact.Id);
        }
        catch (UnauthorizedAccessException)
        {
            throw CreateStorageError(artifact.Id);
        }

        return await AnalyzeAsync(submission, cancellationToken);
    }

    public async Task<SubmissionResponse> RetryAsync(Guid id, CancellationToken cancellationToken)
    {
        Submission submission = await FindSubmissionAsync(id, cancellationToken);
        return await AnalyzeAsync(submission, cancellationToken);
    }

    public async Task<SubmissionResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        Submission submission = await FindSubmissionAsync(id, cancellationToken);
        BuildReport? report = null;
        try
        {
            report = await _analysis.GetReportAsync(id, cancellationToken);
        }
        catch (ApiException exception)
        {
            if (exception.StatusCode != 404)
            {
                throw;
            }
        }
        return new SubmissionResponse(submission, report);
    }

    public async Task<AssignmentReportsResponse> GetAssignmentAsync(string id, CancellationToken cancellationToken)
    {
        if (!AssignmentIdRules.IsValid(id))
        {
            throw new ApiException(400, "Некорректный ID задания.");
        }
        List<Submission> allSubmissions = await _submissions.GetAllAsync(cancellationToken);
        AssignmentReportsResponse completed = await _analysis.GetAssignmentAsync(id, cancellationToken);
        List<SubmissionResponse> result = new List<SubmissionResponse>();
        int successful = 0;
        int failed = 0;
        int pending = 0;

        foreach (Submission submission in allSubmissions)
        {
            if (submission.AssignmentId != id)
            {
                continue;
            }

            BuildReport? report = null;
            foreach (SubmissionResponse item in completed.Reports)
            {
                if (item.Submission.Id == submission.Id)
                {
                    report = item.Report;
                    break;
                }
            }

            if (report == null)
            {
                pending++;
            }
            else if (report.IsSuccessful)
            {
                successful++;
            }
            else
            {
                failed++;
            }
            result.Add(new SubmissionResponse(submission, report));
        }

        result.Sort((first, second) => first.Submission.SubmittedAt.CompareTo(second.Submission.SubmittedAt));
        return new AssignmentReportsResponse(id, result.Count, successful, failed, pending, result);
    }

    private async Task<Submission> FindSubmissionAsync(Guid id, CancellationToken cancellationToken)
    {
        Submission? submission = await _submissions.GetAsync(id, cancellationToken);
        if (submission == null)
        {
            throw new ApiException(404, "Сдача не найдена.");
        }
        return submission;
    }

    private async Task<SubmissionResponse> AnalyzeAsync(Submission submission, CancellationToken cancellationToken)
    {
        try
        {
            BuildReport report = await _analysis.AnalyzeAsync(submission, cancellationToken);
            return new SubmissionResponse(submission, report);
        }
        catch (ApiException exception)
        {
            exception.Extensions["submissionId"] = submission.Id;
            exception.Extensions["artifactId"] = submission.ArtifactId;
            throw;
        }
    }

    private ApiException CreateStorageError(Guid artifactId)
    {
        ApiException error = new ApiException(503, "Файл сохранён, но записать сдачу не удалось.");
        error.Extensions["artifactId"] = artifactId;
        return error;
    }
}
