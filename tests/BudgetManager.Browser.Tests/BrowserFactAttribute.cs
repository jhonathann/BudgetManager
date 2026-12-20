using System.Runtime.CompilerServices;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A browser test (D31). They run apart, after the other tests (scripts/coverage.sh sets BROWSER_TESTS=1), so nothing
/// else competes with the browser for the machine; a plain <c>dotnet test</c> lists them as skipped.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BrowserFactAttribute : FactAttribute
{
    public BrowserFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = "Browser tests run apart: set BROWSER_TESTS=1 (scripts/coverage.sh does).";
        SkipUnless = nameof(Enabled);
        SkipType = typeof(BrowserFactAttribute);
    }

    /// <summary>Why a browser test's app, browser or database isn't there: a plain [Fact] ran it in the other tests' run.</summary>
    internal const string NotStarted =
        "Not started: browser tests are marked [BrowserFact] and run with BROWSER_TESTS=1 (docs/development.md, \"Browser tests\").";

    /// <summary>Whether this run is for the browser tests.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("BROWSER_TESTS") == "1";
}
