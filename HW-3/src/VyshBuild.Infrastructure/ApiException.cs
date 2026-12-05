namespace VyshBuild.Infrastructure;

public class ApiException : Exception
{
    public int StatusCode { get; }
    public Dictionary<string, object?> Extensions { get; }

    public ApiException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
        Extensions = new Dictionary<string, object?>();
    }
}
