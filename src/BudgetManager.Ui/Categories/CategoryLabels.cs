using BudgetManager.Domain.Categories;

namespace BudgetManager.Ui.Categories;

/// <summary>How a category's kind reads on screen, in Spanish (D28), with what it means on Inicio. A new kind fails loudly here.</summary>
public static class CategoryLabels
{
    public static string Kind(CategoryKind kind) => kind switch
    {
        CategoryKind.Spending => "Del mes",
        CategoryKind.Fund => "Fondo",
        CategoryKind.Savings => "Ahorro",
        _ => throw Unknown(kind),
    };

    public static string KindHint(CategoryKind kind) => kind switch
    {
        CategoryKind.Spending => "Para gastar cada mes: avisa al acercarse al límite.",
        CategoryKind.Fund => "Se acumula de un mes a otro: gastarlo o no está bien.",
        CategoryKind.Savings => "Dinero guardado: al llegar a su meta, «Meta cumplida».",
        _ => throw Unknown(kind),
    };

    private static ArgumentOutOfRangeException Unknown(CategoryKind kind) =>
        new(nameof(kind), kind, $"No Spanish label for {nameof(CategoryKind)}.{kind}.");
}
