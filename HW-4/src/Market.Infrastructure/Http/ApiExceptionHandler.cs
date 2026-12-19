using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Market.Infrastructure.Http;

public sealed class ApiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ApiExceptionHandler> _logger;

    public ApiExceptionHandler(ILogger<ApiExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        int status;
        string detail;

        if (exception is ApiException apiError)
        {
            status = apiError.StatusCode;
            detail = apiError.Message;
        }
        else if (exception is ArgumentException)
        {
            status = 400;
            detail = exception.Message;
        }
        else if (exception is NpgsqlException)
        {
            status = 503;
            detail = "База данных временно недоступна. Повторите запрос.";
        }
        else
        {
            status = 500;
            detail = "Внутренняя ошибка сервера.";
        }

        if (status >= 500)
        {
            _logger.LogError(exception, "HTTP request failed: {TraceId}", context.TraceIdentifier);
        }

        string title;
        switch (status)
        {
            case 400:
                title = "Некорректный запрос";
                break;
            case 404:
                title = "Не найдено";
                break;
            case 409:
                title = "Конфликт";
                break;
            case 503:
                title = "Сервис недоступен";
                break;
            default:
                title = "Ошибка";
                break;
        }

        context.Response.StatusCode = status;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail
        };
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await context.Response.WriteAsJsonAsync(problem, cancellationToken: ct);
        return true;
    }
}
