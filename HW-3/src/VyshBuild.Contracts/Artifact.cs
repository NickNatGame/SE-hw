namespace VyshBuild.Contracts;

public class Artifact
{
    public Guid Id { get; }
    public string FileName { get; }
    public long SizeBytes { get; }
    public DateTimeOffset UploadedAt { get; }

    public Artifact(Guid id, string fileName, long sizeBytes, DateTimeOffset uploadedAt)
    {
        Id = id;
        FileName = fileName;
        SizeBytes = sizeBytes;
        UploadedAt = uploadedAt;
    }
}
