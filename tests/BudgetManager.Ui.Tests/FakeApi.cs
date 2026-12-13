using System.Net;
using System.Net.Http.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Tests;

/// <summary>Answers the screens' API calls with canned responses, and records what they asked for.</summary>
public sealed class FakeApi : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _next = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Runs while answering a request for this path (to change things mid-request).</summary>
    public Action<string>? During { get; set; }

    public void Answer<T>(string path, T body) => _answers[path] = () => Json(body);

    public void Fail(string path, HttpStatusCode status) => _answers[path] = () => new HttpResponseMessage(status);

    public void Unreachable(string path) => _answers[path] = () => throw new HttpRequestException("unreachable");

    /// <summary>Answers the next request for this path with this status, then goes back to the usual answer.</summary>
    public void FailOnce(string path, HttpStatusCode status) => Next(path).Enqueue(() => new HttpResponseMessage(status));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        During?.Invoke(path);
        if (_next.TryGetValue(path, out var next) && next.TryDequeue(out var once))
        {
            return Task.FromResult(once());
        }

        return Task.FromResult(_answers.TryGetValue(path, out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private Queue<Func<HttpResponseMessage>> Next(string path) =>
        _next.TryGetValue(path, out var queue) ? queue : _next[path] = new Queue<Func<HttpResponseMessage>>();

    private static HttpResponseMessage Json<T>(T body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: ContractJson.Options) };
}
