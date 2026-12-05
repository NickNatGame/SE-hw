namespace FileStoringService.Storage;

public sealed class ArtifactTooLargeException : VyshBuild.Infrastructure.ApiException
{
    public ArtifactTooLargeException() : base(413, "Размер файла не должен превышать 10 МиБ.") { }
}
