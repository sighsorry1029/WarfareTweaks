using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace WarfareTweaks;

[HarmonyPatch(typeof(FejdStartup), "Awake")]
internal static class FejdStartupAwakeWarfareItemManagerSyncCompatPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix()
    {
        WarfareItemManagerSyncCompat.RegisterMissingRecipeConfigs();
    }
}

[HarmonyPatch(typeof(ObjectDB), "Awake")]
internal static class ObjectDbAwakeWarfareTweaksPatch
{
    private static void Postfix(ObjectDB __instance)
    {
        WarfareTweaksPlugin.ApplyToObjectDb(__instance);
    }
}

[HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
internal static class ObjectDbCopyOtherDbWarfareTweaksPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(ObjectDB __instance)
    {
        WarfareTweaksPlugin.ApplyToObjectDb(__instance);
    }
}

[HarmonyPatch(typeof(ZNetScene), "Awake")]
[HarmonyAfter(WarfareTweaksCompat.WarfareFireAndIceGuid)]
internal static class ZNetSceneAwakeWarfareTweaksPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(ZNetScene __instance)
    {
        WarfareTweaksPlugin.ApplyToZNetScene(__instance);
    }
}

[HarmonyPatch(typeof(SEMan), nameof(SEMan.ApplyStatusEffectSpeedMods))]
internal static class SeManApplyStatusEffectSpeedModsWarfareEffectsPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(SEMan __instance, ref float speed)
    {
        WarfareCompat.ApplyWarfareSpeedModifiers(__instance, ref speed);
    }
}

[HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip), new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
internal static class ItemDataGetTooltipWarfareTweaksFallbackTooltipPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(ItemDrop.ItemData item, ref string __result)
    {
        WarfareCompat.AppendMissingConfiguredEffectTooltips(item, ref __result);
        if (WarfareThrowableCompat.IsLegacyStack(item))
        {
            __result += "\n" + WarfareTweaksLocalization.Format("$wt_throwable_legacy_stack",
                "{0} axes in this stack. Separate one to upgrade or socket it.", item.m_stack);
        }
    }
}

[HarmonyPatch(typeof(Projectile), nameof(Projectile.Setup))]
internal static class ProjectileSetupWarfareThrowablePatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Projectile __instance)
    {
        WarfareThrowableCompat.PrepareProjectileIfNeeded(__instance);
    }
}

[HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit))]
internal static class ProjectileOnHitWarfareTweaksPatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Projectile __instance, out ProjectileHitContextScope __state)
    {
        WarfareTweaksProjectileHitContext.Scope projectileScope =
            WarfareTweaksProjectileHitContext.Begin(__instance);
        __state = new ProjectileHitContextScope(projectileScope, default);
        __state = new ProjectileHitContextScope(
            projectileScope,
            DirectWeaponHitContextSystem.BeginProjectileHit(__instance));
        WarfareThrowableCompat.PrepareProjectileIfNeeded(__instance);
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(ProjectileHitContextScope __state)
    {
        DirectWeaponHitContextSystem.End(__state.DirectHitScope);
        WarfareTweaksProjectileHitContext.End(__state.ProjectileScope);
    }

    private static Exception? Finalizer(Exception? __exception, ProjectileHitContextScope __state)
    {
        DirectWeaponHitContextSystem.End(__state.DirectHitScope);
        WarfareTweaksProjectileHitContext.End(__state.ProjectileScope);

        return __exception;
    }

    private readonly struct ProjectileHitContextScope
    {
        public ProjectileHitContextScope(
            WarfareTweaksProjectileHitContext.Scope projectileScope,
            DirectWeaponHitContextSystem.Scope directHitScope)
        {
            ProjectileScope = projectileScope;
            DirectHitScope = directHitScope;
        }

        public WarfareTweaksProjectileHitContext.Scope ProjectileScope { get; }

        public DirectWeaponHitContextSystem.Scope DirectHitScope { get; }
    }
}

[HarmonyPatch(typeof(Destructible), nameof(Destructible.Damage))]
internal static class DestructibleDamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(MineRock), nameof(MineRock.Damage))]
internal static class MineRockDamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(MineRock5), nameof(MineRock5.Damage))]
internal static class MineRock5DamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(TreeBase), nameof(TreeBase.Damage))]
internal static class TreeBaseDamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
        WarfareThrowableCompat.ApplyProjectileWoodCuttingSkillIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(TreeLog), nameof(TreeLog.Damage))]
internal static class TreeLogDamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
        WarfareThrowableCompat.ApplyProjectileWoodCuttingSkillIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Damage))]
internal static class WearNTearDamageWarfareThrowablePatch
{
    private static void Prefix(HitData hit)
    {
        WarfareThrowableCompat.ApplyProjectileToolTierIfNeeded(hit);
    }
}

[HarmonyPatch(typeof(InventoryGui), "UpdateRecipeList", new[] { typeof(List<Recipe>) })]
internal static class InventoryGuiUpdateRecipeListWarfareThrowableUpgradePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(InventoryGui __instance, List<Recipe> recipes)
    {
        WarfareThrowableCompat.PrepareUpgradeRecipeList(recipes, !__instance.InCraftTab());
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem), new[] { typeof(int), typeof(int), typeof(float),
    typeof(Vector2i), typeof(bool), typeof(int), typeof(int), typeof(long), typeof(string),
    typeof(Dictionary<string, string>), typeof(int), typeof(bool), typeof(bool), typeof(bool) })]
internal static class InventoryLoadWarfareThrowableStackPatch
{
    internal static bool PreservesSavedStacks { get; private set; }

    // Both current and legacy inventory formats use this overload. Preserve the
    // count at deserialization, before the game places the item and fires Changed.
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> code = new(instructions);
        FieldInfo shared = typeof(ItemDrop.ItemData).GetField(nameof(ItemDrop.ItemData.m_shared))!;
        FieldInfo limit = typeof(ItemDrop.ItemData.SharedData).GetField(nameof(ItemDrop.ItemData.SharedData.m_maxStackSize))!;
        FieldInfo count = typeof(ItemDrop.ItemData).GetField(nameof(ItemDrop.ItemData.m_stack))!;
        MethodInfo min = typeof(Mathf).GetMethod(nameof(Mathf.Min), new[] { typeof(int), typeof(int) })!;
        int match = -1;
        for (int i = 0; i + 3 < code.Count; ++i)
        {
            if (!code[i].LoadsField(shared) || !code[i + 1].LoadsField(limit) ||
                !code[i + 2].Calls(min) || !code[i + 3].StoresField(count))
            {
                continue;
            }
            if (match >= 0)
            {
                match = -1;
                break;
            }
            match = i;
        }

        PreservesSavedStacks = match >= 0;
        if (PreservesSavedStacks)
        {
            // Keep branch targets and exception boundaries on their original instructions.
            code[match].opcode = code[match + 1].opcode = OpCodes.Nop;
            code[match].operand = code[match + 1].operand = null;
            code[match + 2].operand = typeof(WarfareThrowableCompat).GetMethod(nameof(WarfareThrowableCompat.GetSavedStackSize),
                BindingFlags.Static | BindingFlags.NonPublic);
        }
        else
        {
            WarfareTweaksWarningLog.LogOnce("throwable_load_stack_clamp",
                "Saved item stack clamp was not recognized. Keeping the original throwing axe stack limits.");
        }
        return code;
    }
}

[HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.CanRemoveFromStack))]
internal static class ItemDataSplitWarfareThrowableStackPatch
{
    private static void Postfix(ItemDrop.ItemData __instance, ref bool __result)
    {
        if (!__result && WarfareThrowableCompat.IsLegacyStack(__instance))
        {
            __result = true;
        }
    }
}

[HarmonyPatch(typeof(Humanoid), nameof(Humanoid.EquipItem))]
internal static class HumanoidEquipWarfareThrowableStackPatch
{
    private static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)
    {
        if (!WarfareThrowableCompat.IsLegacyStack(item) || __instance is not Player player ||
            player != Player.m_localPlayer || WarfareThrowableCompat.TrySeparateForEquip(player.GetInventory(), item))
        {
            return true;
        }
        player.Message(MessageHud.MessageType.Center, "$inventory_needspace");
        return false;
    }
}

[HarmonyPatch(typeof(InventoryGui), "AddRecipeToList")]
internal static class InventoryGuiListWarfareThrowableStackPatch
{
    private static bool Prefix(ItemDrop.ItemData item)
    {
        return !WarfareThrowableCompat.IsLegacyStack(item);
    }
}

[HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
internal static class InventoryGuiUpgradeWarfareThrowableStackPatch
{
    private static bool Prefix(ItemDrop.ItemData? ___m_craftUpgradeItem)
    {
        // The base game removes the entire upgrade source. Recheck at completion.
        return !WarfareThrowableCompat.IsLegacyStack(___m_craftUpgradeItem);
    }
}

[HarmonyPatch(typeof(Humanoid), nameof(Humanoid.StartAttack))]
internal static class HumanoidStartAttackWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Humanoid __instance)
    {
        if (__instance is Player)
        {
            WarfareThrowableCompat.PrepareWeaponForUse(__instance.GetCurrentWeapon());
        }
    }
}

[HarmonyPatch(typeof(Attack), nameof(Attack.OnAttackTrigger))]
internal static class AttackOnAttackTriggerWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Attack __instance, out int __state)
    {
        __state = WarfareThrowableCompat.BeginInventoryRemovalPreservation(__instance);
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(int __state)
    {
        WarfareThrowableCompat.EndInventoryRemovalPreservation(__state);
    }

    private static Exception? Finalizer(Exception? __exception, int __state)
    {
        WarfareThrowableCompat.EndInventoryRemovalPreservation(__state);

        return __exception;
    }
}

[HarmonyPatch(typeof(Attack), "ConsumeItem")]
internal static class AttackConsumeItemWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Attack __instance)
    {
        return !WarfareThrowableCompat.ShouldPreserveWeaponOnConsume(__instance);
    }
}

[HarmonyPatch(typeof(Attack), "UseAmmo")]
internal static class AttackUseAmmoWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Attack __instance, ref bool __result, ref ItemDrop.ItemData ammoItem)
    {
        if (!WarfareThrowableCompat.ShouldPreserveWeaponOnConsume(__instance))
        {
            return true;
        }

        ammoItem = null!;
        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(ItemDrop.ItemData) })]
internal static class InventoryRemoveItemWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
    {
        if (!WarfareThrowableCompat.ShouldBlockInventoryRemoval(__instance, item))
        {
            return true;
        }

        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(ItemDrop.ItemData), typeof(int) })]
internal static class InventoryRemoveItemAmountWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
    {
        if (!WarfareThrowableCompat.ShouldBlockInventoryRemoval(__instance, item))
        {
            return true;
        }

        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveOneItem), new[] { typeof(ItemDrop.ItemData) })]
internal static class InventoryRemoveOneItemWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
    {
        if (!WarfareThrowableCompat.ShouldBlockInventoryRemoval(__instance, item))
        {
            return true;
        }

        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UnequipItem), new[] { typeof(ItemDrop.ItemData), typeof(bool) })]
internal static class HumanoidUnequipItemWarfareThrowableAttackPatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)
    {
        return !WarfareThrowableCompat.ShouldBlockInventoryRemoval(__instance.GetInventory(), item, allowBrokenUnequip: true);
    }
}

[HarmonyPatch(typeof(Humanoid), "DrainEquipedItemDurability", new[] { typeof(ItemDrop.ItemData), typeof(float) })]
internal static class HumanoidDrainEquipedItemDurabilityWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(
        Humanoid __instance,
        ItemDrop.ItemData item,
        out WarfareThrowableCompat.BrokenRemovalScope __state)
    {
        __state = WarfareThrowableCompat.BeginBrokenRemovalPreservation(__instance.GetInventory(), item);
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(WarfareThrowableCompat.BrokenRemovalScope __state)
    {
        WarfareThrowableCompat.EndBrokenRemovalPreservation(__state);
    }

    private static Exception? Finalizer(Exception? __exception, WarfareThrowableCompat.BrokenRemovalScope __state)
    {
        WarfareThrowableCompat.EndBrokenRemovalPreservation(__state);
        return __exception;
    }
}

[HarmonyPatch(typeof(Humanoid), nameof(Humanoid.ConsumeItem), new[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(bool) })]
internal static class HumanoidConsumeItemWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Inventory inventory, ItemDrop.ItemData item, ref bool __result)
    {
        if (!WarfareThrowableCompat.ShouldBlockInventoryRemoval(inventory, item))
        {
            return true;
        }

        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(string), typeof(int), typeof(int), typeof(bool) })]
internal static class InventoryRemoveNamedItemWarfareThrowablePatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(string name)
    {
        return !WarfareThrowableCompat.ShouldBlockNamedInventoryRemoval(name);
    }
}

[HarmonyPatch(typeof(Attack), "ProjectileAttackTriggered")]
internal static class AttackProjectileAttackTriggeredWarfareThrowableDurabilityPatch
{
    private static void Prefix(Attack __instance, out WarfareThrowableCompat.ProjectileDurabilityDrainState __state)
    {
        __state = WarfareThrowableCompat.CaptureProjectileDurabilityDrain(__instance);
    }

    private static void Postfix(WarfareThrowableCompat.ProjectileDurabilityDrainState __state)
    {
        WarfareThrowableCompat.ApplyMissingProjectileDurabilityDrain(__state);
    }
}
