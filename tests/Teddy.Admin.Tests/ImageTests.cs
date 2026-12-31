using Teddy.Testing;

namespace Teddy.Admin.Tests;

public class ImageTests
{
    /// <summary>
    /// The server's compose.yaml runs the admin tool by its name from before #116, so images from before and after it
    /// both work there (D28): without the link, a deploy's migration step would fail.
    /// </summary>
    [Fact]
    public void The_image_has_the_admin_tool_at_the_path_production_runs()
    {
        var compose = File.ReadAllText(Path.Combine(Repository.Root, "deploy", "compose.yaml"));
        var dockerfile = File.ReadAllText(Path.Combine(Repository.Root, "Dockerfile"));

        Assert.Contains("""entrypoint: ["/app/admin/BudgetManager.Admin"]""", compose, StringComparison.Ordinal);
        Assert.Contains("RUN ln -s Teddy.Admin /out/admin/BudgetManager.Admin", dockerfile, StringComparison.Ordinal);
        Assert.Contains("COPY --from=build /out/admin /app/admin", dockerfile, StringComparison.Ordinal);
    }
}
