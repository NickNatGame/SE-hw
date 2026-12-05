namespace VyshBuild.Contracts;

public class AssignmentReportsResponse
{
    public string AssignmentId { get; }
    public int Total { get; }
    public int Successful { get; }
    public int Failed { get; }
    public int Pending { get; }
    public List<SubmissionResponse> Reports { get; }

    public AssignmentReportsResponse(string assignmentId, int total, int successful, int failed, int pending, List<SubmissionResponse> reports)
    {
        AssignmentId = assignmentId;
        Total = total;
        Successful = successful;
        Failed = failed;
        Pending = pending;
        Reports = reports;
    }
}
