using Microsoft.OpenApi.Models;
using VyshBuild.Infrastructure;
using FileAnalysisService.Services;
using FileAnalysisService.Storage;

public class Program
{
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "ВышBuild — File Analysis Service", Version = "v1" });
        });

        builder.Services.AddSingleton<ReportStorage>();
        builder.Services.AddScoped<BuildService>();

        builder.Services.AddHttpClient<StoreClient>(client =>
        {
            string address = builder.Configuration["Services:StoreUrl"] ?? "http://localhost:5001";
            client.BaseAddress = new Uri(address.TrimEnd('/') + "/");
            int timeout = builder.Configuration.GetValue("Services:TimeoutSeconds", 10);
            client.Timeout = TimeSpan.FromSeconds(timeout);
            client.MaxResponseContentBufferSize = VyshBuild.Contracts.UploadPolicy.MaxRequestSizeBytes;
        });


        WebApplication app = builder.Build();
        app.UseMiddleware<ErrorMiddleware>();
        app.UseStatusCodePages();
        app.UseSwagger();
        app.UseSwaggerUI();
        app.MapControllers();
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.Run();
    }
}
