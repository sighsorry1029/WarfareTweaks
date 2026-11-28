using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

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

    private static void RunForgeUpgradeContractTest(string warfarePath)
    {
        Run("metadata: Forge exemption applies only to Warfare's unique upgrade hide-map load", () =>
        {
            Assembly warfare = Assembly.LoadFrom(Path.GetFullPath(warfarePath));
            Type item = warfare.GetType("ItemManager.Item", throwOnError: true)!;
            MethodInfo prefix = item.GetMethod("Patch_GetAvailableRecipesPrefix", StaticMembers)!;
            FieldInfo upgradeMap = item.GetField("hiddenUpgradeRecipes", StaticMembers)!;
            FieldInfo craftMap = item.GetField("hiddenCraftRecipes", StaticMembers)!;
            IList original = (IList)GetOriginalInstructions(prefix);
            Type instruction = original[0]!.GetType();
            FieldInfo operand = instruction.GetField("operand")!;
            FieldInfo opcode = instruction.GetField("opcode")!;
            MethodInfo filter = RuntimeType("WarfareItemManagerSyncCompat").GetMethod("FilterForgeUpgradeRecipes", StaticMembers)!;
            bool Loads(object ins, FieldInfo field) =>
                Equals(opcode.GetValue(ins), OpCodes.Ldsfld) && Equals(operand.GetValue(ins), field);
            int load = original.IndexOf(original.Cast<object>().Single(ins => Loads(ins, upgradeMap)));
            Check(original.Cast<object>().Any(ins => Loads(ins, craftMap)), "Warfare's craft-tab branch is missing.");
            object[] patched = ((IEnumerable)Invoke("WarfareItemManagerSyncCompat",
                "FilterForgeUpgradeRecipesTranspiler", original, prefix)!).Cast<object>().ToArray();
            Equal(original.Count + 1, patched.Length);
            Equal(OpCodes.Call, opcode.GetValue(patched[load + 1]));
            Equal(filter, operand.GetValue(patched[load + 1]));
            for (int i = 0; i < original.Count; ++i)
            {
                object after = patched[i <= load ? i : i + 1];
                Equal(opcode.GetValue(original[i]), opcode.GetValue(after));
                Equal(operand.GetValue(original[i]), operand.GetValue(after));
            }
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
