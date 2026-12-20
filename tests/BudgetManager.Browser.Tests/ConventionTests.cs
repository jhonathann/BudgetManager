using System.Reflection;

namespace BudgetManager.Browser.Tests;

/// <summary>This project's own rule (D31): its tests run apart, so each one is a [BrowserFact] in a <see cref="BrowserTest"/>.</summary>
public class ConventionTests
{
    private const BindingFlags Every = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void Every_test_here_is_a_browser_test_in_a_BrowserTest()
    {
        var wrong = typeof(BrowserTest).Assembly.GetTypes()
            .Where(t => t != typeof(ConventionTests))
            .SelectMany(t => t.GetMethods(Every))
            .Where(m => m.GetCustomAttributes<FactAttribute>().Any(a => a is not BrowserFactAttribute || !m.DeclaringType!.IsAssignableTo(typeof(BrowserTest))))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Empty(wrong);
    }
}
