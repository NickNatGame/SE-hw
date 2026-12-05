using System.Diagnostics;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;


namespace EndToEnd.Tests;

public sealed class FullFlowTests : IAsyncLifetime
{
    private static readonly string Root = FindRoot();
    private readonly string data = Path.Combine(Path.GetTempPath(), "vyshbuild-e2e-" + Guid.NewGuid().ToString("N"));
    private readonly List<Process> processes = new();
    private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(25) };
    private string store = "", analysis = "", gateway = "";
    private readonly string assignment = "HW-" + Guid.NewGuid().ToString("N");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VyshBuild.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Solution not found");
    }
    private static int Port()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port;
    }
    private async Task<string> Start(string name, string folder, params (string, string)[] settings) => await StartAt(name, folder, null, settings);
    private async Task<string> StartAt(string name, string folder, string? existingAddress, params (string, string)[] settings)
    {
        string address = existingAddress ?? $"http://127.0.0.1:{Port()}";
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        string project = Path.Combine(Root, "src", name);
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = project, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(project, "bin", configuration, "net8.0", name + ".dll"));
        start.ArgumentList.Add("--urls"); start.ArgumentList.Add(address);
        start.Environment["Storage__RootPath"] = Path.Combine(data, folder);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        foreach (var (key, value) in settings) start.Environment[key] = value;
        var p = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + name);
        var logs = new ConcurrentQueue<string>();
        void Capture(object sender, DataReceivedEventArgs args)
        {
            if (args.Data == null) return;
            logs.Enqueue(args.Data);
            while (logs.Count > 100) logs.TryDequeue(out _);
        }
        p.OutputDataReceived += Capture;
        p.ErrorDataReceived += Capture;
        p.BeginOutputReadLine(); p.BeginErrorReadLine(); processes.Add(p);
        for (int i = 0; i < 300; i++)
        {
            if (p.HasExited) throw new InvalidOperationException(name + " exited:\n" + string.Join("\n", logs));
            try
            {
                using var readyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                using var health = await client.GetAsync(address + "/health", readyTimeout.Token);
                if (health.IsSuccessStatusCode) return address;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) { }
            await Task.Delay(100);
        }
        throw new TimeoutException(name + " did not start:\n" + string.Join("\n", logs));
    }
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(data);
        try
        {
            store = await Start("FileStoringService", "artifacts");
            analysis = await Start("FileAnalysisService", "reports", ("Services__StoreUrl", store));
            gateway = await Start("ApiGateway", "submissions", ("Services__StoreUrl", store), ("Services__AnalysisUrl", analysis));
        }
        catch { await DisposeAsync(); throw; }
    }
    public Task DisposeAsync()
    {
        foreach (var p in processes.AsEnumerable().Reverse()) { if (!p.HasExited) { p.Kill(true); p.WaitForExit(); } p.Dispose(); }
        processes.Clear(); client.Dispose(); if (Directory.Exists(data)) Directory.Delete(data, true); return Task.CompletedTask;
    }
    private async Task<(HttpResponseMessage, JsonNode)> Upload(byte[]? bytes, string? student = "student")
    {
        using var form = new MultipartFormDataContent();
        if (student != null) form.Add(new StringContent(student), "studentId");
        form.Add(new StringContent(assignment), "assignmentId");
        if (bytes != null) form.Add(new ByteArrayContent(bytes), "file", "work.txt");
        var response = await client.PostAsync(gateway + "/submissions", form);
        return (response, (await response.Content.ReadFromJsonAsync<JsonNode>())!);
    }
    [Theory]
    [InlineData("source", "Succeeded")]
    [InlineData("", "Failed")]
    public async Task Submission_ProducesExpectedReport(string content, string status)
    {
        var (response, result) = await Upload(System.Text.Encoding.UTF8.GetBytes(content));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); Assert.Equal(status, result["report"]!["status"]!.ToString());
        Assert.Equal(status == "Succeeded", (bool)result["report"]!["isSuccessful"]!);
        Assert.Equal(result["submission"]!["id"]!.ToString(), result["report"]!["submissionId"]!.ToString());
        Assert.Contains("/submissions/", response.Headers.Location!.ToString());
        var report = await client.GetFromJsonAsync<JsonNode>(gateway + "/reports/" + result["report"]!["id"]);
        Assert.True(JsonNode.DeepEquals(result["report"], report));
        var bytes = await client.GetByteArrayAsync(gateway + "/artifacts/" + result["submission"]!["artifactId"] + "/content");
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(content), bytes);
        var summary = await client.GetFromJsonAsync<JsonNode>(gateway + "/assignments/" + assignment + "/reports");
        Assert.Equal(1, (int)summary!["total"]!);
        Assert.Equal(1, (int)summary[status == "Succeeded" ? "successful" : "failed"]!);
    }
    [Fact]
    public async Task MissingStudent_ReturnsBadRequest()
    {
        foreach (var (bytes, student) in new (byte[]?, string?)[] { (new byte[] { 1 }, null), (new byte[] { 1 }, "   "), (null, "s") })
        {
            var (response, _) = await Upload(bytes, student);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(0, (int)(await Summary())["total"]!);
    }
    [Fact]
    public async Task Retry_ReturnsSameReport()
    {
        var (_, original) = await Upload(new byte[] { 1 });
        var retry = await client.PostAsync(gateway + "/submissions/" + original["submission"]!["id"] + "/analyze", null);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var result = await retry.Content.ReadFromJsonAsync<JsonNode>();
        Assert.True(JsonNode.DeepEquals(original["report"], result!["report"]));
    }
    [Fact]
    public async Task MissingSubmission_ReturnsNotFound()
    {
        foreach (string path in new[] { "/submissions/" + Guid.NewGuid(), "/reports/" + Guid.NewGuid(), "/artifacts/" + Guid.NewGuid() + "/content" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(gateway + path)).StatusCode);
        Assert.Equal(0, (int)(await Summary())["total"]!);
    }
    [Fact]
    public async Task Swagger_IsAvailableForAllServices()
    {
        foreach (var (address, path) in new[] { (store, "/artifacts"), (analysis, "/analyses"), (gateway, "/submissions") })
        {
            var spec = await client.GetFromJsonAsync<JsonNode>(address + "/swagger/v1/swagger.json");
            Assert.NotNull(spec!["paths"]![path]);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(address + "/swagger/index.html")).StatusCode);
        }
        string page = await client.GetStringAsync(gateway + "/");
        Assert.Contains("ВышBuild", WebUtility.HtmlDecode(page)); Assert.DoesNotContain("<script", page);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(gateway + "/app.js")).StatusCode);
    }
    [Fact]
    public async Task OversizedFile_IsRejected()
    {
        var (response, _) = await Upload(new byte[10 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, (int)(await Summary())["total"]!);
    }
    [Fact]
    public async Task ParallelSubmissions_AreIndependent()
    {
        var results = await Task.WhenAll(Upload(new byte[] { 1 }), Upload(new byte[] { 2 }), Upload(Array.Empty<byte>()));
        Assert.All(results, result => Assert.Equal(HttpStatusCode.Created, result.Item1.StatusCode));
        Assert.Equal(3, results.Select(result => result.Item2["submission"]!["id"]!.ToString()).Distinct().Count());
        var summary = await client.GetFromJsonAsync<JsonNode>(gateway + "/assignments/" + assignment + "/reports");
        Assert.Equal(3, (int)summary!["total"]!); Assert.Equal(2, (int)summary["successful"]!); Assert.Equal(1, (int)summary["failed"]!);
    }
    [Fact]
    public async Task WebPage_RequiresAntiforgeryToken()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("student"), "StudentId"); form.Add(new StringContent(assignment), "UploadAssignmentId");
        form.Add(new ByteArrayContent(new byte[] { 1 }), "UploadedFile", "work.txt");
        var response = await client.PostAsync(gateway + "/?handler=Upload", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (int)(await Summary())["total"]!);
    }
    [Theory]
    [InlineData("HW/3")]
    [InlineData("HW\\3")]
    [InlineData(".")]
    [InlineData("HW\n3")]
    [InlineData("..")]
    public async Task InvalidAssignment_IsRejected(string id)
    {
        using var form = new MultipartFormDataContent(); form.Add(new StringContent("student"), "studentId");
        form.Add(new StringContent(id), "assignmentId"); form.Add(new ByteArrayContent(new byte[] { 1 }), "file", "work.txt");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(gateway + "/submissions", form)).StatusCode);
    }

    private void Stop(int index)
    {
        var p = processes[index]; if (!p.HasExited) { p.Kill(true); p.WaitForExit(); }
    }
    private async Task RestartStore() => await StartAt("FileStoringService", "artifacts", store);
    private async Task RestartAnalysis() => await StartAt("FileAnalysisService", "reports", analysis, ("Services__StoreUrl", store));
    private async Task RestartGateway() => await StartAt("ApiGateway", "submissions", gateway, ("Services__StoreUrl", store), ("Services__AnalysisUrl", analysis));
    private async Task<JsonNode> Summary() => (await client.GetFromJsonAsync<JsonNode>(gateway + "/assignments/" + Uri.EscapeDataString(assignment) + "/reports"))!;

    [Fact]
    public async Task StoreUnavailable_Returns503AndCreatesNoSubmission()
    {
        Stop(0);
        var (response, error) = await Upload(new byte[] { 1 });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("Store", error["title"]!.ToString());
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        await RestartStore(); Assert.Equal(0, (int)(await Summary())["total"]!);
    }
    [Fact]
    public async Task AnalysisUnavailable_PreservesSubmissionAndRetryRecovers()
    {
        Stop(1);
        var (response, error) = await Upload(new byte[] { 1 });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.NotNull(error["submissionId"]); Assert.NotNull(error["artifactId"]);
        await RestartAnalysis();
        Assert.Equal(1, (int)(await Summary())["pending"]!);
        var pending = await client.GetFromJsonAsync<JsonNode>(gateway + "/submissions/" + error["submissionId"]);
        Assert.Null(pending!["report"]);
        var retry = await client.PostAsync(gateway + "/submissions/" + error["submissionId"] + "/analyze", null);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var recovered = await retry.Content.ReadFromJsonAsync<JsonNode>(); Assert.True((bool)recovered!["report"]!["isSuccessful"]!);
        Assert.Equal(0, (int)(await Summary())["pending"]!);
    }
    [Fact]
    public async Task RestartAll_PreservesSubmissionReportAndFile()
    {
        var (_, original) = await Upload(new byte[] { 1, 2, 3 });
        Stop(2); Stop(1); Stop(0);
        await RestartStore(); await RestartAnalysis(); await RestartGateway();
        var restored = await client.GetFromJsonAsync<JsonNode>(gateway + "/submissions/" + original["submission"]!["id"]);
        Assert.True(JsonNode.DeepEquals(original, restored)); Assert.Equal(1, (int)(await Summary())["total"]!);
        Assert.Equal(new byte[] { 1, 2, 3 }, await client.GetByteArrayAsync(gateway + "/artifacts/" + original["submission"]!["artifactId"] + "/content"));
    }
    [Fact]
    public async Task MissingArtifact_DoesNotSaveReport()
    {
        Guid id = Guid.NewGuid();
        var payload = new { submission = new { id, studentId = "s", assignmentId = assignment, artifactId = Guid.NewGuid(), submittedAt = DateTimeOffset.UtcNow } };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(analysis + "/analyses", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(analysis + "/reports/" + id)).StatusCode);
    }
    [Fact]
    public async Task ParallelAnalysis_ReturnsOneReport_AndConflictingDataIsRejected()
    {
        using var form = new MultipartFormDataContent(); form.Add(new ByteArrayContent(new byte[] { 1 }), "file", "work.txt");
        var upload = await client.PostAsync(store + "/artifacts", form); var artifact = await upload.Content.ReadFromJsonAsync<JsonNode>();
        Guid id = Guid.NewGuid(); var submitted = DateTimeOffset.UtcNow;
        object Payload(string student) => new { submission = new { id, studentId = student, assignmentId = assignment, artifactId = artifact!["id"]!.ToString(), submittedAt = submitted } };
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync(analysis + "/analyses", Payload("s"))));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var reports = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<JsonNode>()));
        Assert.All(reports, report => Assert.True(JsonNode.DeepEquals(reports[0], report), $"first: {reports[0]} actual: {report}"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(analysis + "/analyses", Payload("different"))).StatusCode);
        Assert.True(JsonNode.DeepEquals(reports[0], await client.GetFromJsonAsync<JsonNode>(analysis + "/reports/" + id)));
    }
    [Theory]
    [InlineData("ДЗ-3")]
    [InlineData("HW 3")]
    [InlineData("HW%2F3")]
    public async Task ValidAssignment_HandlesUrlEncoding(string value)
    {
        string id = value + Guid.NewGuid().ToString("N");
        using var form = new MultipartFormDataContent(); form.Add(new StringContent("s"), "studentId"); form.Add(new StringContent(id), "assignmentId"); form.Add(new ByteArrayContent(new byte[] { 1 }), "file", "work.txt");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(gateway + "/submissions", form)).StatusCode);
        var summary = await client.GetFromJsonAsync<JsonNode>(gateway + "/assignments/" + Uri.EscapeDataString(id) + "/reports"); Assert.Equal(1, (int)summary!["total"]!);
    }
    private async Task<(HttpClient browser, string token)> Browser()
    {
        var browser = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() });
        string page = await browser.GetStringAsync(gateway + "/");
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        return (browser, Input(page, "__RequestVerificationToken"));
    }
    private static string Input(string page, string name)
    {
        foreach (Match tag in Regex.Matches(page, "<input[^>]*>", RegexOptions.IgnoreCase))
        {
            var attrs = Regex.Matches(tag.Value, "([\\w-]+)=\"([^\"]*)\"").Cast<Match>().ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value), StringComparer.OrdinalIgnoreCase);
            if (attrs.TryGetValue("name", out string? n) && n == name) return attrs.GetValueOrDefault("value", "");
        }
        throw new InvalidOperationException("Missing input " + name);
    }
    private async Task<string> BrowserUpload(HttpClient browser, string token, byte[]? content, string student = "student")
    {
        using var form = new MultipartFormDataContent(); form.Add(new StringContent(student), "StudentId"); form.Add(new StringContent(assignment), "UploadAssignmentId"); form.Add(new StringContent(token), "__RequestVerificationToken");
        if (content != null) form.Add(new ByteArrayContent(content), "UploadedFile", "work.txt");
        var response = await browser.PostAsync(gateway + "/?handler=Upload", form); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
    [Fact]
    public async Task HtmlForms_UploadAndRenderAndValidate()
    {
        var (browser, token) = await Browser(); using (browser)
        {
            Assert.Contains("Проверка пройдена", WebUtility.HtmlDecode(await BrowserUpload(browser, token, new byte[] { 1 })));
            Assert.Contains("Проверка не пройдена", WebUtility.HtmlDecode(await BrowserUpload(browser, token, Array.Empty<byte>())));
            Assert.Contains("Всего: 2", WebUtility.HtmlDecode(await browser.GetStringAsync(gateway + "/?assignmentId=" + assignment)));
            Assert.Contains("role=\"alert\"", await BrowserUpload(browser, token, null));
            Assert.Contains("role=\"alert\"", await BrowserUpload(browser, token, new byte[] { 1 }, "   "));
            Assert.Equal(2, (int)(await Summary())["total"]!);
        }
    }
    [Fact]
    public async Task HtmlForms_EncodeUserInput()
    {
        var (browser, token) = await Browser(); using (browser)
        {
            string value = "<script>alert(\"test\")</script>"; string page = await BrowserUpload(browser, token, new byte[] { 1 }, value);
            Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase); Assert.Contains(value, WebUtility.HtmlDecode(page));
        }
    }
    [Fact]
    public async Task HtmlRetry_RecoversAfterAnalysisOutage()
    {
        var (browser, token) = await Browser(); using (browser)
        {
            Stop(1); string page = await BrowserUpload(browser, token, new byte[] { 1 });
            Assert.Contains("Сдача сохранена:", WebUtility.HtmlDecode(page)); string id = Input(page, "submissionId");
            await RestartAnalysis();
            using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Input(page, "__RequestVerificationToken"), ["submissionId"] = id, ["assignmentId"] = assignment });
            var response = await browser.PostAsync(gateway + "/?handler=Retry", form); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Проверка пройдена", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync())); Assert.Equal(0, (int)(await Summary())["pending"]!);
        }
    }

    [Fact]
    public async Task SlowAnalysis_ReturnsTimeoutAndRecoveryIds()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancel = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            try
            {
                using var connection = await listener.AcceptTcpClientAsync(cancel.Token);
                await Task.Delay(TimeSpan.FromSeconds(4), cancel.Token);
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        });
        try
        {
            string alternate = await Start("ApiGateway", "timeout-submissions", ("Services__StoreUrl", store), ("Services__AnalysisUrl", $"http://127.0.0.1:{port}"), ("Services__TimeoutSeconds", "1"));
            using var form = new MultipartFormDataContent(); form.Add(new StringContent("student"), "studentId"); form.Add(new StringContent(assignment), "assignmentId"); form.Add(new ByteArrayContent(new byte[] { 1 }), "file", "work.txt");
            var response = await client.PostAsync(alternate + "/submissions", form); var error = await response.Content.ReadFromJsonAsync<JsonNode>();
            Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode); Assert.NotNull(error!["submissionId"]); Assert.NotNull(error["artifactId"]);
        }
        finally { cancel.Cancel(); listener.Stop(); await server; }
    }

}
