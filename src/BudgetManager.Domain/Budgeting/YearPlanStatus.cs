namespace BudgetManager.Domain.Budgeting;

/// <summary>How a category reads in «Resumen»'s «Presupuesto frente a lo gastado» (D34, <see cref="YearFigures.PlanStatus"/>).</summary>
public enum YearPlanStatus
{
    /// <summary>A «Del mes» or fund category without a plan in the closed months nor money carried in, and not short: «Sin presupuesto».</summary>
    NoBudget,

    /// <summary>A «Del mes» or fund category whose last closed month ended short, carried on: «Excedido».</summary>
    Over,

    /// <summary>A «Del mes» or fund category with a plan or money carried in, not short: «Dentro».</summary>
    Within,

    /// <summary>A savings category without a target in the closed months: «Sin meta».</summary>
    NoTarget,

    /// <summary>A savings category with a target: what it put away of it.</summary>
    Target,
}
