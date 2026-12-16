using System.Net.Http.Json;
using VyshBuild.Contracts;

namespace VyshBuild.Infrastructure;

public class AnalysisClient
{
    private readonly HttpClient _client;

    public AnalysisClient(HttpClient client)
    {
        _client = client;
    }

    public async Task<BuildReport> AnalyzeAsync(Submission submission, CancellationToken cancellationToken)
    {
        AnalyzeRequest body = new AnalyzeRequest(submission);
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "analyses");
        request.Content = JsonContent.Create(body);
        using HttpResponseMessage response = await HttpHelper.SendAsync(_client, request, "Analysis", cancellationToken);
        return await HttpHelper.ReadJsonAsync<BuildReport>(response, cancellationToken);
    }

    public async Task<BuildReport> GetReportAsync(Guid id, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, $"reports/{id}");
        using HttpResponseMessage response = await HttpHelper.SendAsync(_client, request, "Analysis", cancellationToken);
        return await HttpHelper.ReadJsonAsync<BuildReport>(response, cancellationToken);
    }

    public async Task<AssignmentReportsResponse> GetAssignmentAsync(string assignmentId, CancellationToken cancellationToken)
    {
        string path = "assignments/" + Uri.EscapeDataString(assignmentId) + "/reports";
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, path);
        using HttpResponseMessage response = await HttpHelper.SendAsync(_client, request, "Analysis", cancellationToken);
        return await HttpHelper.ReadJsonAsync<AssignmentReportsResponse>(response, cancellationToken);
    }
}
