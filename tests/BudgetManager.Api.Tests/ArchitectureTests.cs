using System.Reflection;
using System.Runtime.CompilerServices;
using BudgetManager.Api.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Api.Tests;

/// <summary>
/// The code-structure rules of D25, checked on the compiled assemblies so a broken rule fails CI.
/// Each failure message names the rule and the offending type or reference.
/// </summary>
public class ArchitectureTests(PostgresFixture postgres)
{
    private static readonly Assembly Domain = typeof(Member).Assembly;
    private static readonly Assembly Infrastructure = typeof(ServiceRegistration).Assembly;
    private static readonly Assembly Api = typeof(Authentication).Assembly;

    [Fact]
    public void The_domain_depends_only_on_the_base_library()
    {
        // Pure rules and entities: no EF Core, ASP.NET, Npgsql or Microsoft.Extensions, so they stay fast and
        // easy to test (and to mutation-test).
        var foreign = References(Domain).Where(name => !name.StartsWith("System", StringComparison.Ordinal) && name is not "netstandard");

        Assert.Empty(foreign);
    }

    [Theory]
    [InlineData("BudgetManager.Domain", new string[0])]
    [InlineData("BudgetManager.Infrastructure", new[] { "BudgetManager.Domain" })]
    [InlineData("BudgetManager.Api", new[] { "BudgetManager.Domain", "BudgetManager.Infrastructure" })]
    public void Layers_depend_only_inward(string layer, string[] allowed)
    {
        var assembly = new[] { Domain, Infrastructure, Api }.Single(a => a.GetName().Name == layer);

        var project = References(assembly).Where(name => name.StartsWith("BudgetManager.", StringComparison.Ordinal));

        Assert.Empty(project.Except(allowed));
    }

    [Fact]
    public void The_api_never_uses_the_database_directly()
    {
        // Endpoints call Infrastructure services; queries live there, next to their tests against Postgres.
        // Any use of EF Core (a DbSet, a query, Database.*) in the API would add one of these references.
        var data = References(Api).Where(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                                                 || name.StartsWith("Npgsql", StringComparison.Ordinal));

        Assert.Empty(data);
    }

    [Fact]
    public void Every_type_lives_in_a_feature_folder()
    {
        // BudgetManager.<Layer>.<Feature>[.…]: code is grouped by feature (Members, Categories, Budgeting, …), not
        // piled into the layer's root. Only the composition roots sit at the top.
        string[] roots = ["BudgetManager.Infrastructure.ServiceRegistration"];

        var misplaced = new[] { Domain, Infrastructure, Api }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Namespace is { } ns && ns.StartsWith("BudgetManager.", StringComparison.Ordinal))
            .Where(t => !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) && !t.IsNested)
            .Where(t => t.Namespace!.Split('.').Length < 3 && !roots.Contains(t.FullName))
            .Select(t => t.FullName);

        Assert.Empty(misplaced);
    }

    [Fact]
    public void Http_contracts_carry_only_simple_values()
    {
        // Requests and responses are records named *Request / *Response, built from simple values and other
        // contracts. Never an entity: that would let a client post fields like role or revoked_at (over-posting)
        // and send token hashes back out.
        var problems = Contracts()
            .SelectMany(c => c.GetProperties().Select(p => (Contract: c, Property: p)))
            .Where(x => !IsSimpleOrContract(x.Property.PropertyType))
            .Select(x => $"{x.Contract.Name}.{x.Property.Name}: {x.Property.PropertyType}");

        Assert.Empty(problems);
    }

    [Fact]
    public async Task Every_request_body_is_a_contract()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        var bodies = endpoints.SelectMany(e => e.Metadata.OfType<IAcceptsMetadata>().Select(m => (Endpoint: e.DisplayName, m.RequestType)))
            .Where(x => x.RequestType is not null)
            .ToList();

        Assert.NotEmpty(bodies); // the check is looking at real endpoints
        Assert.All(bodies, x => Assert.True(Contracts().Contains(x.RequestType!), $"{x.Endpoint} reads a {x.RequestType}, not a *Request contract."));
    }

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!);

    private static HashSet<Type> Contracts() =>
        [.. Api.GetExportedTypes().Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal) || t.Name.EndsWith("Response", StringComparison.Ordinal))];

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

        Type[] simple = [typeof(string), typeof(Guid), typeof(bool), typeof(int), typeof(long), typeof(decimal), typeof(DateOnly), typeof(DateTimeOffset)];
        return simple.Contains(type) || Contracts().Contains(type);
    }
}
