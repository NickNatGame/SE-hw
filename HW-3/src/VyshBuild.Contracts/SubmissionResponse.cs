namespace VyshBuild.Contracts;

public class SubmissionResponse
{
    public Submission Submission { get; }
    public BuildReport? Report { get; }

    public SubmissionResponse(Submission submission, BuildReport? report)
    {
        Submission = submission;
        Report = report;
    }
}
