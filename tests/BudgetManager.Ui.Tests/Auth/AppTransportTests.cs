using System.Net;
using System.Text;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Ui.Tests.Auth;

/// <summary>
/// The app's session transport (#108): what auth.js does for a browser, with the device token in the app's own store.
/// Tokens are made up.
/// </summary>
public sealed class AppTransportTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Server _server;
    private readonly MemoryStore _store = new();
    private readonly DeviceTurn _gate = new();
    private readonly AppTransport _session;

    public AppTransportTests()
    {
        _server = new Server(_clock);
        _session = Transport();
    }

    public void Dispose()
    {
        _gate.Dispose();
        _server.Dispose();
    }

    // Another of the app's screen containers: its own transport, the device's gate and store.
    private AppTransport Transport() => new(new HttpClient(_server) { BaseAddress = new Uri("https://budget.test/") }, _store, _clock, _gate);

    [Fact]
    public async Task A_sign_in_sends_the_stored_token_keeps_the_new_one_and_never_hands_it_out()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"));

        var result = await _session.SignInAsync();

        var request = Assert.Single(_server.Requests);
        Assert.Equal(("/api/auth/token", """{"deviceToken":"device-1"}"""), (request.Path, request.Body));
        Assert.Equal("device-2", _store.Token);
        Assert.Equal(200, result.Status);
        Assert.Equal("access-1", Read(result).AccessToken);
        Assert.DoesNotContain("device-2", result.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_access_token_is_reused_until_a_minute_before_it_runs_out()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"), SignedIn("access-2", "device-3"));
        await _session.SignInAsync();

        _clock.Advance(TimeSpan.FromMinutes(13.9));
        var reused = await _session.SignInAsync();
        _clock.Advance(TimeSpan.FromMinutes(0.2)); // 14.1 minutes: less than one left of its 15
        var renewed = await _session.SignInAsync();

        Assert.Equal(("access-1", "access-2"), (Read(reused).AccessToken, Read(renewed).AccessToken));
        Assert.Equal(["device-1", "device-2"], _server.Requests.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("deviceToken").GetString()));
    }

    [Fact]
    public async Task With_exactly_a_minute_left_it_asks_again()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"), SignedIn("access-2", "device-3"));
        await _session.SignInAsync();

        _clock.Advance(TimeSpan.FromMinutes(14));
        var renewed = await _session.SignInAsync();

        Assert.Equal("access-2", Read(renewed).AccessToken);
    }

    [Fact]
    public async Task A_sign_in_isnt_done_until_the_new_token_is_stored()
    {
        _store.Token = "device-1";
        _store.HeldSet = new TaskCompletionSource();
        _server.Answer(SignedIn("access-1", "device-2"));

        var signingIn = _session.SignInAsync();
        await _server.Arrived(1);
        await Task.Delay(50, Xunit.TestContext.Current.CancellationToken);
        Assert.False(signingIn.IsCompleted); // the screens can't use the access token before the device token is safe
        _store.HeldSet.SetResult();

        Assert.Equal(200, (await signingIn).Status);
        Assert.Equal("device-2", _store.Token);
    }

    [Fact]
    public async Task An_answer_without_its_expiry_isnt_the_apis()
    {
        _store.Token = "device-1";
        _server.Answer(_ => Text(HttpStatusCode.OK, """{"accessToken":"access-1","deviceToken":"device-2"}"""));

        var result = await _session.SignInAsync();

        Assert.Equal(0, result.Status); // as auth.js: no lifetime, not a sign-in
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task A_device_clock_that_is_off_doesnt_shorten_or_stretch_the_token()
    {
        // The server's clock is two hours behind this device's: its 15 minutes are still 15 here.
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2", serverBehind: TimeSpan.FromHours(2)));
        await _session.SignInAsync();

        _clock.Advance(TimeSpan.FromMinutes(10));
        await _session.SignInAsync();

        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task Without_the_servers_date_the_devices_clock_is_used()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2", dated: false), SignedIn("access-2", "device-3"));
        await _session.SignInAsync();

        _clock.Advance(TimeSpan.FromMinutes(14.5));
        await _session.SignInAsync();

        Assert.Equal(2, _server.Requests.Count);
    }

    [Fact]
    public async Task A_device_never_paired_is_signed_out_without_asking()
    {
        var result = await _session.SignInAsync();

        Assert.Equal(401, result.Status);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_refused_token_is_forgotten_so_the_app_shows_pairing()
    {
        _store.Token = "device-1";
        _server.Answer(Status(HttpStatusCode.Unauthorized));

        var refused = await _session.SignInAsync();
        var again = await _session.SignInAsync();

        Assert.Equal((401, 401), (refused.Status, again.Status));
        Assert.Null(_store.Token);
        Assert.Single(_server.Requests); // the second didn't ask: nothing left to sign in with
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, 500)]
    [InlineData(HttpStatusCode.TooManyRequests, 429)]
    public async Task A_failed_sign_in_keeps_the_token_for_next_time(HttpStatusCode status, int expected)
    {
        _store.Token = "device-1";
        _server.Answer(Status(status));

        var result = await _session.SignInAsync();

        Assert.Equal(expected, result.Status);
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task An_unreachable_server_or_an_answer_that_isnt_the_apis_counts_as_unreachable()
    {
        _store.Token = "device-1";
        _server.Answer(_ => throw new HttpRequestException("offline"), _ => Text(HttpStatusCode.OK, "<html>Wi-Fi login</html>"),
            _ => Text(HttpStatusCode.OK, "{}"));

        var results = new[] { await _session.SignInAsync(), await _session.SignInAsync(), await _session.SignInAsync() };

        Assert.All(results, r => Assert.Equal(0, r.Status));
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task A_sign_in_that_takes_more_than_15_seconds_gives_up()
    {
        _store.Token = "device-1";
        var held = new TaskCompletionSource();
        _server.Answer(async request =>
        {
            await held.Task.WaitAsync(Timeout.InfiniteTimeSpan, _clock, request.Cancellation);
            return SignedIn("late", "device-2")(request);
        });

        var signingIn = _session.SignInAsync();
        await _server.Arrived(1);
        _clock.Advance(TimeSpan.FromSeconds(15));

        Assert.Equal(0, (await signingIn.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken)).Status); // (a real limit, in case it never gives up)
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task One_sign_in_at_a_time_the_second_reuses_the_firsts_token()
    {
        _store.Token = "device-1";
        var held = new TaskCompletionSource();
        _server.Answer(async request =>
        {
            await held.Task;
            return SignedIn("access-1", "device-2")(request);
        });

        var first = _session.SignInAsync();
        await _server.Arrived(1);
        var second = _session.SignInAsync(); // waits its turn: two at once would retire a token still in use (D15)
        held.SetResult();

        Assert.Equal(("access-1", "access-1"), (Read(await first).AccessToken, Read(await second).AccessToken));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task Two_of_the_apps_screen_containers_take_turns_at_the_server()
    {
        // D15: one sign-in at a time for the device, not for each container (Android may build a new one while the
        // old one is still signing in).
        _store.Token = "device-1";
        var held = new TaskCompletionSource();
        _server.Answer(async request =>
        {
            await held.Task;
            return SignedIn("access-1", "device-2")(request);
        });

        var first = _session.SignInAsync();
        await _server.Arrived(1);
        var second = Transport().SignInAsync();
        held.SetResult();

        Assert.Equal(("access-1", "access-1"), (Read(await first).AccessToken, Read(await second).AccessToken));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task A_pairing_and_a_sign_in_take_turns()
    {
        var held = new TaskCompletionSource();
        _server.Answer(async request =>
        {
            await held.Task;
            return Json(HttpStatusCode.OK, new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1"))(request);
        });
        _server.Answer(SignedIn("access-1", "device-2"));

        var pairing = _session.PairAsync("{}");
        await _server.Arrived(1);
        var signingIn = _session.SignInAsync(); // waits for the pairing, then reuses its sign-in
        held.SetResult();

        Assert.Equal((200, 200), ((await pairing).Status, (await signingIn).Status));
        Assert.Equal(["/api/pairing/redeem", "/api/auth/token"], _server.Requests.Select(r => r.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a store failing at everything still can't take the app down
    public async Task A_token_the_store_cant_read_counts_as_none_and_is_kept_for_next_time(bool removeFails)
    {
        _store.Token = "device-1";
        _store.GetFails = true;
        _store.RemoveFails = removeFails;
        _server.Answer(SignedIn("access-1", "device-2"));

        var unreadable = await _session.SignInAsync();
        _store.GetFails = false; // the error passed (the Keystore after a reboot, say)
        var later = await _session.SignInAsync();

        Assert.Equal((401, 200), (unreadable.Status, later.Status)); // pairing, not an error; then signed in as usual
        Assert.Equal("""{"deviceToken":"device-1"}""", Assert.Single(_server.Requests).Body);
    }

    [Fact]
    public async Task A_new_token_the_store_cant_save_counts_as_unreachable_and_keeps_the_old_one()
    {
        _store.Token = "device-1";
        _store.SetFails = true;
        _server.Answer(SignedIn("access-1", "device-2"), SignedIn("access-2", "device-3"));

        var failed = await _session.SignInAsync();
        _store.SetFails = false;
        var retried = await _session.SignInAsync();

        Assert.Equal((0, 200), (failed.Status, retried.Status));
        Assert.Equal(["device-1", "device-1"], _server.Requests.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("deviceToken").GetString()));
        Assert.Equal("device-3", _store.Token);
    }

    [Fact]
    public async Task A_paired_token_the_store_cant_save_says_paired_not_signed_in()
    {
        _store.SetFails = true;
        _server.Answer(Json(HttpStatusCode.OK, new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1")));

        var result = await _session.PairAsync("{}");

        Assert.Equal((true, 0), (result.Paired, result.Status));
        Assert.Single(_server.Requests); // no sign-in without the token
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, 204)] // signed out
    [InlineData(HttpStatusCode.Unauthorized, 401)] // no longer paired (a sign-in's answer)
    public async Task A_token_the_store_cant_remove_still_counts_as_removed(HttpStatusCode answer, int expected)
    {
        _store.Token = "device-1";
        _store.RemoveFails = true;
        _server.Answer(Status(answer));

        var status = answer == HttpStatusCode.NoContent ? await _session.SignOutAsync("access-1") : (await _session.SignInAsync()).Status;

        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task Pairing_keeps_the_new_device_token_and_signs_in_with_it()
    {
        _server.Answer(Json(HttpStatusCode.OK, new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1")),
            SignedIn("access-1", "device-2"));

        var result = await _session.PairAsync("""{"code":"K7QM-2XPF"}""");

        Assert.Equal((true, 200, "access-1"), (result.Paired, result.Status, Read(result).AccessToken));
        Assert.Equal(("/api/pairing/redeem", """{"code":"K7QM-2XPF"}"""), (_server.Requests[0].Path, _server.Requests[0].Body));
        Assert.Equal("""{"deviceToken":"device-1"}""", _server.Requests[1].Body);
        Assert.Equal("device-2", _store.Token);
    }

    [Fact]
    public async Task A_refused_code_says_so_and_keeps_nothing()
    {
        _server.Answer(_ => Text(HttpStatusCode.BadRequest, """{"title":"invalid_code"}"""));

        var result = await _session.PairAsync("{}");

        Assert.Equal((false, 400, """{"title":"invalid_code"}"""), (result.Paired, result.Status, result.Body));
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task A_pairing_answer_without_a_device_token_counts_as_unreachable()
    {
        _server.Answer(_ => Text(HttpStatusCode.OK, "<html>Wi-Fi login</html>"));

        var result = await _session.PairAsync("{}");

        Assert.Equal((false, 0), (result.Paired, result.Status));
        Assert.Null(_store.Token);
    }

    [Fact]
    public async Task A_code_used_but_a_sign_in_that_failed_after_it_says_it_paired()
    {
        _server.Answer(Json(HttpStatusCode.OK, new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1")),
            Status(HttpStatusCode.InternalServerError));

        var result = await _session.PairAsync("{}");

        Assert.Equal((true, 500), (result.Paired, result.Status)); // DeviceSession: paired, not signed in; retrying signs in
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task A_device_already_signed_in_doesnt_pair_again()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"));
        await _session.SignInAsync();

        var result = await _session.PairAsync("{}");

        Assert.Equal((true, 200, "access-1"), (result.Paired, result.Status, Read(result).AccessToken));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task A_forgotten_access_token_is_asked_for_again()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"), SignedIn("access-2", "device-3"));
        await _session.SignInAsync();

        await _session.ForgetAsync();
        var result = await _session.SignInAsync();

        Assert.Equal("access-2", Read(result).AccessToken);
    }

    [Fact]
    public async Task Signing_out_sends_the_access_token_and_forgets_the_device()
    {
        _store.Token = "device-1";
        _server.Answer(SignedIn("access-1", "device-2"), Status(HttpStatusCode.NoContent));
        await _session.SignInAsync();

        var status = await _session.SignOutAsync("access-1");
        var after = await _session.SignInAsync();

        Assert.Equal((204, 401), (status, after.Status));
        Assert.Equal(("/api/auth/sign-out", "Bearer access-1"), (_server.Requests[1].Path, _server.Requests[1].Authorization));
        Assert.Null(_store.Token);
        Assert.Equal(2, _server.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, 401)]
    [InlineData(HttpStatusCode.InternalServerError, 500)]
    public async Task A_sign_out_that_didnt_happen_keeps_the_device(HttpStatusCode answer, int expected)
    {
        _store.Token = "device-1";
        _server.Answer(Status(answer));

        Assert.Equal(expected, await _session.SignOutAsync("access-1"));
        Assert.Equal("device-1", _store.Token);
    }

    [Fact]
    public async Task An_app_pairs_as_android_and_has_no_other_tabs_to_hear_from()
    {
        Assert.Equal(DevicePlatform.Android, _session.Platform);
        Assert.Null(await _session.SubscribeAsync(null!));
    }

    [Fact]
    public async Task An_app_that_asks_for_it_gets_this_transport_and_the_session_pairs_through_it()
    {
        var services = new ServiceCollection();
        services.AddBudgetUi(new Uri("https://budget.test/"));
        services.AddAppSession<MemoryStore>();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddScoped(_ => new HttpClient(_server) { BaseAddress = new Uri("https://budget.test/") });
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        _server.Answer(Json(HttpStatusCode.OK, new RedeemPairingCodeResponse(Guid.CreateVersion7(), Guid.CreateVersion7(), "device-1")),
            SignedIn("access-1", "device-2"), Json(HttpStatusCode.OK, new MeResponse(Guid.CreateVersion7(), "Ana", MemberRole.Member, Guid.CreateVersion7())));

        var outcome = await scope.ServiceProvider.GetRequiredService<DeviceSession>().PairAsync("k7qm-2xpf", "Teléfono");

        Assert.IsType<AppTransport>(scope.ServiceProvider.GetRequiredService<ISessionTransport>());
        Assert.Equal(PairingOutcome.Paired, outcome);
        Assert.Contains("\"platform\":\"android\"", _server.Requests[0].Body, StringComparison.Ordinal);
    }

    private static TokenResponse Read(AuthResult result) => JsonSerializer.Deserialize<TokenResponse>(result.Body!, ContractJson.Options)!;

    // A sign-in's answer: an access token for 15 minutes by the server's clock (behind this device's by serverBehind),
    // with the server's Date header unless dated is false.
    private static Func<Sent, HttpResponseMessage> SignedIn(string access, string device, TimeSpan serverBehind = default, bool dated = true) => sent =>
    {
        var serverNow = sent.At - serverBehind;
        var response = Json(HttpStatusCode.OK, new TokenResponse(access, serverNow + TimeSpan.FromMinutes(15), device))(sent);
        response.Headers.Date = dated ? serverNow : null;
        return response;
    };

    private static Func<Sent, HttpResponseMessage> Status(HttpStatusCode status) => _ => new HttpResponseMessage(status);

    private static HttpResponseMessage Text(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Func<Sent, HttpResponseMessage> Json<T>(HttpStatusCode status, T value) =>
        _ => Text(status, JsonSerializer.Serialize(value, ContractJson.Options));

    /// <summary>A request as the server got it, and when by the app's clock.</summary>
    internal sealed record Sent(string Path, string? Body, string? Authorization, DateTimeOffset At, CancellationToken Cancellation);

    /// <summary>
    /// The API, answering each request in turn with the next answer given. Not FakeApi: these answers come in order,
    /// not by path, are built from the request (the Date header from when it was sent), and can wait and see the
    /// request's cancellation (the 15 seconds), and a test can wait for a request to arrive.
    /// </summary>
    private sealed class Server(TimeProvider clock) : HttpMessageHandler
    {
        private readonly Queue<Func<Sent, Task<HttpResponseMessage>>> _answers = new();
        private readonly SemaphoreSlim _arrived = new(0);

        public List<Sent> Requests { get; } = [];

        public void Answer(params Func<Sent, HttpResponseMessage>[] answers)
        {
            foreach (var answer in answers)
            {
                _answers.Enqueue(s => Task.FromResult(answer(s)));
            }
        }

        public void Answer(Func<Sent, Task<HttpResponseMessage>> answer) => _answers.Enqueue(answer);

        public async Task Arrived(int count)
        {
            for (var i = 0; i < count; i++)
            {
                await _arrived.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var sent = new Sent(request.RequestUri!.AbsolutePath, body, request.Headers.Authorization?.ToString(), clock.GetUtcNow(), cancellationToken);
            Requests.Add(sent);
            _arrived.Release();
            return await _answers.Dequeue()(sent);
        }

        protected override void Dispose(bool disposing)
        {
            _arrived.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>The device's store, in memory; each step can fail as a phone's storage might, and saving can wait.</summary>
    private sealed class MemoryStore : IDeviceTokenStore
    {
        public string? Token { get; set; }

        public bool GetFails { get; set; }

        public bool SetFails { get; set; }

        public bool RemoveFails { get; set; }

        public TaskCompletionSource? HeldSet { get; set; }

        public Task<string?> GetAsync() => GetFails ? throw new InvalidOperationException("keystore") : Task.FromResult(Token);

        public async Task SetAsync(string deviceToken)
        {
            if (HeldSet is { } held)
            {
                await held.Task;
            }

            Token = SetFails ? throw new InvalidOperationException("keystore") : deviceToken;
        }

        public Task RemoveAsync()
        {
            Token = RemoveFails ? throw new InvalidOperationException("keystore") : null;
            return Task.CompletedTask;
        }
    }
}
