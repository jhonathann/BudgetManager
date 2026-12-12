using System.Reflection;
using BudgetManager.Api.Auth;
using BudgetManager.Contracts;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Testing.ArchitectureRules;

namespace BudgetManager.Api.Tests;

/// <summary>
/// The code-structure rules of D25, checked on the compiled assemblies so a broken rule fails CI. Each failure
/// names the rule's offender. The admin tool's share of these rules is in BudgetManager.Admin.Tests.
/// </summary>
public class ArchitectureTests(PostgresFixture postgres)
{
    private static readonly Assembly Domain = typeof(Member).Assembly;
    private static readonly Assembly Contracts = typeof(ContractJson).Assembly;
    private static readonly Assembly Infrastructure = typeof(ServiceRegistration).Assembly;
    private static readonly Assembly Api = typeof(Authentication).Assembly;

    public static TheoryData<string, string[]> Layers => new()
    {
        { "BudgetManager.Domain", [] },
        { "BudgetManager.Contracts", ["BudgetManager.Domain"] },
        { "BudgetManager.Infrastructure", ["BudgetManager.Domain"] },
        { "BudgetManager.Api", ["BudgetManager.Domain", "BudgetManager.Contracts", "BudgetManager.Infrastructure"] },
    };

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
    }

    [Fact]
    public void Contracts_are_sealed_records_of_simple_values()
    {
        // Requests and responses carry simple values and other contracts, never an entity: that would let a
        // client post fields like role or revoked_at (over-posting) and send token hashes back out.
        var contracts = ContractTypes();
        Assert.NotEmpty(contracts);

        var notRecords = contracts.Where(c => !c.IsSealed || c.BaseType != typeof(object) || !IsRecord(c)).Select(c => c.Name);
        var badProperties = contracts
            .SelectMany(c => c.GetProperties().Select(p => (Contract: c, Property: p)))
            .Where(x => !IsSimpleOrContract(x.Property.PropertyType))
            .Select(x => $"{x.Contract.Name}.{x.Property.Name}: {x.Property.PropertyType}");

        Assert.Empty(notRecords);
        Assert.Empty(badProperties);
    }

    [Fact]
    public void Every_public_contracts_type_is_a_request_or_response()
    {
        var others = Contracts.GetTypes()
            .Where(t => !t.IsNested && t.Namespace is not null && t != typeof(ContractJson) && !t.Name.StartsWith('<'))
            .Where(t => !BaseName(t).EndsWith("Request", StringComparison.Ordinal) && !BaseName(t).EndsWith("Response", StringComparison.Ordinal))
            .Select(t => t.FullName);

        Assert.Empty(others);
    }

    [Fact]
    public async Task Every_request_body_is_a_contract()
    {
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
        // Handlers return typed results (Results<Ok<XResponse>, ProblemHttpResult>), so every response type is
        // known. An untyped IResult handler declares none and fails here, so nothing can slip past this check.
        var handlers = (await EndpointsAsync()).Where(e => e.Metadata.GetMetadata<MethodInfo>() is not null).ToList();
        Assert.NotEmpty(handlers);

        var problems = new List<string>();
        foreach (var endpoint in handlers)
        {
            var produced = endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().ToList();
            if (produced.Count == 0)
            {
                problems.Add($"{endpoint.DisplayName} returns an untyped result; use TypedResults.");
            }

            problems.AddRange(produced
                .Where(p => p.Type is not null && p.Type != typeof(void) && !typeof(ProblemDetails).IsAssignableFrom(p.Type) && !IsContract(p.Type) && !IsListOfContracts(p.Type))
                .Select(p => $"{endpoint.DisplayName} returns a {p.Type}, not a contract."));
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Configuring_json_needs_options() =>
        Assert.Throws<ArgumentNullException>(() => ContractJson.Configure(null!));

    private static Assembly Layer(string name) => new[] { Domain, Contracts, Infrastructure, Api }.Single(a => a.GetName().Name == name);

    private async Task<IReadOnlyList<Endpoint>> EndpointsAsync()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        return factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;
    }

    private static List<Type> ContractTypes() =>
        [.. Contracts.GetTypes().Where(t => !t.IsNested && t.Namespace is not null && t.IsClass && t != typeof(ContractJson) && !t.Name.StartsWith('<'))];

    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$") is not null;

    private static string BaseName(Type type) => type.Name.Split('`')[0];

    private static bool IsContract(Type type) =>
        type.Assembly == Contracts && ContractTypes().Contains(type.IsGenericType ? type.GetGenericTypeDefinition() : type)
        && type.GetGenericArguments().All(IsSimpleOrContract);

    private static bool IsListOfContracts(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) && IsContract(type.GetGenericArguments()[0]);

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
