using System.Text.Json;
using Microsoft.Extensions.Options;
using VyshBuild.Contracts;

namespace FileStoringService.Storage;

public class LocalArtifactStore : IArtifactStore
{
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private readonly string _rootPath;
    private readonly ILogger<LocalArtifactStore> _logger;

    public LocalArtifactStore(
        IOptions<StorageOptions> options,
        IHostEnvironment environment,
        ILogger<LocalArtifactStore> logger)
    {
        _rootPath = Path.GetFullPath(options.Value.RootPath, environment.ContentRootPath);
        _logger = logger;
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<Artifact> SaveAsync(
        Stream content, string fileName, CancellationToken cancellationToken)
    {
        fileName = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("Укажите корректное имя файла.", nameof(fileName));
        }

        foreach (char symbol in fileName)
        {
            if (char.IsControl(symbol))
            {
                throw new ArgumentException("Укажите корректное имя файла.", nameof(fileName));
            }
        }

        Guid id = Guid.NewGuid();
        string stagingPath = Path.Combine(_rootPath, $".tmp-{id:N}");
        string artifactPath = GetArtifactPath(id);
        Directory.CreateDirectory(stagingPath);

        try
        {
            long size;
            string contentPath = Path.Combine(stagingPath, "content");
            using (FileStream destination = new FileStream(contentPath, FileMode.CreateNew))
            {
                await content.CopyToAsync(destination, cancellationToken);
                size = destination.Length;
                if (size > UploadLimits.MaxFileSizeBytes)
                {
                    throw new ArtifactTooLargeException();
                }
            }

            Artifact artifact = new Artifact(id, fileName, size, DateTimeOffset.UtcNow);
            string json = JsonSerializer.Serialize(artifact, JsonOptions);
            string metadataPath = Path.Combine(stagingPath, "metadata.json");
            await File.WriteAllTextAsync(metadataPath, json, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingPath, artifactPath);
            return artifact;
        }
        finally
        {
            if (Directory.Exists(stagingPath))
            {
                try
                {
                    Directory.Delete(stagingPath, recursive: true);
                }
                catch (IOException exception)
                {
                    _logger.LogWarning(exception, "Не удалось удалить временный каталог {Path}", stagingPath);
                }
                catch (UnauthorizedAccessException exception)
                {
                    _logger.LogWarning(exception, "Не удалось удалить временный каталог {Path}", stagingPath);
                }
            }
        }
    }

    public async Task<Artifact?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            string path = Path.Combine(GetArtifactPath(id), "metadata.json");
            string json = await File.ReadAllTextAsync(path, cancellationToken);
            Artifact? artifact = JsonSerializer.Deserialize<Artifact>(json, JsonOptions);
            if (artifact == null)
            {
                throw new InvalidDataException("Метаданные артефакта повреждены.");
            }
            return artifact;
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

    public async Task<ArtifactContent?> OpenReadAsync(Guid id, CancellationToken cancellationToken)
    {
        Artifact? artifact = await GetAsync(id, cancellationToken);
        if (artifact == null)
        {
            return null;
        }

        FileStream content = new FileStream(
            Path.Combine(GetArtifactPath(id), "content"), FileMode.Open,
            FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return new ArtifactContent(artifact, content);
    }

    private string GetArtifactPath(Guid id)
    {
        return Path.Combine(_rootPath, id.ToString("N"));
    }
}
