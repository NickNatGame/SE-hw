using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Market.Infrastructure.Http;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, detail) = exception switch
        {
            ApiException error => (error.StatusCode, error.Message),
            ArgumentException error => (400, error.Message),
            NpgsqlException => (503, "База данных временно недоступна. Повторите запрос."),
            _ => (500, "Внутренняя ошибка сервера.")
        };
        if (status >= 500) logger.LogError(exception, "HTTP request failed: {TraceId}", context.TraceIdentifier);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status, Title = status switch { 400 => "Некорректный запрос", 404 => "Не найдено",
                409 => "Конфликт", 503 => "Сервис недоступен", _ => "Ошибка" },
            Detail = detail, Extensions = { ["traceId"] = context.TraceIdentifier }
        }, cancellationToken: ct);
        return true;
    }
}
