using System.Net;
using System.Net.Http.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Tests;

/// <summary>Answers the screens' API calls with canned responses, and records what they asked for.</summary>
public sealed class FakeApi : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    public void Answer<T>(string path, T body) =>
        _answers[path] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: ContractJson.Options) };

    public void Fail(string path, HttpStatusCode status) => _answers[path] = () => new HttpResponseMessage(status);

    public void Unreachable(string path) => _answers[path] = () => throw new HttpRequestException("unreachable");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        return Task.FromResult(_answers.TryGetValue(path, out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
