using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace WarfareTweaks.Tests;

internal static partial class Program
{
    private static void RunThrowableStackTests()
    {
        Assembly valheim = Assembly.Load("assembly_valheim");
        Type inventoryType = valheim.GetType("Inventory", true)!;
        Type itemType = valheim.GetType("ItemDrop+ItemData", true)!;
        Run("metadata: inventory deserializer restores throwing axe quantity at the original stack assignment", () =>
        {
            MethodInfo add = inventoryType.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .Single(m => m.Name == "AddItem" && m.GetParameters().Length == 14 && m.GetParameters()[0].ParameterType == typeof(int));
            var code = (IEnumerable)Invoke("InventoryLoadWarfareThrowableStackPatch", "Transpiler", GetOriginalInstructions(add))!;
            object[] instructions = code.Cast<object>().ToArray();
            FieldInfo operand = instructions[0].GetType().GetField("operand")!;
            int location = Array.FindIndex(instructions, op => (operand.GetValue(op) as MethodInfo)?.Name == "GetSavedStackSize");
            Check(location >= 0 && (operand.GetValue(instructions[location + 1]) as FieldInfo)?.Name == "m_stack",
                "Expected the quantity-preserving call at the original stack assignment.");
        });
        Run("runtime: pending axe stack survives preparation, full inventory and item serialization", () =>
        {
            object item = MakeThrowable(itemType);
            object shared = itemType.GetField("m_shared")!.GetValue(item)!;
            FieldInfo count = itemType.GetField("m_stack")!;
            FieldInfo limit = shared.GetType().GetField("m_maxStackSize")!;
            FieldInfo equipped = itemType.GetField("m_equipped")!;
            FieldInfo dataField = itemType.GetField("m_customData")!;
            var custom = (Dictionary<string, string>)dataField.GetValue(item)!;
            custom["owner"] = "original";
            count.SetValue(item, 7);
            equipped.SetValue(item, true);
            limit.SetValue(shared, 100);
            Invoke("WarfareThrowableCompat", "PrepareWeaponForUse", item);
            Invoke("WarfareThrowableCompat", "PrepareWeaponForUse", item);
            Equal(1, limit.GetValue(shared));
            Equal(7, count.GetValue(item));
            Equal(7, Invoke("WarfareThrowableCompat", "GetSavedStackSize", 7, item));
            Equal(false, Invoke("InventoryGuiUpgradeWarfareThrowableStackPatch", "Prefix", item));
            object?[] socketArgs = { item, true };
            Invoke("JewelcraftingThrowableCompat", "IsSocketableItemPostfix", socketArgs);
            Equal(false, socketArgs[1]);

            object inventory = Activator.CreateInstance(inventoryType, "stack", null, 1, 1)!;
            MethodInfo getAll = inventoryType.GetMethod("GetAllItems", Type.EmptyTypes)!;
            IList items = (IList)getAll.Invoke(inventory, null)!;
            items.Add(item);
            Equal(false, Invoke("WarfareThrowableCompat", "TrySeparateForEquip", inventory, item));
            Equal(7, count.GetValue(item));

            Type package = valheim.GetType("ZPackage", true)!;
            Type format = valheim.GetType("Version+Item", true)!;
            object bytes = Activator.CreateInstance(package)!;
            itemType.GetMethod("Save", new[] { package })!.Invoke(item, new[] { bytes });
            package.GetMethod("SetPos")!.Invoke(bytes, new object[] { 0 });
            object reopened = MakeThrowable(itemType);
            itemType.GetMethod("Load", new[] { package, itemType, format })!
                .Invoke(null, new[] { bytes, reopened, Enum.Parse(format, "NewCheats") });
            Equal(7, count.GetValue(reopened));
            Equal(true, equipped.GetValue(reopened));
            Equal("original", ((Dictionary<string, string>)dataField.GetValue(reopened)!)["owner"]);
            count.SetValue(reopened, 1);
            Equal(true, Invoke("InventoryGuiUpgradeWarfareThrowableStackPatch", "Prefix", reopened));

            object ordinary = MakeThrowable(itemType);
            object otherShared = itemType.GetField("m_shared")!.GetValue(ordinary)!;
            limit.SetValue(otherShared, 1);
            FieldInfo skill = otherShared.GetType().GetField("m_skillType")!;
            skill.SetValue(otherShared, Enum.ToObject(skill.FieldType, 0));
            Equal(1, Invoke("WarfareThrowableCompat", "GetSavedStackSize", 7, ordinary));
        });
    }
}
