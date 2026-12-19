using System.Net;
using System.Net.Http.Json;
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

    /// <summary>Answers the next request for this path with this status, then goes back to the usual answer.</summary>
    public void FailOnce(string path, HttpStatusCode status, string method = "GET") =>
        Next(Key(method, path)).Enqueue(() => new HttpResponseMessage(status));

    /// <summary>Holds the answers to this path until the returned source is completed (to see a loading state).</summary>
    public TaskCompletionSource Hold(string path, string method = "GET") => _held[Key(method, path)] = new TaskCompletionSource();

    /// <summary>The requests made with this method to this path.</summary>
    public IEnumerable<HttpRequestMessage> To(string path, string method = "GET") =>
        Requests.Where(r => r.Method.Method == method && r.RequestUri!.AbsolutePath == "/" + path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies[request] = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        During?.Invoke(path);
        var withQuery = Key(request.Method.Method, request.RequestUri.PathAndQuery.TrimStart('/'));
        var key = _answers.ContainsKey(withQuery) || _next.ContainsKey(withQuery) || _held.ContainsKey(withQuery) ? withQuery : Key(request.Method.Method, path);
        if (_held.TryGetValue(key, out var held))
        {
            await held.Task;
        }

        if (_next.TryGetValue(key, out var next) && next.TryDequeue(out var once))
        {
            return once();
        }

        return _answers.TryGetValue(key, out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static string Key(string method, string path) => $"{method} {path}";

    private Queue<Func<HttpResponseMessage>> Next(string key) =>
        _next.TryGetValue(key, out var queue) ? queue : _next[key] = new Queue<Func<HttpResponseMessage>>();
}
