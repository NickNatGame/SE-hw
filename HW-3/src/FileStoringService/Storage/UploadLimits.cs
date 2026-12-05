namespace FileStoringService.Storage;

public static class UploadLimits
{
    public const long MaxFileSizeBytes = VyshBuild.Contracts.UploadPolicy.MaxFileSizeBytes;

    public const long MaxRequestSizeBytes = VyshBuild.Contracts.UploadPolicy.MaxRequestSizeBytes;
}
