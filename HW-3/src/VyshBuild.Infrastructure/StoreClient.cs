using VyshBuild.Contracts;

namespace VyshBuild.Infrastructure;

public class StoreClient
{
    private readonly HttpClient _client;

    public StoreClient(HttpClient client)
    {
        _client = client;
    }

    public async Task<Artifact> UploadAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        using MultipartFormDataContent form = new MultipartFormDataContent();
        form.Add(new StreamContent(content), "file", fileName);

        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "artifacts");
        request.Content = form;
        using HttpResponseMessage response = await HttpHelper.SendAsync(_client, request, "Store", cancellationToken);
        return await HttpHelper.ReadJsonAsync<Artifact>(response, cancellationToken);
    }

    public async Task<ArtifactFile> DownloadAsync(Guid id, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, $"artifacts/{id}/content");
        using HttpResponseMessage response = await HttpHelper.SendAsync(_client, request, "Store", cancellationToken);

        string? fileName = response.Content.Headers.ContentDisposition?.FileNameStar;
        if (string.IsNullOrEmpty(fileName))
        {
            fileName = response.Content.Headers.ContentDisposition?.FileName;
            fileName = fileName?.Trim('"');
        }
        if (string.IsNullOrEmpty(fileName))
        {
            fileName = id + ".bin";
        }

        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new ArtifactFile(bytes, fileName);
    }
}
