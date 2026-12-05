using VyshBuild.Contracts;

namespace FileStoringService.Storage;

public interface IArtifactStore
{
    Task<Artifact> SaveAsync(Stream content, string fileName, CancellationToken cancellationToken);
    Task<Artifact?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<ArtifactContent?> OpenReadAsync(Guid id, CancellationToken cancellationToken);
}
