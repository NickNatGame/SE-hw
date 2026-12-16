using System.Net;
using System.Net.Http.Json;
using FileStoringService.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using VyshBuild.Contracts;

namespace FileStoringService.Tests;

public sealed class ArtifactApiTests : IDisposable
{
    private readonly string rootPath = Path.Combine(Path.GetTempPath(), $"vyshbuild-tests-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;

    public ArtifactApiTests()
    {
        factory = CreateFactory();
        client = factory.CreateClient();
    }

    [Fact]
    public async Task Upload_MetadataAndDownload_ReturnOriginalBytesAndFileName()
    {
        byte[] bytes = new byte[] { 0, 1, 2, 127, 128, 255 };
        using var form = CreateForm(bytes, "homework.zip");
        using HttpResponseMessage upload = await client.PostAsync("/artifacts", form);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Artifact artifact = (await upload.Content.ReadFromJsonAsync<Artifact>())!;
        Assert.NotEqual(Guid.Empty, artifact.Id);
        Assert.Equal("homework.zip", artifact.FileName);
        Assert.Equal(bytes.Length, artifact.SizeBytes);
        Assert.True(artifact.UploadedAt <= DateTimeOffset.UtcNow);

        Artifact? metadata = await client.GetFromJsonAsync<Artifact>(upload.Headers.Location);
        CheckArtifact(artifact, metadata);

        using HttpResponseMessage download = await client.GetAsync($"/artifacts/{artifact.Id}/content");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        Assert.Contains("homework.zip", download.Content.Headers.ContentDisposition?.ToString());
    }

    [Fact]
    public async Task EmptyFile_IsStoredForFutureAnalysis()
    {
        using var form = CreateForm(new byte[] {  }, "empty.zip");
        using HttpResponseMessage response = await client.PostAsync("/artifacts", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Artifact artifact = (await response.Content.ReadFromJsonAsync<Artifact>())!;
        Assert.Equal(0, artifact.SizeBytes);
        Assert.Empty(await client.GetByteArrayAsync($"/artifacts/{artifact.Id}/content"));
    }

    [Fact]
    public async Task MissingFile_ReturnsBadRequest()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("no file"), "description");

        using HttpResponseMessage response = await client.PostAsync("/artifacts", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(UploadLimits.MaxFileSizeBytes + 1)]
    [InlineData(UploadLimits.MaxFileSizeBytes)]
    public async Task Upload_EnforcesSizeBoundary(long length)
    {
        using var form = CreateForm(new byte[(int)length], "large.zip");
        using HttpResponseMessage response = await client.PostAsync("/artifacts", form);

        if (length > UploadLimits.MaxFileSizeBytes)
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Empty(Directory.GetDirectories(rootPath));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Artifact artifact = (await response.Content.ReadFromJsonAsync<Artifact>())!;
            Assert.Equal(length, artifact.SizeBytes);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("/content")]
    public async Task UnknownArtifact_ReturnsNotFound(string suffix)
    {
        using HttpResponseMessage response = await client.GetAsync($"/artifacts/{Guid.NewGuid()}{suffix}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SameFileName_ProducesIndependentArtifacts()
    {
        using var firstForm = CreateForm(new byte[] { 1 }, "same.zip");
        using var secondForm = CreateForm(new byte[] { 2 }, "same.zip");
        HttpResponseMessage[] responses = await Task.WhenAll(
            client.PostAsync("/artifacts", firstForm), client.PostAsync("/artifacts", secondForm));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            Artifact first = (await responses[0].Content.ReadFromJsonAsync<Artifact>())!;
            Artifact second = (await responses[1].Content.ReadFromJsonAsync<Artifact>())!;

            Assert.NotEqual(first.Id, second.Id);
            Assert.Equal(new byte[] { 1 }, await client.GetByteArrayAsync($"/artifacts/{first.Id}/content"));
            Assert.Equal(new byte[] { 2 }, await client.GetByteArrayAsync($"/artifacts/{second.Id}/content"));
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("../../homework.zip")]
    [InlineData("C:\\student\\homework.zip")]
    public async Task ClientPath_IsRemovedFromFileName(string fileName)
    {
        using var form = CreateForm(new byte[] { 42 }, fileName);
        using HttpResponseMessage response = await client.PostAsync("/artifacts", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Artifact artifact = (await response.Content.ReadFromJsonAsync<Artifact>())!;
        Assert.Equal("homework.zip", artifact.FileName);
        Assert.True(File.Exists(Path.Combine(rootPath, artifact.Id.ToString("N"), "content")));
    }

    [Fact]
    public async Task Restart_PreservesMetadataAndBytes()
    {
        using var form = CreateForm(new byte[] { 10, 20, 30 }, "persistent.zip");
        using HttpResponseMessage response = await client.PostAsync("/artifacts", form);
        Artifact artifact = (await response.Content.ReadFromJsonAsync<Artifact>())!;
        client.Dispose();
        await factory.DisposeAsync();

        await using var restartedFactory = CreateFactory();
        using HttpClient restartedClient = restartedFactory.CreateClient();

        CheckArtifact(artifact, await restartedClient.GetFromJsonAsync<Artifact>($"/artifacts/{artifact.Id}"));
        Assert.Equal(new byte[] { 10, 20, 30 },
            await restartedClient.GetByteArrayAsync($"/artifacts/{artifact.Id}/content"));
    }

    [Fact]
    public async Task InterruptedCopy_DoesNotPublishArtifactOrLeaveTemporaryFiles()
    {
        IArtifactStore store = factory.Services.GetRequiredService<IArtifactStore>();
        using FailingReadStream content = new FailingReadStream();

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(content, "broken.zip", default));

        Assert.Empty(Directory.GetFileSystemEntries(rootPath));
    }

    [Fact]
    public async Task StorageUnavailable_ReturnsServiceUnavailableWithoutInternalPath()
    {
        _ = factory.Services.GetRequiredService<IArtifactStore>();
        Directory.Delete(rootPath);
        await File.WriteAllTextAsync(rootPath, "This path is now a file.");
        try
        {
            using var form = CreateForm(new byte[] { 1 }, "homework.zip");
            using HttpResponseMessage response = await client.PostAsync("/artifacts", form);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain(rootPath, await response.Content.ReadAsStringAsync());
        }
        finally
        {
            File.Delete(rootPath);
        }
    }

    private WebApplicationFactory<Program> CreateFactory()
    {
        WebApplicationFactory<Program> application = new WebApplicationFactory<Program>();
        return application.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<StorageOptions>(options => options.RootPath = rootPath);
            });
        });
    }

    private static void CheckArtifact(Artifact expected, Artifact? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.FileName, actual.FileName);
        Assert.Equal(expected.SizeBytes, actual.SizeBytes);
        Assert.Equal(expected.UploadedAt, actual.UploadedAt);
    }

    private static MultipartFormDataContent CreateForm(byte[] bytes, string fileName)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", fileName);
        return form;
    }

    public void Dispose()
    {
        client.Dispose();
        factory.Dispose();
        if (Directory.Exists(rootPath))
        {
            Directory.Delete(rootPath, recursive: true);
        }
    }

    private class FailingReadStream : MemoryStream
    {
        private int readCount;

        public FailingReadStream() : base(new byte[] { 1, 2, 3 })
        {
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            readCount++;
            if (readCount == 1)
            {
                return base.ReadAsync(buffer, cancellationToken);
            }
            throw new IOException("The upload was interrupted.");
        }
    }
}
