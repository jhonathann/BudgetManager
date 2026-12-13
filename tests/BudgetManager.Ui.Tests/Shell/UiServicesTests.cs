using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

public class UiServicesTests
{
    [Fact]
    public void The_screens_call_the_api_at_the_address_the_host_gives()
    {
        using var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/")).BuildServiceProvider();
        using var scope = services.CreateScope();

        Assert.Equal(new Uri("https://budget.example/"), scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress);
    }
}
