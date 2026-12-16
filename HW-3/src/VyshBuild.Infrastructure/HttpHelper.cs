using System.Net.Http.Json;
using System.Text.Json;

namespace VyshBuild.Infrastructure;

public static class HttpHelper
{
    public static async Task<HttpResponseMessage> SendAsync(HttpClient client,
        HttpRequestMessage request, string serviceName, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            throw new ApiException(504, $"Сервис {serviceName} не ответил вовремя.");
        }
        catch (HttpRequestException)
        {
            throw new ApiException(503, $"Сервис {serviceName} недоступен.");
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        int status = (int)response.StatusCode;
        response.Dispose();
        string message = $"Сервис {serviceName} вернул ошибку ({status}).";
        switch (status)
        {
            case 404:
                message = $"Запись или файл не найдены в {serviceName}.";
                break;
            case 413:
                message = "Размер файла превышает 10 МиБ.";
                break;
            case 503:
                message = $"Сервис {serviceName} или его хранилище недоступны.";
                break;
            case 504:
                message = $"Сервис {serviceName} не дождался ответа своей зависимости.";
                break;
        }

        if (status != 400 && status != 404 && status != 409 && status != 413 && status != 503 && status != 504)
        {
            status = 502;
        }
        throw new ApiException(status, message);
    }

    public static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            T? result = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            if (result == null)
            {
                throw new JsonException();
            }
            return result;
        }
        catch (JsonException)
        {
            throw new ApiException(502, "Зависимый сервис вернул некорректный JSON.");
        }
        catch (NotSupportedException)
        {
            throw new ApiException(502, "Зависимый сервис вернул некорректный JSON.");
        }
    }
}
