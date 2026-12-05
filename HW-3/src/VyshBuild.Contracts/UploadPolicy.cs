namespace VyshBuild.Contracts;

public static class UploadPolicy
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024;
    public const long MaxRequestSizeBytes = MaxFileSizeBytes + 1024 * 1024;
}
