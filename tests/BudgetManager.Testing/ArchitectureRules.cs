using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Testing;

/// <summary>
/// The mechanical rules of D25, as queries over a compiled assembly. Each returns what breaks the rule
/// (empty when it holds), so a test can assert it is empty and the failure names the offender.
/// </summary>
public static class ArchitectureRules
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The project assemblies (BudgetManager.*) this one references.</summary>
    public static IEnumerable<string> ProjectReferences(Assembly assembly) =>
        References(assembly).Where(name => name.StartsWith("BudgetManager.", StringComparison.Ordinal));

    /// <summary>References to anything but .NET itself (the shared framework next to System.Private.CoreLib).</summary>
    public static IEnumerable<string> NonFrameworkReferences(Assembly assembly)
    {
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return References(assembly).Where(name => !File.Exists(Path.Combine(framework, name + ".dll")));
    }

    /// <summary>References to EF Core or Npgsql: any query, DbSet or Database.* use adds one.</summary>
    public static IEnumerable<string> DataAccessReferences(Assembly assembly) =>
        References(assembly).Where(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                                           || name.StartsWith("Npgsql", StringComparison.Ordinal));

    /// <summary>
    /// Members that hold or pass a DbContext (fields, properties, parameters, return values), including in
    /// closures. Passing a context around adds no EF reference, so this catches it. Not caught: a context
    /// resolved into a local that never lives across an await (no field for it in a Release build); that
    /// needs reading IL, so it is left to the design review.
    /// </summary>
    public static IEnumerable<string> DbContextUses(Assembly assembly) =>
        from type in assembly.GetTypes()
        from member in type.GetMembers(Declared)
        from used in TypesIn(member)
        where typeof(DbContext).IsAssignableFrom(used)
        select $"{type.FullName}.{member.Name}";

    /// <summary>
    /// Public members that hand out a query (IQueryable, IOrderedQueryable, DbSet, …): it would be finished
    /// outside Infrastructure. The DbContext itself is covered by <see cref="DbContextUses"/>.
    /// </summary>
    public static IEnumerable<string> PublicQueryables(Assembly assembly) =>
        from type in assembly.GetExportedTypes()
        where !typeof(DbContext).IsAssignableFrom(type)
        from member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        where member is MethodInfo or PropertyInfo or FieldInfo
        from used in TypesIn(member)
        where typeof(IQueryable).IsAssignableFrom(used)
        select $"{type.FullName}.{member.Name}";

    /// <summary>
    /// Types outside a feature folder: everything written by hand must be in
    /// <c>&lt;AssemblyName&gt;.&lt;Feature&gt;[.…]</c>, except the listed roots (composition roots and the like).
    /// </summary>
    public static IEnumerable<string> TypesOutsideFeatureFolders(Assembly assembly, params string[] roots)
    {
        var prefix = assembly.GetName().Name + ".";
        var entryPoint = assembly.EntryPoint?.DeclaringType; // the top-level Program has no namespace
        return assembly.GetTypes()
            .Where(t => !t.IsNested && !IsGenerated(t) && t != entryPoint)
            .Where(t => !roots.Contains(t.FullName))
            .Where(t => t.Namespace is null || !t.Namespace.StartsWith(prefix, StringComparison.Ordinal))
            .Select(t => t.FullName!);
    }

    /// <summary>
    /// Written by a tool: marked as generated; embedded by Roslyn or a source generator (marked with Roslyn's
    /// EmbeddedAttribute, or that attribute itself); the coverage tool's trackers (on Linux it instruments the
    /// assemblies on disk); or Razor's type-inference helpers for generic components, in its reserved
    /// __Blazor namespace, which nothing hand-written uses. The others are matched by marks a hand-written type
    /// doesn't carry, not by namespace. (Razor's _Imports class is listed as a root by the test instead.)
    /// </summary>
    private static bool IsGenerated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || type.IsDefined(typeof(GeneratedCodeAttribute), inherit: false)
        || type.FullName == EmbeddedAttribute || type.GetCustomAttributesData().Any(a => a.AttributeType.FullName == EmbeddedAttribute)
        || type.Namespace?.StartsWith("Microsoft.CodeCoverage.", StringComparison.Ordinal) == true
        || type.Namespace?.StartsWith("__Blazor.", StringComparison.Ordinal) == true;

    private const string EmbeddedAttribute = "Microsoft.CodeAnalysis.EmbeddedAttribute";

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!);

    private static IEnumerable<Type> TypesIn(MemberInfo member) => member switch
    {
        FieldInfo field => Unwrap(field.FieldType),
        PropertyInfo property => Unwrap(property.PropertyType),
        MethodBase method => method.GetParameters().SelectMany(p => Unwrap(p.ParameterType))
            .Concat(method is MethodInfo m ? Unwrap(m.ReturnType) : []),
        _ => [],
    };

    /// <summary>A type and everything it is built from: generic arguments, element types (Task&lt;X&gt; → X).</summary>
    private static IEnumerable<Type> Unwrap(Type type)
    {
        yield return type;
        if (type.HasElementType)
        {
            foreach (var inner in Unwrap(type.GetElementType()!))
            {
                yield return inner;
            }
        }

        if (type.IsGenericType)
        {
            foreach (var inner in type.GetGenericArguments().SelectMany(Unwrap))
            {
                yield return inner;
            }
        }
    }
}
