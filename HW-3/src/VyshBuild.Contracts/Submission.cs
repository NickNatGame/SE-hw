namespace VyshBuild.Contracts;

public class Submission
{
    public Guid Id { get; }
    public string StudentId { get; }
    public string AssignmentId { get; }
    public Guid ArtifactId { get; }
    public DateTimeOffset SubmittedAt { get; }

    public Submission(Guid id, string studentId, string assignmentId, Guid artifactId, DateTimeOffset submittedAt)
    {
        Id = id;
        StudentId = studentId;
        AssignmentId = assignmentId;
        ArtifactId = artifactId;
        SubmittedAt = submittedAt;
    }
}
