using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace VyshBuild.Infrastructure;

public class ErrorMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorMiddleware> _logger;

    public ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception)
        {
            if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
            {
                return;
            }

            int status = 500;
            string message = "Внутренняя ошибка сервиса.";

            if (exception is ApiException apiError)
            {
                status = apiError.StatusCode;
                message = apiError.Message;
            }
            else if (exception is BadHttpRequestException badRequest)
            {
                status = badRequest.StatusCode;
                message = "Некорректный HTTP-запрос.";
            }
            else if (exception is ArgumentException)
            {
                status = 400;
                message = "Некорректные входные данные.";
            }
            else if (exception is IOException || exception is UnauthorizedAccessException)
            {
                status = 503;
                message = "Локальное хранилище недоступно.";
            }

            if (status >= 500)
            {
                _logger.LogError(exception, "Ошибка запроса {Path}", context.Request.Path);
            }

            ProblemDetails problem = new ProblemDetails();
            problem.Status = status;
            problem.Title = message;
            problem.Extensions["traceId"] = context.TraceIdentifier;

            if (exception is ApiException error)
            {
                foreach (KeyValuePair<string, object?> pair in error.Extensions)
                {
                    problem.Extensions[pair.Key] = pair.Value;
                }
            }

            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(problem, options: null,
                contentType: "application/problem+json", cancellationToken: context.RequestAborted);
        }
    }
}
