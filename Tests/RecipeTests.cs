using System;
using System.Reflection;

namespace WarfareTweaks.Tests;

internal static partial class Program
{
    private static void RunRecipeTests()
    {
        Run("runtime: fixed upgrader fee remains one at every quality", () =>
        {
            Type row = Assembly.Load("assembly_valheim").GetType("Piece+Requirement", true)!;
            object template = MakeRecipeRequirement(row, true, 1, 0, false);
            object target = MakeRecipeRequirement(row, true, 3, 5, true);
            Equal(true, Invoke("WarfareThrowableCompat", "HasUpgradeCost", template));
            row.GetField("m_extraAmountOnlyOneIngredient")!.SetValue(template, 3);
            for (int pass = 0; pass < 2; pass++)
            {
                Invoke("WarfareThrowableCompat", "ApplyTemplateUpgradeCost", target, template);
                Equal(false, row.GetField("m_recover")!.GetValue(target));
                Equal(3, row.GetField("m_extraAmountOnlyOneIngredient")!.GetValue(target));
                foreach (int quality in new[] { 2, 3, 4, 5 })
                    Equal(1, row.GetMethod("GetAmount")!.Invoke(target, new object[] { quality }));
            }
        });
        Run("runtime: ordinary axe recipe preserves crafting amount and recovery", () =>
        {
            Type row = Assembly.Load("assembly_valheim").GetType("Piece+Requirement", true)!;
            object template = MakeRecipeRequirement(row, false, 20, 2, false);
            object target = MakeRecipeRequirement(row, false, 5, 0, true);
            Equal(false, Invoke("WarfareThrowableCompat", "HasUpgradeCost", target));
            Invoke("WarfareThrowableCompat", "ApplyTemplateUpgradeCost", target, template);
            Equal(true, row.GetField("m_recover")!.GetValue(target));
            Equal(5, row.GetMethod("GetAmount")!.Invoke(target, new object[] { 1 }));
            Equal(2, row.GetMethod("GetAmount")!.Invoke(target, new object[] { 2 }));
            Equal(4, row.GetMethod("GetAmount")!.Invoke(target, new object[] { 3 }));
        });
    }

    private static object MakeRecipeRequirement(Type row, bool upgrader, int amount, int perLevel, bool recover)
    {
        object result = Activator.CreateInstance(row)!;
        row.GetField("m_upgraderResource")!.SetValue(result, upgrader);
        row.GetField("m_amount")!.SetValue(result, amount);
        row.GetField("m_amountPerLevel")!.SetValue(result, perLevel);
        row.GetField("m_recover")!.SetValue(result, recover);
        return result;
    }
}
