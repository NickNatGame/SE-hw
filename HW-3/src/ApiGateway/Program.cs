using Microsoft.OpenApi.Models;
using VyshBuild.Infrastructure;
using ApiGateway.Services;
using ApiGateway.Storage;

public class Program
{
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        builder.Services.AddControllers();
        builder.Services.AddRazorPages();
        builder.Services.AddProblemDetails();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "ВышBuild - API Gateway", Version = "v1" });
        });

        builder.Services.AddSingleton<SubmissionStorage>();
        builder.Services.AddScoped<SubmissionService>();

        builder.Services.AddHttpClient<StoreClient>(client =>
        {
            string address = builder.Configuration["Services:StoreUrl"] ?? "http://localhost:5001";
            client.BaseAddress = new Uri(address.TrimEnd('/') + "/");
            int timeout = builder.Configuration.GetValue("Services:TimeoutSeconds", 15);
            client.Timeout = TimeSpan.FromSeconds(timeout);
            client.MaxResponseContentBufferSize = VyshBuild.Contracts.UploadPolicy.MaxRequestSizeBytes;
        });

        builder.Services.AddHttpClient<AnalysisClient>(client =>
        {
            string address = builder.Configuration["Services:AnalysisUrl"] ?? "http://localhost:5002";
            client.BaseAddress = new Uri(address.TrimEnd('/') + "/");
            int timeout = builder.Configuration.GetValue("Services:TimeoutSeconds", 15);
            client.Timeout = TimeSpan.FromSeconds(timeout);
            client.MaxResponseContentBufferSize = VyshBuild.Contracts.UploadPolicy.MaxRequestSizeBytes;
        });


        WebApplication app = builder.Build();
        app.UseMiddleware<ErrorMiddleware>();
        app.UseStatusCodePages();
        app.UseSwagger();
        app.UseSwaggerUI();
        app.UseStaticFiles();
        app.MapControllers();
        app.MapRazorPages();
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.Run();
    }
}
