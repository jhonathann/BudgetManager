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
    /// closures and state machines. Passing a context around adds no EF reference, so this catches it.
    /// </summary>
    public static IEnumerable<string> DbContextUses(Assembly assembly) =>
        from type in assembly.GetTypes()
        from member in type.GetMembers(Declared)
        from used in TypesIn(member)
        where typeof(DbContext).IsAssignableFrom(used)
        select $"{type.FullName}.{member.Name}";

    /// <summary>Public methods that return IQueryable: a query handed out would be finished outside Infrastructure.</summary>
    public static IEnumerable<string> PublicQueryables(Assembly assembly) =>
        from type in assembly.GetExportedTypes()
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        where Unwrap(method.ReturnType).Any(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IQueryable<>))
        select $"{type.FullName}.{method.Name}";

    /// <summary>
    /// Types outside a feature folder: everything written by hand must be in
    /// <c>&lt;AssemblyName&gt;.&lt;Feature&gt;[.…]</c>, except the listed roots (composition roots and the like).
    /// </summary>
    public static IEnumerable<string> TypesOutsideFeatureFolders(Assembly assembly, params string[] roots)
    {
        var prefix = assembly.GetName().Name + ".";
        return assembly.GetTypes()
            .Where(t => !t.IsNested && !IsGenerated(t))
            .Where(t => t.Namespace is not null) // only the top-level Program; CA1050 refuses any other
            .Where(t => !roots.Contains(t.FullName))
            .Where(t => !t.Namespace!.StartsWith(prefix, StringComparison.Ordinal))
            .Select(t => t.FullName!);
    }

    private static bool IsGenerated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || type.IsDefined(typeof(GeneratedCodeAttribute), inherit: false);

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
