using VyshBuild.Contracts;

namespace FileStoringService.Storage;

public class ArtifactContent
{
    public Artifact Metadata { get; }
    public Stream Content { get; }

    public ArtifactContent(Artifact metadata, Stream content)
    {
        Metadata = metadata;
        Content = content;
    }
}
