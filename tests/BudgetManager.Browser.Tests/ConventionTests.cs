using System.Reflection;

namespace BudgetManager.Browser.Tests;

/// <summary>This project's own rule (D31): its tests run apart, so each one is a [BrowserFact].</summary>
public class ConventionTests
{
    [Fact]
    public void Every_test_here_is_a_browser_test()
    {
        var plain = typeof(BrowserTest).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<FactAttribute>().Any(a => a is not BrowserFactAttribute) && m.DeclaringType != typeof(ConventionTests))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Empty(plain);
    }
}
