using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Ui.Auth;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The screens' way to call the API: it sends the device's access token, and when the server refuses one it
/// gets a fresh one and tries once more (D15). Reads and writes contracts with the API's JSON settings. Every
/// call says what happened (<see cref="ApiResult"/>), so a screen can tell "gone" from "failed". The token goes with
/// every request, so it calls only the API's own paths (<see cref="Address"/>, #132).
/// </summary>
public sealed class ApiClient(HttpClient http, DeviceSession session)
{
    public Task<ApiResult<T>> GetAsync<T>(string path) => SendAsync<T>(HttpMethod.Get, path, body: null);

    /// <summary>Posts a contract (or nothing) and reads the response's contract.</summary>
    public Task<ApiResult<T>> PostAsync<T>(string path, object? body = null) => SendAsync<T>(HttpMethod.Post, path, body);

    /// <summary>Posts a contract (or nothing) to an endpoint that answers with no body (204 when it worked).</summary>
    public async Task<ApiResult> PostAsync(string path, object? body = null) => await SendAsync<object>(HttpMethod.Post, path, body);

    /// <summary>Puts a contract to an endpoint that answers with no body (204 when it worked).</summary>
    public async Task<ApiResult> PutAsync(string path, object body) => await SendAsync<object>(HttpMethod.Put, path, body);

    /// <summary>Deletes what the path names (204 when it worked).</summary>
    public async Task<ApiResult> DeleteAsync(string path) => await SendAsync<object>(HttpMethod.Delete, path, body: null);

    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body)
    {
        var address = Address(path);
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(method, address)
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: ContractJson.Options),
        });
        if (response is null)
        {
            return new ApiResult<T>(null, default);
        }

        if (!response.IsSuccessStatusCode)
        {
            return new ApiResult<T>(response.StatusCode, default, await ProblemFieldAsync(response));
        }

        var value = response.StatusCode != HttpStatusCode.NoContent ? await response.Content.ReadFromJsonAsync<T>(ContractJson.Options) : default;
        return new ApiResult<T>(response.StatusCode, value);
    }

    /// <summary>
    /// Where a path leads, if it is one of the API's own: a relative <c>api/…</c> path, without a <c>.</c> or
    /// <c>..</c> segment before its query (encoded or not, after <c>/</c> or <c>\</c>) and without a space or control
    /// character anywhere (the address would drop some, and text belongs escaped), so it leads exactly where it is
    /// written. Being relative, it can't name another site, a scheme or <c>//</c>. Anything else is a bug in the app,
    /// never something typed: it is refused before the token is sent.
    /// </summary>
    private Uri Address(string path)
    {
        var segments = path.Split('?', '#')[0].Split('/', '\\');
        return path.StartsWith("api/", StringComparison.Ordinal) && !path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && !segments.Any(s => Uri.UnescapeDataString(s) is "." or "..")
            ? new Uri(http.BaseAddress!, path)
            : throw new ArgumentException("Only the API's own api/ paths are called: the device's token goes with them.", nameof(path));
    }

    /// <summary>The request field a problem is about (the first under <c>errors</c>), if it names one (D25).</summary>
    private static async Task<string?> ProblemFieldAsync(HttpResponseMessage response)
    {
        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object
                ? errors.EnumerateObject().Select(e => e.Name).FirstOrDefault()
                : null;
        }
        catch (JsonException)
        {
            return null; // no body, or not JSON
        }
    }

    private async Task<HttpResponseMessage?> SendWithRetryAsync(Func<HttpRequestMessage> create)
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
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ObjectDisposedException)
        {
            // No answer: unreachable, timed out on a slow network (the screens say to try again), or its window closed
            // meanwhile (#142: what was being sent is kept, as with no connection).
            return null;
        }
    }
}

/// <summary>
/// An API call's outcome: its status, or null if it couldn't be sent or answered; for a refusal about one request
/// field (an invalid value, a name already taken), that field, so a form can show its message there.
/// </summary>
public record ApiResult(HttpStatusCode? Status, string? Field = null)
{
    public bool Succeeded => Status is { } status && (int)status is >= 200 and < 300;

    /// <summary>No answer, or a server error: a change sent may have been made all the same.</summary>
    public bool Unanswered => Status is null || (int)Status >= 500;
}

/// <summary>An API call's outcome and the contract it answered with (when it succeeded with a body).</summary>
public sealed record ApiResult<T>(HttpStatusCode? Status, T? Value, string? Field = null) : ApiResult(Status, Field);
