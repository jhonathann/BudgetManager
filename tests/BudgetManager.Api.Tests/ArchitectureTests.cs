using System.Reflection;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Hosting;
using BudgetManager.Contracts;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Testing.ArchitectureRules;

namespace BudgetManager.Api.Tests;

/// <summary>
/// The code-structure rules of D25, and D28's /api prefix, checked on the compiled assemblies so a broken rule fails CI. Each failure
/// names the rule's offender. The admin tool's share of these rules is in BudgetManager.Admin.Tests.
/// </summary>
public class ArchitectureTests(PostgresFixture postgres)
{
    /// <summary>The only endpoints without a handler method, and the only ones outside /api (D20, D28).</summary>
    private static readonly string[] HealthChecks = ["/health", "/health/ready"];

    private static readonly Assembly Domain = typeof(Member).Assembly;
    private static readonly Assembly Contracts = typeof(ContractJson).Assembly;
    private static readonly Assembly Infrastructure = typeof(ServiceRegistration).Assembly;
    private static readonly Assembly Api = typeof(Authentication).Assembly;
    private static readonly Assembly Ui = typeof(BudgetManager.Ui.Shell.Routes).Assembly;
    private static readonly Assembly Web = Assembly.Load("BudgetManager.Web");

    public static TheoryData<string, string[]> Layers => new()
    {
        { "BudgetManager.Domain", [] },
        { "BudgetManager.Contracts", ["BudgetManager.Domain"] },
        { "BudgetManager.Infrastructure", ["BudgetManager.Domain", "BudgetManager.Contracts"] },
        { "BudgetManager.Api", ["BudgetManager.Domain", "BudgetManager.Contracts", "BudgetManager.Infrastructure"] },
        // The screens see only the contracts (and their enums), never Infrastructure or the API (D25, D28).
        { "BudgetManager.Ui", ["BudgetManager.Domain", "BudgetManager.Contracts"] },
        { "BudgetManager.Web", ["BudgetManager.Domain", "BudgetManager.Contracts", "BudgetManager.Ui"] },
    };

    [Fact]
    public void The_android_app_references_the_screens_only()
    {
        // Not in the solution (D32), so its assembly isn't loaded here: its project file says what it references. The
        // screens bring the contracts and Domain; never Infrastructure or the API (D25).
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "BudgetManager.slnx")))
        {
            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar))!;
        }

        var project = System.Xml.Linq.XDocument.Load(Path.Combine(root, "src", "BudgetManager.Mobile", "BudgetManager.Mobile.csproj"));
        var references = project.Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).ToList();

        Assert.Equal(["BudgetManager.Ui"], references);
    }

    [Theory]
    [InlineData("BudgetManager.Domain")]
    [InlineData("BudgetManager.Contracts")]
    public void Domain_and_contracts_use_only_dotnet_itself(string layer)
    {
        // Pure rules, entities and contracts: no EF Core, ASP.NET or NuGet packages, so they stay easy to test
        // (and to mutation-test), and the apps can share them.
        Assert.DoesNotContain(NonFrameworkReferences(Layer(layer)), name => !name.StartsWith("BudgetManager.", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Layers))]
    public void Layers_depend_only_inward(string layer, string[] allowed) =>
        Assert.Empty(ProjectReferences(Layer(layer)).Except(allowed));

    [Fact]
    public void The_api_never_uses_the_database_directly()
    {
        // Queries live in Infrastructure services: in one place, reusable, and tested next to their service.
        Assert.Empty(DataAccessReferences(Api));
        Assert.Empty(DbContextUses(Api));
        Assert.Empty(PublicQueryables(Infrastructure));
    }

    [Fact]
    public void Every_type_lives_in_a_feature_folder()
    {
        // BudgetManager.<Layer>.<Feature>[.…]: code is grouped by feature (Members, Categories, Budgeting, …), not
        // piled into the layer's root. Only composition roots sit at the top.
        Assert.Empty(TypesOutsideFeatureFolders(Domain));
        Assert.Empty(TypesOutsideFeatureFolders(Contracts, "BudgetManager.Contracts.ContractJson"));
        Assert.Empty(TypesOutsideFeatureFolders(Infrastructure, "BudgetManager.Infrastructure.ServiceRegistration"));
        Assert.Empty(TypesOutsideFeatureFolders(Api));
        Assert.Empty(TypesOutsideFeatureFolders(Ui, "BudgetManager.Ui._Imports")); // Razor's class for _Imports.razor
        Assert.Empty(TypesOutsideFeatureFolders(Web));
    }

    [Fact]
    public void Contracts_are_sealed_records_of_simple_values()
    {
        // Requests and responses carry simple values and other contracts, never an entity: that would let a
        // client post fields like role or revoked_at (over-posting) and send token hashes back out.
        var contracts = ContractTypes();
        Assert.NotEmpty(contracts);

        var notRecords = contracts.Where(c => !c.IsSealed || c.BaseType != typeof(object) || !IsRecord(c) || c.IsGenericType).Select(c => c.Name);
        var badMembers = contracts
            .SelectMany(c => SerializedMembers(c).Select(m => (Contract: c, Member: m.Name, Type: m.Type)))
            .Where(x => !IsSimpleOrContract(x.Type))
            .Select(x => $"{x.Contract.Name}.{x.Member}: {x.Type}");

        Assert.Empty(notRecords);
        Assert.Empty(badMembers);
    }

    [Fact]
    public void Every_contracts_type_is_a_request_or_response()
    {
        var others = ContractTypes().Where(t => !t.Name.EndsWith("Request", StringComparison.Ordinal) && !t.Name.EndsWith("Response", StringComparison.Ordinal));

        Assert.Empty(others.Select(t => t.FullName));
    }

    [Fact]
    public async Task Every_request_body_is_a_contract()
    {
        // Bodies bound as parameters. Reading the body by hand through HttpContext is left to the design review.
        var bodies = (await EndpointsAsync())
            .SelectMany(e => e.Metadata.OfType<IAcceptsMetadata>().Select(m => (Endpoint: e.DisplayName, m.RequestType)))
            .Where(x => x.RequestType is not null)
            .ToList();

        Assert.NotEmpty(bodies); // the check is looking at real endpoints
        Assert.All(bodies, x => Assert.True(IsContract(x.RequestType!), $"{x.Endpoint} reads a {x.RequestType}, not a contract."));
    }

    [Fact]
    public async Task Every_response_is_a_contract_or_a_problem()
    {
        // Every handler is a method returning typed results (Results<Ok<XResponse>, ValidationProblem>). Its
        // declared return type is checked, not its metadata, which some results (Json, Content) don't add.
        // Only the health checks and the web app's files (D28) may have no handler method.
        var endpoints = ApiEndpoints(await EndpointsAsync());
        Assert.NotEmpty(endpoints);

        var problems = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var handler = endpoint.Metadata.GetMetadata<MethodInfo>();
            if (handler is null)
            {
                if (!HealthChecks.Contains(endpoint.RoutePattern.RawText))
                {
                    problems.Add($"{endpoint.DisplayName} has no handler method to check.");
                }

                continue;
            }

            problems.AddRange(ResultTypes(handler.ReturnType)
                .Where(t => !IsAllowedResult(t))
                .Select(t => $"{endpoint.DisplayName} returns a {t}, not a typed result carrying a contract."));
        }

        Assert.Empty(problems);
    }

    [Fact]
    public async Task Only_the_listed_endpoints_answer_with_a_problem_themselves()
    {
        // Refusals become problem responses in one place (ErrorResponses, D25), so handlers list only successes
        // and ValidationProblem for the request's shape. These answer with an error on purpose: pairing's one answer
        // for every bad code, sign-in's refused token, and the 404 for unknown /api paths. A new one fails here until
        // it's added on purpose.
        string[] expected = ["/api/pairing/redeem", "/api/auth/token", "/api/{**path}"];
        Type[] answeringThemselves = [typeof(ProblemHttpResult), typeof(UnauthorizedHttpResult), typeof(NotFound)];

        var answering = ApiEndpoints(await EndpointsAsync())
            .Where(e => e.Metadata.GetMetadata<MethodInfo>() is { } handler
                && ResultTypes(handler.ReturnType).Any(answeringThemselves.Contains))
            .Select(e => e.RoutePattern.RawText!);

        Assert.Equal(expected.Order(StringComparer.Ordinal), answering.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_endpoint_but_the_health_checks_and_the_web_app_is_under_api()
    {
        // Every other path belongs to the web app (D28), so an endpoint outside /api would shadow one of its pages.
        // The web app's own endpoints are told apart by their mark, not by their paths.
        var endpoints = await EndpointsAsync();
        var patterns = ApiEndpoints(endpoints).Select(e => e.RoutePattern.RawText!).ToList();

        Assert.Contains("/api/auth/token", patterns);
        Assert.All(patterns.Where(p => !HealthChecks.Contains(p)),
            p => Assert.StartsWith("/api/", p, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_web_app_mark_covers_only_files_outside_the_api()
    {
        // The mark exempts an endpoint from the API's rules, so it must not fit an API handler: marked endpoints
        // serve files (no handler method) and none is under /api.
        var marked = (await EndpointsAsync()).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<WebApp.Mark>() is not null).ToList();

        Assert.NotEmpty(marked);
        Assert.All(marked, e => Assert.Null(e.Metadata.GetMetadata<MethodInfo>()));
        Assert.All(marked, e => Assert.False(
            e.RoutePattern.RawText!.TrimStart('/').StartsWith("api", StringComparison.OrdinalIgnoreCase),
            $"{e.DisplayName} is marked as the web app's but sits under /api."));
    }

    [Fact]
    public async Task Only_the_listed_endpoints_are_public()
    {
        // Everything needs a signed-in device unless it opts out (D15). A new AllowAnonymous fails here until it's
        // added to this list on purpose. The web app's files are public too (D28), told apart by their mark.
        string[] expected = [.. HealthChecks, "/api/pairing/redeem", "/api/auth/token", "/api/{**path}"];
        var endpoints = await EndpointsAsync();

        var anonymous = ApiEndpoints(endpoints).Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText!);

        Assert.Equal(expected.Order(StringComparer.Ordinal), anonymous.Order(StringComparer.Ordinal));
        Assert.All(endpoints.Where(e => e.Metadata.GetMetadata<WebApp.Mark>() is not null),
            e => Assert.NotNull(e.Metadata.GetMetadata<IAllowAnonymous>()));
    }

    /// <summary>The API's endpoints and the health checks: everything but the web app's files (D28).</summary>
    private static List<RouteEndpoint> ApiEndpoints(IEnumerable<Endpoint> endpoints) =>
        [.. endpoints.OfType<RouteEndpoint>().Where(e => e.Metadata.GetMetadata<WebApp.Mark>() is null)];

    private static Assembly Layer(string name) => new[] { Domain, Contracts, Infrastructure, Api, Ui, Web }.Single(a => a.GetName().Name == name);

    private async Task<IReadOnlyList<Endpoint>> EndpointsAsync()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        return factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;
    }

    private static List<Type> ContractTypes() =>
        [.. Contracts.GetTypes().Where(t => !t.IsNested && t.IsClass && !t.IsAbstract
                                            && t.Namespace?.StartsWith("BudgetManager.Contracts.", StringComparison.Ordinal) == true
                                            && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))];

    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$") is not null;

    /// <summary>What System.Text.Json reads and writes: public properties and fields, and anything marked [JsonInclude].</summary>
    private static IEnumerable<(string Name, Type Type)> SerializedMembers(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var property in type.GetProperties(all).Where(p => p.GetMethod?.IsPublic == true || p.IsDefined(typeof(System.Text.Json.Serialization.JsonIncludeAttribute))))
        {
            yield return (property.Name, property.PropertyType);
        }

        foreach (var field in type.GetFields(all).Where(f => f.IsPublic || f.IsDefined(typeof(System.Text.Json.Serialization.JsonIncludeAttribute))))
        {
            yield return (field.Name, field.FieldType);
        }
    }

    private static bool IsContract(Type type) => ContractTypes().Contains(type);

    private static bool IsListOfContracts(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) && IsContract(type.GetGenericArguments()[0]);

    /// <summary>The results a handler can return: Task/ValueTask unwrapped, and each case of a Results&lt;…&gt; union.</summary>
    private static IEnumerable<Type> ResultTypes(Type type)
    {
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)))
        {
            return ResultTypes(type.GetGenericArguments()[0]);
        }

        return type.IsGenericType && type.GetGenericTypeDefinition().FullName!.StartsWith("Microsoft.AspNetCore.Http.HttpResults.Results`", StringComparison.Ordinal)
            ? type.GetGenericArguments()
            : [type];
    }

    /// <summary>Typed results whose payload, if any, is a contract or a list of contracts; problems for errors.</summary>
    private static bool IsAllowedResult(Type result)
    {
        Type[] withoutPayload = [typeof(NoContent), typeof(NotFound), typeof(ProblemHttpResult), typeof(ValidationProblem), typeof(UnauthorizedHttpResult)];
        if (withoutPayload.Contains(result))
        {
            return true;
        }

        Type[] withPayload = [typeof(Ok<>), typeof(Created<>)];
        return result.IsGenericType && withPayload.Contains(result.GetGenericTypeDefinition())
            && result.GetGenericArguments()[0] is var payload && (IsContract(payload) || IsListOfContracts(payload));
    }

    private static bool IsSimpleOrContract(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return IsSimpleOrContract(underlying);
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            return IsSimpleOrContract(type.GetGenericArguments()[0]);
        }

        // Enums travel as snake_case strings (ContractJson).
        Type[] simple = [typeof(string), typeof(Guid), typeof(bool), typeof(int), typeof(long), typeof(decimal), typeof(DateOnly), typeof(DateTimeOffset)];
        return type.IsEnum || simple.Contains(type) || IsContract(type);
    }
}
