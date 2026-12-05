namespace VyshBuild.Infrastructure;

public class ArtifactFile
{
    public byte[] Content { get; }
    public string FileName { get; }

    public ArtifactFile(byte[] content, string fileName)
    {
        Content = content;
        FileName = fileName;
    }
}
