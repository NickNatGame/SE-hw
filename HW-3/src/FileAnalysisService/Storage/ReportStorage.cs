using System.Text.Json;
using VyshBuild.Contracts;

namespace FileAnalysisService.Storage;

public class ReportStorage
{
    private readonly string _rootPath;
    private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1);
    private readonly JsonSerializerOptions _jsonOptions;

    public ReportStorage(IConfiguration configuration, IHostEnvironment environment)
    {
        string path = configuration["Storage:RootPath"] ?? "data/reports";
        _rootPath = Path.GetFullPath(path, environment.ContentRootPath);
        _jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    public async Task<SubmissionResponse> SaveAsync(SubmissionResponse item, CancellationToken cancellationToken)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            SubmissionResponse? existing = await GetAsync(item.Submission.Id, cancellationToken);
            if (existing != null)
            {
                return existing;
            }
            return await SaveNewAsync(item, cancellationToken);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private async Task<SubmissionResponse> SaveNewAsync(SubmissionResponse item, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootPath);
        string path = GetPath(item.Submission.Id);
        string temporaryPath = Path.Combine(_rootPath, ".tmp-" + Guid.NewGuid());
        try
        {
            string json = JsonSerializer.Serialize(item, _jsonOptions);
            await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporaryPath, path);
                return item;
            }
            catch (IOException)
            {
                SubmissionResponse? saved = await GetAsync(item.Submission.Id, cancellationToken);
                if (saved == null)
                {
                    throw;
                }
                return saved;
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public async Task<SubmissionResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAsync(GetPath(id), cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public async Task<List<SubmissionResponse>> GetAllAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootPath);
        List<SubmissionResponse> result = new List<SubmissionResponse>();
        foreach (string path in Directory.GetFiles(_rootPath, "*.json"))
        {
            SubmissionResponse item = await ReadAsync(path, cancellationToken);
            result.Add(item);
        }
        return result;
    }

    private async Task<SubmissionResponse> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        SubmissionResponse? result = await JsonSerializer.DeserializeAsync<SubmissionResponse>(stream, _jsonOptions, cancellationToken);
        if (result == null)
        {
            throw new InvalidDataException("Повреждена сохранённая запись.");
        }
        return result;
    }

    private string GetPath(Guid id)
    {
        return Path.Combine(_rootPath, id.ToString("N") + ".json");
    }
}
