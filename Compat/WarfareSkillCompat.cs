using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace WarfareTweaks;

internal static class WarfareSkillCompat
{
    private const string WarfareFireProjectileBurstPatchTypeName =
        "Warfare.WeaponSkillPatch+Attack_FireProjectileBurst_Patch";
    private const string WarfareThrowingStaminaPatchTypeName =
        "Warfare.WeaponSkillPatch+Attack_FireProjectileBurst_Patch+Attack_GetAttackStamina_Patch_Throwing";

    private const string WarfareScythesStaminaPatchTypeName =
        "Warfare.WeaponSkillPatch+Attack_FireProjectileBurst_Patch+Attack_GetAttackStamina_Patch_Scythes";

    private const string ThrowingSkillName = "Throwing";
    private const string ScythesSkillName = "Scythes";

    private static readonly Skills.SkillType ThrowingSkillType =
        (Skills.SkillType)Math.Abs(ThrowingSkillName.GetStableHashCode());

    private static readonly Skills.SkillType ScythesSkillType =
        (Skills.SkillType)Math.Abs(ScythesSkillName.GetStableHashCode());

    private static readonly Dictionary<string, Skills.SkillType> ExplicitSkillOverrides =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["DualScytheBloodthirst_TW"] = Skills.SkillType.Axes,
            ["ScytheVampiric_TW"] = Skills.SkillType.Polearms
        };

    private static bool _hooksInstalled;

    internal static void TryInstallHooks(Harmony harmony)
    {
        if (_hooksInstalled)
        {
            return;
        }

        Type? fireProjectileBurstPatchType = WarfareTweaksCompat.FindLoadedType(WarfareFireProjectileBurstPatchTypeName);
        Type? throwingStaminaPatchType = WarfareTweaksCompat.FindLoadedType(WarfareThrowingStaminaPatchTypeName);
        Type? scythesStaminaPatchType = WarfareTweaksCompat.FindLoadedType(WarfareScythesStaminaPatchTypeName);
        if (fireProjectileBurstPatchType == null &&
            throwingStaminaPatchType == null &&
            scythesStaminaPatchType == null)
        {
            return;
        }

        int patchedCount = 0;

        Type byRefFloat = typeof(float).MakeByRefType();
        MethodInfo? modifyMethod = fireProjectileBurstPatchType != null
            ? AccessTools.DeclaredMethod(fireProjectileBurstPatchType, "Modify", new[] { typeof(Attack), typeof(HitData), byRefFloat, byRefFloat })
            : null;
        if (modifyMethod != null)
        {
            if (WarfareTweaksCompat.TryPatch(
                    harmony,
                    modifyMethod,
                    "Warfare throwing projectile skill",
                    prefix: new HarmonyMethod(typeof(WarfareSkillCompat), nameof(ReplaceWarfareThrowingProjectileSkillPrefix))))
            {
                patchedCount++;
                MethodInfo? burst = AccessTools.DeclaredMethod(typeof(Attack), "FireProjectileBurst", Type.EmptyTypes);
                if (burst != null && WarfareTweaksCompat.TryPatch(
                        harmony, burst, "throwing axe flight",
                        transpiler: new HarmonyMethod(typeof(WarfareSkillCompat), nameof(ScaleThrowingBallisticsTranspiler))))
                {
                    patchedCount++;
                }
            }
        }

        patchedCount += TrySuppressWarfareStaminaPostfix(harmony, throwingStaminaPatchType);
        patchedCount += TrySuppressWarfareStaminaPostfix(harmony, scythesStaminaPatchType);

        if (patchedCount <= 0)
        {
            return;
        }

        _hooksInstalled = true;
        WarfareTweaksPlugin.ModLogger.LogInfo(
            $"Installed {patchedCount} Warfare skill compatibility hook(s); Throwing/Scythes gameplay bonuses are replaced with vanilla skill assignments.");
    }

    internal static void ResetHookState()
    {
        _hooksInstalled = false;
    }

    internal static void ApplyToObjectDb(ObjectDB objectDb)
    {
        if (objectDb == null)
        {
            return;
        }

        int reassignedCount = 0;
        foreach (GameObject itemPrefab in objectDb.m_items)
        {
            if (itemPrefab == null)
            {
                continue;
            }

            ItemDrop? itemDrop = itemPrefab.GetComponent<ItemDrop>();
            ItemDrop.ItemData? item = itemDrop?.m_itemData;
            ItemDrop.ItemData.SharedData? sharedData = item?.m_shared;
            if (sharedData == null ||
                !TryResolveVanillaSkill(itemPrefab, item!, out Skills.SkillType skillType))
            {
                continue;
            }

            if (sharedData.m_skillType == skillType)
            {
                continue;
            }

            sharedData.m_skillType = skillType;
            reassignedCount++;
        }

        if (reassignedCount > 0)
        {
            WarfareTweaksPlugin.ModLogger.LogInfo(
                $"Reassigned {reassignedCount} Warfare throwing/scythe weapon prefab(s) to vanilla skills.");
        }
    }

    private static int TrySuppressWarfareStaminaPostfix(Harmony harmony, Type? patchType)
    {
        MethodInfo? postfixMethod = patchType != null ? AccessTools.DeclaredMethod(patchType, "Postfix") : null;
        if (postfixMethod == null)
        {
            return 0;
        }

        return WarfareTweaksCompat.TryPatch(
            harmony,
            postfixMethod,
            "Warfare custom skill suppression",
            prefix: new HarmonyMethod(typeof(WarfareSkillCompat), nameof(SuppressWarfareSkillPostfixPrefix)))
            ? 1
            : 0;
    }

    private static bool ReplaceWarfareThrowingProjectileSkillPrefix(Attack a, HitData hit)
    {
        if (hit == null || !IsLocalThrowingAxe(a))
        {
            return true;
        }

        hit.m_skill = Skills.SkillType.Axes;
        return false;
    }

    private static bool IsLocalThrowingAxe(Attack attack)
    {
        return attack != null && Player.m_localPlayer != null &&
               AttackAccess.GetCharacter(attack) == Player.m_localPlayer &&
               WarfareThrowableCompat.IsWarfareThrowableWeapon(attack.GetWeapon());
    }

    private static IEnumerable<CodeInstruction> ScaleThrowingBallisticsTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> code = new(instructions);
        MethodInfo? spawnPoint = typeof(Attack).GetMethod("GetProjectileSpawnPoint",
            BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(Vector3).MakeByRefType(), typeof(Vector3).MakeByRefType() }, null);
        int anchor = spawnPoint == null ? -1 : code.FindIndex(instruction => instruction.Calls(spawnPoint));
        CodeInstruction? velocity = GetProjectileLocalAddress(code, anchor, nameof(Attack.m_projectileVel));
        CodeInstruction? minVelocity = GetProjectileLocalAddress(code, anchor, nameof(Attack.m_projectileVelMin));
        CodeInstruction? spread = GetProjectileLocalAddress(code, anchor, nameof(Attack.m_projectileAccuracy));
        if (anchor < 0 || code.FindLastIndex(instruction => instruction.Calls(spawnPoint)) != anchor ||
            velocity == null || minVelocity == null || spread == null)
        {
            WarfareTweaksWarningLog.LogOnce("throwing_ballistics_shape",
                "Skipping throwing axe flight scaling: could not identify the projectile burst calculations.");
            return code;
        }

        // Draw, ammo and vanilla skill adjustments are complete. The loop has yet to sample
        // velocity or spread for any projectile. Only this invocation's locals are changed.
        code.InsertRange(anchor + 1, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0), velocity, minVelocity, spread,
            new CodeInstruction(OpCodes.Call, typeof(WarfareSkillCompat).GetMethod(nameof(ApplyLocalThrowingBallistics),
                BindingFlags.Static | BindingFlags.NonPublic))
        });
        return code;
    }

    private static CodeInstruction? GetProjectileLocalAddress(List<CodeInstruction> code, int end, string fieldName)
    {
        FieldInfo? field = typeof(Attack).GetField(fieldName);
        if (field == null) return null;
        CodeInstruction? address = null;
        for (int i = 1; i + 1 < end; i++)
        {
            if (code[i - 1].opcode != OpCodes.Ldarg_0 || !code[i].LoadsField(field)) continue;
            CodeInstruction store = code[i + 1];
            if (!store.IsStloc()) continue;
            if (address != null) return null;
            if (store.opcode == OpCodes.Stloc || store.opcode == OpCodes.Stloc_S)
            {
                address = new CodeInstruction(store.opcode == OpCodes.Stloc ? OpCodes.Ldloca : OpCodes.Ldloca_S, store.operand);
            }
            else
            {
                // stloc.0 through stloc.3 encode the slot in the opcode itself.
                address = new CodeInstruction(OpCodes.Ldloca_S, (byte)(store.opcode.Value - OpCodes.Stloc_0.Value));
            }
        }
        return address;
    }

    private static void ApplyLocalThrowingBallistics(Attack attack, ref float velocity, ref float minVelocity, ref float spread)
    {
        if (IsLocalThrowingAxe(attack))
        {
            ScaleThrowingBallistics(Player.m_localPlayer.GetSkillFactor(Skills.SkillType.Axes),
                ref velocity, ref minVelocity, ref spread);
        }
    }

    private static void ScaleThrowingBallistics(float skillFactor, ref float velocity, ref float minVelocity, ref float spread)
    {
        float multiplier = 1f + Mathf.Clamp01(skillFactor);
        velocity *= multiplier;
        minVelocity *= multiplier;
        spread /= multiplier;
    }

    private static bool SuppressWarfareSkillPostfixPrefix()
    {
        return false;
    }

    private static bool TryResolveVanillaSkill(
        GameObject itemPrefab,
        ItemDrop.ItemData item,
        out Skills.SkillType skillType)
    {
        string prefabName = WarfareThrowableCompat.GetPrefabName(itemPrefab);
        if (WarfareThrowableCompat.IsWarfareThrowableWeapon(item))
        {
            skillType = Skills.SkillType.Axes;
            return true;
        }

        if (ExplicitSkillOverrides.TryGetValue(prefabName, out skillType))
        {
            return true;
        }

        skillType = Skills.SkillType.None;
        return false;
    }

    internal static bool IsHiddenWarfareSkill(Skills.SkillType skillType)
    {
        return skillType == ThrowingSkillType || skillType == ScythesSkillType;
    }
}

[HarmonyPatch(typeof(Skills), nameof(Skills.GetSkillList))]
internal static class SkillsGetSkillListWarfareSkillCompatPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(List<Skills.Skill> __result)
    {
        __result?.RemoveAll(static skill => skill?.m_info != null &&
                                            WarfareSkillCompat.IsHiddenWarfareSkill(skill.m_info.m_skill));
    }
}

[HarmonyPatch(typeof(Skills), nameof(Skills.GetTotalSkill))]
internal static class SkillsGetTotalSkillWarfareSkillCompatPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Dictionary<Skills.SkillType, Skills.Skill> ___m_skillData, ref float __result)
    {
        if (___m_skillData == null || __result <= 0f)
        {
            return;
        }

        foreach (KeyValuePair<Skills.SkillType, Skills.Skill> skillData in ___m_skillData)
        {
            if (WarfareSkillCompat.IsHiddenWarfareSkill(skillData.Key))
            {
                __result -= skillData.Value.m_level;
            }
        }

        __result = Mathf.Max(0f, __result);
    }
}
