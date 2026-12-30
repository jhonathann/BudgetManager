using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Tests;

/// <summary>
/// Answers the screens' API calls with canned responses, and records what they asked for. A path may name its query
/// ("api/income?month=2026-11"); an answer for the path alone answers any query.
/// </summary>
public sealed class FakeApi : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _next = [];
    private readonly Dictionary<string, TaskCompletionSource> _held = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Each request's body, read when it was sent (the client disposes it afterwards).</summary>
    public Dictionary<HttpRequestMessage, string?> Bodies { get; } = [];

    /// <summary>Runs while answering a request for this path (to change things mid-request).</summary>
    public Action<string>? During { get; set; }

    public void Answer<T>(string path, T body, string method = "GET", HttpStatusCode status = HttpStatusCode.OK) =>
        _answers[Key(method, path)] = () => new HttpResponseMessage(status) { Content = JsonContent.Create(body, options: ContractJson.Options) };

    /// <summary>Answers with this status and body text as it is (a problem, or anything else).</summary>
    public void Raw(string path, HttpStatusCode status, string body, string method = "GET") =>
        _answers[Key(method, path)] = () => new HttpResponseMessage(status) { Content = new StringContent(body) };

    public void Respond(string path, HttpStatusCode status, string method = "GET") =>
        _answers[Key(method, path)] = () => new HttpResponseMessage(status);

    /// <summary>Answers this path as HttpClient does when its timeout runs out.</summary>
    public void TimesOut(string path, string method = "GET") =>
        _answers[Key(method, path)] = () => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

    public void Unreachable(string path, string method = "GET") =>
        _answers[Key(method, path)] = () => throw new HttpRequestException("unreachable");

    /// <summary>
    /// Answers the next request for this path with this status (and body text, such as a problem), then goes back to
    /// the usual answer.
    /// </summary>
    public void FailOnce(string path, HttpStatusCode status, string method = "GET", string? body = null) =>
        Next(Key(method, path)).Enqueue(() => new HttpResponseMessage(status) { Content = body is null ? null : new StringContent(body) });

    /// <summary>Answers this path with this body (a stream that stalls, say), made anew for each request.</summary>
    public void Content(string path, Func<HttpContent> content, string method = "GET") =>
        _answers[Key(method, path)] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = content() };

    /// <summary>The paths of the requests whose caller gave up (cancelled) while they were held.</summary>
    public List<string> Cancelled { get; } = [];

    /// <summary>The requests answered so far (with their query), in order: a held one shows here once released and answered.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Answered { get; } = new();

    /// <summary>Holds the answers to this path until the returned source is completed (to see a loading state).</summary>
    public TaskCompletionSource Hold(string path, string method = "GET") => _held[Key(method, path)] = new TaskCompletionSource();

    /// <summary>The requests made with this method to this path (with its query, when the path names one).</summary>
    public IEnumerable<HttpRequestMessage> To(string path, string method = "GET") =>
        Requests.Where(r => r.Method.Method == method && (path.Contains('?') ? r.RequestUri!.PathAndQuery : r.RequestUri!.AbsolutePath) == "/" + path);

    /// <summary>A request's body, read as the contract it sent.</summary>
    public T Body<T>(HttpRequestMessage request) => JsonSerializer.Deserialize<T>(Bodies[request]!, ContractJson.Options)!;

    /// <summary>A problem body (D25), about this request field, or about none.</summary>
    public static string Problem(string? field = null) => field is null ? "{}" : "{\"errors\":{\"" + field + "\":[\"refused\"]}}";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies[request] = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        During?.Invoke(path);
        // Each kind of answer is looked up with the query first, then for the path alone.
        string[] keys = [Key(request.Method.Method, request.RequestUri.PathAndQuery.TrimStart('/')), Key(request.Method.Method, path)];
        if (keys.Select(k => _held.GetValueOrDefault(k)).FirstOrDefault(h => h is not null) is { } held)
        {
            try
            {
                await held.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled.Add(path);
                throw;
            }
        }

        try
        {
            if (keys.Select(k => _next.GetValueOrDefault(k)).FirstOrDefault(q => q is { Count: > 0 }) is { } next)
            {
                return next.Dequeue()();
            }

            return keys.Select(k => _answers.GetValueOrDefault(k)).FirstOrDefault(a => a is not null) is { } answer
                ? answer()
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        finally
        {
            Answered.Enqueue(request.RequestUri.PathAndQuery.TrimStart('/'));
        }
    }

    private static string Key(string method, string path) => $"{method} {path}";

    private Queue<Func<HttpResponseMessage>> Next(string key) =>
        _next.TryGetValue(key, out var queue) ? queue : _next[key] = new Queue<Func<HttpResponseMessage>>();
}
