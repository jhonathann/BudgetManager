using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Contracts;
using BudgetManager.Ui.Auth;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The screens' way to call the API: it sends the device's access token, and when the server refuses one it
/// gets a fresh one and tries once more (D15). Reads and writes contracts with the API's JSON settings.
/// </summary>
public sealed class ApiClient(HttpClient http, DeviceSession session)
{
    /// <summary>The response, or null if it couldn't be read (no access token, the server refused, unreachable).</summary>
    public async Task<T?> GetAsync<T>(string path)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, path));
        return response is { IsSuccessStatusCode: true } ? await response.Content.ReadFromJsonAsync<T>(ContractJson.Options) : default;
    }

    /// <summary>Posts a contract (or nothing) and reads the response's contract, if it has one.</summary>
    public async Task<ApiResult<T>> PostAsync<T>(string path, object? body = null)
    {
        using var response = await SendAsync(() => Post(path, body));
        if (response is null)
        {
            return new ApiResult<T>(null, default);
        }

        var value = response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NoContent
            ? await response.Content.ReadFromJsonAsync<T>(ContractJson.Options)
            : default;
        return new ApiResult<T>(response.StatusCode, value);
    }

    /// <summary>Posts to an endpoint that answers with no body (204 when it worked).</summary>
    public async Task<HttpStatusCode?> PostAsync(string path)
    {
        using var response = await SendAsync(() => Post(path, null));
        return response?.StatusCode;
    }

    private static HttpRequestMessage Post(string path, object? body) =>
        new(HttpMethod.Post, path) { Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: ContractJson.Options) };

    private async Task<HttpResponseMessage?> SendAsync(Func<HttpRequestMessage> create)
    {
        var response = await SendOnceAsync(create);
        if (response?.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        await session.TokenRefusedAsync();
        return await SendOnceAsync(create);
    }

    private async Task<HttpResponseMessage?> SendOnceAsync(Func<HttpRequestMessage> create)
    {
        var token = await session.AccessTokenAsync();
        if (token is null)
        {
            return null;
        }

        using var request = create();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            return await http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}

/// <summary>An API call's outcome: the status (null if it couldn't be sent or answered) and the contract read.</summary>
public sealed record ApiResult<T>(HttpStatusCode? Status, T? Value)
{
    public bool Succeeded => Status is { } status && (int)status is >= 200 and < 300;
}
