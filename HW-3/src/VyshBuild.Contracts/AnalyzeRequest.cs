namespace VyshBuild.Contracts;

public class AnalyzeRequest
{
    public Submission Submission { get; }

    public AnalyzeRequest(Submission submission)
    {
        Submission = submission;
    }
}
