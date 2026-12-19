namespace ApiGateway;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddReverseProxy()
            .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
        builder.Services.AddHealthChecks();

        var app = builder.Build();

        app.MapHealthChecks("/health/live");
        app.MapGet("/", () => Results.Redirect("/orders/swagger/index.html"));
        app.MapReverseProxy();

        app.Run();
    }
}
