using System.Text.Json;
using VyshBuild.Contracts;

namespace ApiGateway.Storage;

public class SubmissionStorage
{
    private readonly string _rootPath;
    private readonly JsonSerializerOptions _jsonOptions;

    public SubmissionStorage(IConfiguration configuration, IHostEnvironment environment)
    {
        string path = configuration["Storage:RootPath"] ?? "data/submissions";
        _rootPath = Path.GetFullPath(path, environment.ContentRootPath);
        _jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    public async Task SaveAsync(Submission submission, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootPath);
        string path = GetPath(submission.Id);
        string temporaryPath = Path.Combine(_rootPath, ".tmp-" + Guid.NewGuid());
        try
        {
            string json = JsonSerializer.Serialize(submission, _jsonOptions);
            await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public async Task<Submission?> GetAsync(Guid id, CancellationToken cancellationToken)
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

    public async Task<List<Submission>> GetAllAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_rootPath);
        List<Submission> result = new List<Submission>();
        foreach (string path in Directory.GetFiles(_rootPath, "*.json"))
        {
            Submission submission = await ReadAsync(path, cancellationToken);
            result.Add(submission);
        }
        return result;
    }

    private async Task<Submission> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        Submission? result = await JsonSerializer.DeserializeAsync<Submission>(stream, _jsonOptions, cancellationToken);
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
