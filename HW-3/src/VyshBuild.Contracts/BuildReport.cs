namespace VyshBuild.Contracts;

public class BuildReport
{
    public Guid Id { get; }
    public Guid SubmissionId { get; }
    public BuildStatus Status { get; }
    public List<string> Details { get; }
    public DateTimeOffset CreatedAt { get; }

    public BuildReport(Guid id, Guid submissionId, BuildStatus status, List<string> details, DateTimeOffset createdAt)
    {
        Id = id;
        SubmissionId = submissionId;
        Status = status;
        Details = details;
        CreatedAt = createdAt;
    }

    public bool IsSuccessful
    {
        get { return Status == BuildStatus.Succeeded; }
    }
}
