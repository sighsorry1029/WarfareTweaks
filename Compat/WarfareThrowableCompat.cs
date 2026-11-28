using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace WarfareTweaks;

internal static class WarfareThrowableCompat
{
    private const string WarfarePrefabSuffix = "_TW";
    private const string ThrowingSkillName = "Throwing";
    private const string ThrowableProjectilePrefix = "ThrowAxe";
    private const string ThrowableWeaponPrefix = "ThrowAxe";
    private const string ThrowableSharedNameToken = "throw_axe";
    private const string ThrowableProjectileSuffix = "_projectile_TW";
    private const float DefaultMaxDurability = 100f;
    private const float DefaultUseDurabilityDrain = 1f;
    private const string DurabilityInitializedKey = "WarfareTweaks_WarfareThrowableDurabilityInitialized";

    private static readonly Skills.SkillType ThrowingSkillType =
        (Skills.SkillType)Math.Abs(ThrowingSkillName.GetStableHashCode());
    private static readonly HashSet<string> PatchedWeaponPrefabNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PatchedWeaponSharedNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PatchedProjectilePrefabNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Recipe> RecipesByPrefabOrSharedName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(string PrefabName, Recipe Recipe)> ThrowableUpgradeRecipes = new();
    internal static IReadOnlyList<(string PrefabName, Recipe Recipe)> RegisteredUpgradeRecipes => ThrowableUpgradeRecipes;
    private static readonly ConditionalWeakTable<Piece.Requirement, object> InheritedForgeCosts = new();
    private static readonly Dictionary<string, GameObject> DropPrefabsBySharedName = new(StringComparer.OrdinalIgnoreCase);
    private static ObjectDB? _cachedRecipeObjectDb;
    private static ObjectDB? _cachedDropPrefabObjectDb;
    private static readonly Dictionary<string, string[]> UpgradeTemplatePrefabsByThrowable =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ThrowAxeFlint_TW"] = new[] { "AxeFlint" },
            ["ThrowAxeBronze_TW"] = new[] { "AxeBronze" },
            ["ThrowAxeIron_TW"] = new[] { "AxeIron" },
            ["ThrowAxeSilver_TW"] = new[] { "AxeSilver_TW" },
            ["ThrowAxeBlackmetal_TW"] = new[] { "AxeBlackMetal" },
            ["ThrowAxeDvergr_TW"] = new[] { "AxeDvergr_TW", "AxeJotunBane" },
            ["ThrowAxeNjord_TW"] = new[] { "AxeNjord_TW", "AxeDvergr_TW", "AxeJotunBane" },
            ["ThrowAxeSurtr_TW"] = new[] { "AxeSurtr_TW", "AxeFlametal_TW", "AxeBerzerkr" }
        };

    [ThreadStatic]
    private static int InventoryRemovalPreservationDepth;

    [ThreadStatic]
    private static Inventory? BrokenRemovalInventory;
    [ThreadStatic]
    private static ItemDrop.ItemData? BrokenRemovalItem;
    [ThreadStatic]
    private static int BrokenRemovalPreservationDepth;

    // ObjectDB/ZNetScene patching keeps prefab and recipe normalization together.
    internal static void ApplyToObjectDb(ObjectDB objectDb)
    {
        if (objectDb == null)
        {
            return;
        }

        _cachedRecipeObjectDb = null;
        _cachedDropPrefabObjectDb = null;

        HashSet<string> patchedSharedNames = new(StringComparer.OrdinalIgnoreCase);
        int weaponCount = 0;
        int projectileCount = 0;
        foreach (GameObject itemPrefab in objectDb.m_items)
        {
            if (itemPrefab == null)
            {
                continue;
            }

            ItemDrop? itemDrop = itemPrefab.GetComponent<ItemDrop>();
            ItemDrop.ItemData.SharedData? sharedData = itemDrop?.m_itemData?.m_shared;
            if (!IsWarfareThrowableWeaponPrefab(itemPrefab, sharedData))
            {
                continue;
            }

            int weaponProjectileCount = ConfigureWeaponDurability(itemDrop!.m_itemData);
            weaponCount++;
            projectileCount += weaponProjectileCount;
            patchedSharedNames.Add(sharedData!.m_name);
            PatchedWeaponPrefabNames.Add(GetPrefabName(itemPrefab));
            PatchedWeaponSharedNames.Add(sharedData.m_name);
        }

        int recipeCount = PatchRecipes(objectDb, patchedSharedNames, out int upgradeRecipeCount);
        if (weaponCount > 0)
        {
            WarfareTweaksPlugin.ModLogger.LogInfo(
                $"Patched {weaponCount} Warfare throwing weapon prefab(s) as durability weapons, updated {recipeCount} recipe(s), enabled upgrade scaling on {upgradeRecipeCount} recipe(s), and disabled pickup respawn on {projectileCount} projectile prefab reference(s).");
        }
    }

    internal static void ApplyToZNetScene(ZNetScene scene)
    {
        if (scene == null)
        {
            return;
        }

        int projectileCount = 0;
        foreach (GameObject prefab in scene.m_prefabs)
        {
            if (prefab == null || !ShouldPatchProjectilePrefabName(GetPrefabName(prefab)))
            {
                continue;
            }

            if (PatchProjectilePrefab(prefab))
            {
                projectileCount++;
            }
        }

        if (projectileCount > 0)
        {
            WarfareTweaksPlugin.ModLogger.LogInfo(
                $"Patched {projectileCount} Warfare throwing projectile prefab(s) to vanish on impact.");
        }
    }

    // Projectile hit/runtime entry points are called from Harmony hot paths.
    internal static void PrepareProjectileIfNeeded(Projectile projectile)
    {
        if (projectile == null || !IsWarfareThrowableProjectile(projectile))
        {
            return;
        }

        ConfigureProjectileToVanish(projectile);
    }

    internal static void ApplyProjectileToolTierIfNeeded(HitData? hit)
    {
        if (hit == null ||
            !WarfareTweaksProjectileHitContext.TryPeek(out Projectile? projectile) ||
            projectile == null ||
            !IsWarfareThrowableProjectile(projectile))
        {
            return;
        }

        short toolTier = ResolveProjectileToolTier(projectile);
        if (toolTier <= hit.m_toolTier)
        {
            return;
        }

        hit.m_toolTier = toolTier;
    }

    internal static void ApplyProjectileWoodCuttingSkillIfNeeded(HitData? hit)
    {
        if (hit == null ||
            hit.m_damage.m_chop <= 0f ||
            !WarfareTweaksProjectileHitContext.TryPeek(out Projectile? projectile) ||
            projectile == null ||
            !IsWarfareThrowableProjectile(projectile))
        {
            return;
        }

        Character? attacker = hit.GetAttacker();
        if (attacker != Player.m_localPlayer)
        {
            return;
        }

        hit.m_skill = Skills.SkillType.WoodCutting;
        hit.m_skillLevel = attacker.GetSkillLevel(Skills.SkillType.WoodCutting);
        attacker.RaiseSkill(Skills.SkillType.WoodCutting, hit.m_skillRaiseAmount);
    }

    internal static void PrepareWeaponForUse(ItemDrop.ItemData? weapon)
    {
        if (!IsWarfareThrowableWeapon(weapon))
        {
            return;
        }

        ConfigureWeaponDurability(weapon!);
    }

    internal static bool IsLegacyStack(ItemDrop.ItemData? item)
    {
        return item != null && item.m_stack > 1 && IsWarfareThrowableWeapon(item);
    }

    internal static int GetSavedStackSize(int saved, ItemDrop.ItemData item)
    {
        int limit = item.m_shared.m_maxStackSize;
        return limit == 1 && saved > 1 && IsWarfareThrowableWeapon(item) ? saved : Mathf.Min(saved, limit);
    }

    // Only split in the local player's inventory on equip. Containers and remote copies
    // retain the saved stack in its original slot until their normal transfer completes.
    internal static bool TrySeparateForEquip(Inventory inventory, ItemDrop.ItemData item)
    {
        if (item.m_stack == 1)
        {
            return true;
        }

        if (item.m_stack < 1 || !inventory.ContainsItem(item) || !inventory.HaveEmptySlot())
        {
            return false;
        }

        ConfigureWeaponDurability(item);
        for (int y = 0; y < inventory.GetHeight(); ++y)
        {
            for (int x = 0; x < inventory.GetWidth(); ++x)
            {
                if (inventory.GetItemAt(x, y) != null)
                {
                    continue;
                }

                // The game's split clones custom data and debits the source before
                // notifying observers. Only the original may retain its equipped flag.
                bool equipped = item.m_equipped;
                item.m_equipped = false;
                try
                {
                    return inventory.MoveItemToThis(inventory, item, item.m_stack - 1, x, y);
                }
                finally
                {
                    item.m_equipped = equipped;
                }
            }
        }

        return false;
    }

    internal static bool TryPrepareJewelcraftingSocketableWeapon(ItemDrop.ItemData? weapon)
    {
        if (weapon == null || weapon.m_stack > 1 ||
            (!IsWarfareThrowableWeapon(weapon) && !LooksLikeWarfareThrowableItem(weapon)))
        {
            return false;
        }

        EnsureDropPrefab(weapon!);
        ConfigureWeaponDurability(weapon!);
        weapon!.m_shared.m_itemType = ItemDrop.ItemData.ItemType.TwoHandedWeapon;
        weapon.m_shared.m_skillType = Skills.SkillType.Axes;
        return true;
    }

    // Crafting UI repair fills missing upgrade metadata on copied throwable items.
    internal static void PrepareUpgradeRecipeList(List<Recipe>? recipes, bool includeMissingInventoryRecipes)
    {
        ObjectDB? objectDb = ObjectDB.instance;
        if (objectDb == null)
        {
            return;
        }

        if (recipes != null)
        {
            foreach (Recipe recipe in recipes)
            {
                TryPrepareThrowableUpgradeRecipe(objectDb, recipe);
            }
        }

        Inventory? inventory = Player.m_localPlayer?.GetInventory();
        if (inventory != null)
        {
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
            {
                TryPrepareThrowableUpgradeItem(objectDb, item);
            }

            if (includeMissingInventoryRecipes && recipes != null)
            {
                AddMissingInventoryThrowableRecipes(objectDb, inventory, recipes);
            }
        }
    }

    private static void AddMissingInventoryThrowableRecipes(
        ObjectDB objectDb,
        Inventory inventory,
        List<Recipe> recipes)
    {
        Player? player = Player.m_localPlayer;
        CraftingStation? station = player?.GetCurrentCraftingStation();
        // At the Forge, the game includes eligible recipes from every station.
        // Keep its knowledge, enabled recipe and search filters intact.
        if (station != null && station.m_upgrader)
        {
            return;
        }
        HashSet<string> listedSharedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (Recipe recipe in recipes)
        {
            string? sharedName = recipe?.m_item?.m_itemData?.m_shared?.m_name;
            if (!string.IsNullOrWhiteSpace(sharedName))
            {
                listedSharedNames.Add(sharedName!);
            }
        }

        foreach (ItemDrop.ItemData item in inventory.GetAllItems())
        {
            ItemDrop.ItemData.SharedData? sharedData = item?.m_shared;
            if (sharedData == null ||
                listedSharedNames.Contains(sharedData.m_name) ||
                (!IsWarfareThrowableWeapon(item) && !LooksLikeWarfareThrowableItem(item)))
            {
                continue;
            }

            EnsureDropPrefab(item!);
            string prefabName = GetItemPrefabName(item);
            Recipe? recipe = FindRecipeForItem(objectDb, prefabName, sharedData.m_name);
            if (recipe == null ||
                player != null &&
                !player.NoCostCheat() &&
                !player.RequiredCraftingStation(recipe, 1, checkLevel: false))
            {
                continue;
            }

            if (!TryPrepareThrowableUpgradeRecipe(objectDb, recipe))
            {
                continue;
            }

            recipes.Add(recipe);
            listedSharedNames.Add(sharedData.m_name);
        }
    }

    // Attack and inventory guards preserve throwable durability semantics.
    private static bool TryPrepareAttackForUse(Attack? attack)
    {
        if (attack == null)
        {
            return false;
        }

        ItemDrop.ItemData? weapon = attack.GetWeapon();
        if (weapon == null || !IsWarfareThrowableWeapon(weapon))
        {
            return false;
        }

        ConfigureWeaponDurability(weapon);
        PatchAttack(attack);
        attack.m_consumeItem = false;
        AttackAccess.ClearAmmoState(attack);
        return true;
    }

    internal static bool ShouldPreserveWeaponOnConsume(Attack? attack)
    {
        return TryPrepareAttackForUse(attack);
    }

    internal static int BeginInventoryRemovalPreservation(Attack? attack)
    {
        if (!TryPrepareAttackForUse(attack))
        {
            return 0;
        }

        return ++InventoryRemovalPreservationDepth;
    }

    internal static void EndInventoryRemovalPreservation(int depthToken)
    {
        if (depthToken <= 0 || InventoryRemovalPreservationDepth != depthToken)
        {
            return;
        }

        InventoryRemovalPreservationDepth--;
    }

    internal static BrokenRemovalScope BeginBrokenRemovalPreservation(Inventory? inventory, ItemDrop.ItemData? item)
    {
        if (inventory == null || item?.m_shared?.m_destroyBroken != true)
        {
            return default;
        }

        BrokenRemovalScope scope = new(
            ++BrokenRemovalPreservationDepth,
            BrokenRemovalInventory,
            BrokenRemovalItem);
        BrokenRemovalInventory = inventory;
        BrokenRemovalItem = item;
        return scope;
    }

    internal static void EndBrokenRemovalPreservation(BrokenRemovalScope scope)
    {
        if (scope.DepthToken <= 0 || BrokenRemovalPreservationDepth != scope.DepthToken)
        {
            return;
        }

        BrokenRemovalPreservationDepth--;
        BrokenRemovalInventory = scope.PreviousInventory;
        BrokenRemovalItem = scope.PreviousItem;
    }

    internal static bool ShouldBlockInventoryRemoval(
        Inventory? inventory,
        ItemDrop.ItemData? item,
        bool allowBrokenUnequip = false)
    {
        // Only the current automatic break cleanup may preserve this exact inventory item.
        // A later drop or transfer must perform its real removal, even when the item is still broken.
        if (BrokenRemovalPreservationDepth > 0 &&
            ReferenceEquals(inventory, BrokenRemovalInventory) &&
            ReferenceEquals(item, BrokenRemovalItem))
        {
            return !allowBrokenUnequip && IsWarfareThrowableWeapon(item);
        }

        if (InventoryRemovalPreservationDepth <= 0 || !IsWarfareThrowableWeapon(item))
        {
            return false;
        }

        ConfigureWeaponDurability(item!);
        return true;
    }

    internal static bool ShouldBlockNamedInventoryRemoval(string name)
    {
        return InventoryRemovalPreservationDepth > 0 && LooksLikeWarfareThrowableName(name);
    }

    internal static ProjectileDurabilityDrainState CaptureProjectileDurabilityDrain(Attack attack)
    {
        if (attack == null || AttackAccess.GetCharacter(attack) is not Player || !TryPrepareAttackForUse(attack))
        {
            return ProjectileDurabilityDrainState.Empty;
        }

        ItemDrop.ItemData? weapon = attack.GetWeapon();
        if (weapon == null)
        {
            return ProjectileDurabilityDrainState.Empty;
        }

        return new ProjectileDurabilityDrainState(weapon, weapon.m_durability);
    }

    internal static void ApplyMissingProjectileDurabilityDrain(ProjectileDurabilityDrainState state)
    {
        if (!state.Applies || state.Weapon == null)
        {
            return;
        }

        ItemDrop.ItemData weapon = state.Weapon;
        if (weapon.m_durability < state.BeforeDurability - 0.001f)
        {
            return;
        }

        weapon.m_durability = Mathf.Max(
            0f,
            weapon.m_durability - GetDurabilityDrain(weapon) * Game.m_durabilityRate);
    }

    // Prefab mutation helpers are shared by ObjectDB setup and runtime attack repair.
    private static int PatchAttack(Attack? attack)
    {
        if (attack == null)
        {
            return 0;
        }

        if (attack.m_attackType == Attack.AttackType.Projectile || attack.m_attackProjectile != null)
        {
            attack.m_consumeItem = false;
        }

        if (IsWarfareThrowableItemPrefab(attack.m_spawnOnHit))
        {
            attack.m_spawnOnHit = null;
            attack.m_spawnOnHitChance = 0f;
        }

        return attack.m_attackProjectile != null && PatchProjectilePrefab(attack.m_attackProjectile)
            ? 1
            : 0;
    }

    private static bool PatchProjectilePrefab(GameObject projectilePrefab)
    {
        Projectile? projectile = projectilePrefab.GetComponent<Projectile>() ??
                                 projectilePrefab.GetComponentInChildren<Projectile>();
        if (projectile == null)
        {
            return false;
        }

        PatchedProjectilePrefabNames.Add(GetPrefabName(projectilePrefab));
        PatchedProjectilePrefabNames.Add(GetPrefabName(projectile.gameObject));
        ConfigureProjectileToVanish(projectile);
        return true;
    }

    private static void ConfigureProjectileToVanish(Projectile projectile)
    {
        projectile.m_respawnItemOnHit = false;
        projectile.m_spawnItem = null;
        if (IsWarfareThrowableItemPrefab(projectile.m_spawnOnHit))
        {
            projectile.m_spawnOnHit = null;
            projectile.m_spawnOnHitChance = 0f;
        }

        projectile.m_randomSpawnOnHit.RemoveAll(IsWarfareThrowableItemPrefab);
        projectile.m_stayAfterHitStatic = false;
        projectile.m_stayAfterHitDynamic = false;
        projectile.m_attachToRigidBody = false;
        projectile.m_attachToClosestBone = false;
        projectile.m_bounce = false;
        projectile.m_bounceOnWater = false;
    }

    private static int PatchRecipes(
        ObjectDB objectDb,
        HashSet<string> patchedSharedNames,
        out int upgradeRecipeCount)
    {
        upgradeRecipeCount = 0;
        ThrowableUpgradeRecipes.Clear();
        if (patchedSharedNames.Count == 0)
        {
            return 0;
        }

        int recipeCount = 0;
        foreach (Recipe recipe in objectDb.m_recipes)
        {
            ItemDrop.ItemData.SharedData? sharedData = recipe?.m_item?.m_itemData?.m_shared;
            string itemPrefabName = recipe?.m_item != null ? GetPrefabName(recipe.m_item.gameObject) : string.Empty;
            if (sharedData == null || !patchedSharedNames.Contains(sharedData.m_name))
            {
                continue;
            }

            recipe!.m_amount = 1;
            if (UpgradeTemplatePrefabsByThrowable.ContainsKey(itemPrefabName))
            {
                ThrowableUpgradeRecipes.Add((itemPrefabName, recipe));
            }

            if (TryApplyUpgradeTemplate(objectDb, recipe, itemPrefabName, sharedData))
            {
                upgradeRecipeCount++;
            }

            recipeCount++;
        }

        return recipeCount;
    }

    internal static void RefreshUpgradeRecipesAfterCostChange(GameObject ___Prefab)
    {
        ObjectDB? objectDb = ObjectDB.instance;
        if (___Prefab == null || objectDb == null || !ReferenceEquals(objectDb, _cachedRecipeObjectDb))
        {
            return;
        }

        string changedName = GetPrefabName(___Prefab);
        foreach ((string prefabName, Recipe recipe) in ThrowableUpgradeRecipes)
        {
            if (string.Equals(changedName, prefabName, StringComparison.OrdinalIgnoreCase) ||
                Array.Exists(UpgradeTemplatePrefabsByThrowable[prefabName],
                    name => string.Equals(name, changedName, StringComparison.OrdinalIgnoreCase)))
            {
                TryPrepareThrowableUpgradeRecipe(objectDb, recipe);
            }
        }
    }

    private static bool TryApplyUpgradeTemplate(
        ObjectDB objectDb,
        Recipe throwableRecipe,
        string throwablePrefabName,
        ItemDrop.ItemData.SharedData throwableShared)
    {
        if (!TryFindUpgradeTemplate(
                objectDb,
                throwablePrefabName,
                out ItemDrop.ItemData.SharedData? templateShared,
                out Recipe? templateRecipe) ||
            templateShared == null)
        {
            return false;
        }

        ApplyUpgradeTemplateToShared(throwableShared, templateShared);

        bool recipeHasUpgradeCosts = ApplyUpgradeRequirementsFromTemplate(objectDb, throwablePrefabName, throwableRecipe, templateRecipe);
        if (!recipeHasUpgradeCosts)
        {
            recipeHasUpgradeCosts = EnsureFallbackUpgradeRequirements(throwableRecipe);
        }

        return throwableShared.m_maxQuality > 1 && recipeHasUpgradeCosts;
    }

    private static bool TryPrepareThrowableUpgradeRecipe(ObjectDB objectDb, Recipe? recipe)
    {
        ItemDrop? item = recipe?.m_item;
        ItemDrop.ItemData.SharedData? sharedData = item?.m_itemData?.m_shared;
        if (item == null || sharedData == null)
        {
            return false;
        }

        string prefabName = GetPrefabName(item.gameObject);
        if (!LooksLikeWarfareThrowableName(prefabName) &&
            !LooksLikeWarfareThrowableName(sharedData.m_name) &&
            !PatchedWeaponPrefabNames.Contains(prefabName) &&
            !PatchedWeaponSharedNames.Contains(sharedData.m_name))
        {
            return false;
        }

        return TryApplyUpgradeTemplate(objectDb, recipe!, prefabName, sharedData);
    }

    private static bool TryPrepareThrowableUpgradeItem(ObjectDB objectDb, ItemDrop.ItemData? item)
    {
        if (!IsWarfareThrowableWeapon(item) && !LooksLikeWarfareThrowableItem(item))
        {
            return false;
        }

        EnsureDropPrefab(item!);
        ConfigureWeaponDurability(item!);
        string prefabName = GetItemPrefabName(item);
        return !string.IsNullOrWhiteSpace(prefabName) &&
               TryApplyUpgradeTemplateToShared(objectDb, prefabName, item!.m_shared);
    }

    private static bool TryApplyUpgradeTemplateToShared(
        ObjectDB objectDb,
        string throwablePrefabName,
        ItemDrop.ItemData.SharedData throwableShared)
    {
        if (!TryFindUpgradeTemplate(
                objectDb,
                throwablePrefabName,
                out ItemDrop.ItemData.SharedData? templateShared,
                out _) ||
            templateShared == null)
        {
            return false;
        }

        ApplyUpgradeTemplateToShared(throwableShared, templateShared);
        return throwableShared.m_maxQuality > 1;
    }

    // Upgrade template application keeps damage scaling and recipe repair co-located.
    private static void ApplyUpgradeTemplateToShared(
        ItemDrop.ItemData.SharedData throwableShared,
        ItemDrop.ItemData.SharedData templateShared)
    {
        throwableShared.m_maxQuality = Mathf.Max(throwableShared.m_maxQuality, templateShared.m_maxQuality);
        throwableShared.m_damagesPerLevel = ScaleDamagePerLevelByTemplatePercent(
            throwableShared.m_damages,
            templateShared.m_damages,
            templateShared.m_damagesPerLevel);
        throwableShared.m_durabilityPerLevel = templateShared.m_durabilityPerLevel;
        throwableShared.m_blockPowerPerLevel = templateShared.m_blockPowerPerLevel;
        throwableShared.m_deflectionForcePerLevel = templateShared.m_deflectionForcePerLevel;
    }

    private static HitData.DamageTypes ScaleDamagePerLevelByTemplatePercent(
        HitData.DamageTypes throwableBase,
        HitData.DamageTypes templateBase,
        HitData.DamageTypes templatePerLevel)
    {
        float fallbackRatio = CalculateTotalDamageRatio(templateBase, templatePerLevel);
        return new HitData.DamageTypes
        {
            m_damage = ScaleDamageComponent(
                throwableBase.m_damage,
                templateBase.m_damage,
                templatePerLevel.m_damage,
                fallbackRatio),
            m_blunt = ScaleDamageComponent(
                throwableBase.m_blunt,
                templateBase.m_blunt,
                templatePerLevel.m_blunt,
                fallbackRatio),
            m_slash = ScaleDamageComponent(
                throwableBase.m_slash,
                templateBase.m_slash,
                templatePerLevel.m_slash,
                fallbackRatio),
            m_pierce = ScaleDamageComponent(
                throwableBase.m_pierce,
                templateBase.m_pierce,
                templatePerLevel.m_pierce,
                fallbackRatio),
            m_chop = ScaleDamageComponent(
                throwableBase.m_chop,
                templateBase.m_chop,
                templatePerLevel.m_chop,
                fallbackRatio),
            m_pickaxe = ScaleDamageComponent(
                throwableBase.m_pickaxe,
                templateBase.m_pickaxe,
                templatePerLevel.m_pickaxe,
                fallbackRatio),
            m_fire = ScaleDamageComponent(
                throwableBase.m_fire,
                templateBase.m_fire,
                templatePerLevel.m_fire,
                fallbackRatio),
            m_frost = ScaleDamageComponent(
                throwableBase.m_frost,
                templateBase.m_frost,
                templatePerLevel.m_frost,
                fallbackRatio),
            m_lightning = ScaleDamageComponent(
                throwableBase.m_lightning,
                templateBase.m_lightning,
                templatePerLevel.m_lightning,
                fallbackRatio),
            m_poison = ScaleDamageComponent(
                throwableBase.m_poison,
                templateBase.m_poison,
                templatePerLevel.m_poison,
                fallbackRatio),
            m_spirit = ScaleDamageComponent(
                throwableBase.m_spirit,
                templateBase.m_spirit,
                templatePerLevel.m_spirit,
                fallbackRatio)
        };
    }

    private static float ScaleDamageComponent(
        float throwableBase,
        float templateBase,
        float templatePerLevel,
        float fallbackRatio)
    {
        if (throwableBase <= 0f)
        {
            return 0f;
        }

        float ratio = templateBase > 0.001f ? templatePerLevel / templateBase : fallbackRatio;
        return ratio > 0f ? throwableBase * ratio : 0f;
    }

    private static float CalculateTotalDamageRatio(
        HitData.DamageTypes templateBase,
        HitData.DamageTypes templatePerLevel)
    {
        float baseTotal = SumPositiveDamage(templateBase);
        if (baseTotal <= 0.001f)
        {
            return 0f;
        }

        return SumPositiveDamage(templatePerLevel) / baseTotal;
    }

    private static float SumPositiveDamage(HitData.DamageTypes damage)
    {
        return Mathf.Max(0f, damage.m_damage)
               + Mathf.Max(0f, damage.m_blunt)
               + Mathf.Max(0f, damage.m_slash)
               + Mathf.Max(0f, damage.m_pierce)
               + Mathf.Max(0f, damage.m_chop)
               + Mathf.Max(0f, damage.m_pickaxe)
               + Mathf.Max(0f, damage.m_fire)
               + Mathf.Max(0f, damage.m_frost)
               + Mathf.Max(0f, damage.m_lightning)
               + Mathf.Max(0f, damage.m_poison)
               + Mathf.Max(0f, damage.m_spirit);
    }

    private static bool TryFindUpgradeTemplate(
        ObjectDB objectDb,
        string throwablePrefabName,
        out ItemDrop.ItemData.SharedData? templateShared,
        out Recipe? templateRecipe)
    {
        templateShared = null;
        templateRecipe = null;
        if (!UpgradeTemplatePrefabsByThrowable.TryGetValue(throwablePrefabName, out string[] templatePrefabNames))
        {
            return false;
        }

        foreach (string templatePrefabName in templatePrefabNames)
        {
            GameObject? templatePrefab = objectDb.GetItemPrefab(templatePrefabName);
            ItemDrop? templateItemDrop = templatePrefab != null ? templatePrefab.GetComponent<ItemDrop>() : null;
            ItemDrop.ItemData.SharedData? sharedData = templateItemDrop?.m_itemData?.m_shared;
            if (sharedData == null)
            {
                continue;
            }

            templateShared = sharedData;
            templateRecipe = FindRecipeForItem(objectDb, templatePrefabName, sharedData.m_name);
            return true;
        }

        return false;
    }

    private static Recipe? FindRecipeForItem(ObjectDB objectDb, string prefabName, string sharedName)
    {
        EnsureRecipeLookup(objectDb);
        if (!string.IsNullOrWhiteSpace(prefabName) &&
            RecipesByPrefabOrSharedName.TryGetValue(prefabName, out Recipe? prefabRecipe))
        {
            return prefabRecipe;
        }

        if (!string.IsNullOrWhiteSpace(sharedName) &&
            RecipesByPrefabOrSharedName.TryGetValue(sharedName, out Recipe? sharedNameRecipe))
        {
            return sharedNameRecipe;
        }

        return null;
    }

    private static void EnsureRecipeLookup(ObjectDB objectDb)
    {
        if (ReferenceEquals(_cachedRecipeObjectDb, objectDb))
        {
            return;
        }

        RecipesByPrefabOrSharedName.Clear();
        _cachedRecipeObjectDb = objectDb;
        if (objectDb.m_recipes == null)
        {
            return;
        }

        foreach (Recipe recipe in objectDb.m_recipes)
        {
            ItemDrop? item = recipe?.m_item;
            ItemDrop.ItemData.SharedData? sharedData = item?.m_itemData?.m_shared;
            if (item == null || sharedData == null)
            {
                continue;
            }

            AddRecipeLookup(GetPrefabName(item.gameObject), recipe!);
            AddRecipeLookup(sharedData.m_name, recipe!);
        }
    }

    private static void AddRecipeLookup(string key, Recipe recipe)
    {
        if (!string.IsNullOrWhiteSpace(key) && !RecipesByPrefabOrSharedName.ContainsKey(key))
        {
            RecipesByPrefabOrSharedName.Add(key, recipe);
        }
    }

    private static bool ApplyUpgradeRequirementsFromTemplate(ObjectDB objectDb, string prefabName, Recipe targetRecipe, Recipe? templateRecipe)
    {
        List<Piece.Requirement> requirements = new(targetRecipe.m_resources ?? Array.Empty<Piece.Requirement>());
        HashSet<Piece.Requirement> templateHandledRequirements = new();
        bool hasExplicitForgeCost = requirements.Exists(static row => row?.m_upgraderResource == true &&
            row.m_resItem != null && !InheritedForgeCosts.TryGetValue(row, out _));
        bool hasTemplateForgeCost = false;
        bool rowsChanged = false;
        foreach (Piece.Requirement templateRequirement in templateRecipe?.m_resources ?? Array.Empty<Piece.Requirement>())
        {
            if (templateRequirement?.m_resItem == null)
            {
                continue;
            }

            if (templateRequirement.m_upgraderResource)
            {
                hasTemplateForgeCost = true;
                if (hasExplicitForgeCost)
                {
                    continue;
                }
            }
            rowsChanged |= MergeTemplateRequirement(requirements, templateHandledRequirements, templateRequirement);
        }

        // These two Warfare templates had no Forge idol before 1.9.3. Prefer any
        // explicit cost on the throwable, then the live template, across versions.
        if (!hasExplicitForgeCost && !hasTemplateForgeCost)
        {
            string? idolName = prefabName switch
            {
                "ThrowAxeSilver_TW" => "Upgrader3Weapon",
                "ThrowAxeDvergr_TW" => "Upgrader5Weapon",
                _ => null
            };
            GameObject? idolPrefab = idolName == null ? null : objectDb.GetItemPrefab(idolName);
            if (idolPrefab != null && idolPrefab.TryGetComponent(out ItemDrop idol))
            {
                var fallback = new Piece.Requirement { m_resItem = idol, m_amount = 1, m_amountPerLevel = 0, m_upgraderResource = true };
                rowsChanged |= MergeTemplateRequirement(requirements, templateHandledRequirements, fallback);
            }
        }

        // The game consumes every flagged row. Remove only costs we added that
        // have been superseded by a new template or a recipe author's choice.
        bool hasOrdinaryUpgradeCost = false;
        for (int i = requirements.Count - 1; i >= 0; --i)
        {
            Piece.Requirement requirement = requirements[i];
            if (requirement == null)
            {
                continue;
            }

            bool handled = templateHandledRequirements.Contains(requirement);
            if (requirement.m_upgraderResource)
            {
                if (!handled && InheritedForgeCosts.TryGetValue(requirement, out _))
                {
                    requirements.RemoveAt(i);
                    rowsChanged = true;
                }
            }
            else if (handled)
            {
                hasOrdinaryUpgradeCost |= requirement.m_amountPerLevel > 0;
            }
            else if (templateRecipe != null && requirement.m_resItem != null)
            {
                requirement.m_amountPerLevel = 0;
            }
        }
        if (rowsChanged)
        {
            targetRecipe.m_resources = requirements.ToArray();
        }
        return hasOrdinaryUpgradeCost;
    }

    private static bool MergeTemplateRequirement(List<Piece.Requirement> requirements, HashSet<Piece.Requirement> handled,
        Piece.Requirement template)
    {
        Piece.Requirement? target = FindRequirement(requirements, template);
        bool added = target == null;
        if (target == null)
        {
            if (!HasUpgradeCost(template))
            {
                return false;
            }
            target = new Piece.Requirement
            {
                m_resItem = template.m_resItem,
                m_amount = 0,
                m_upgraderResource = template.m_upgraderResource,
                m_recover = template.m_recover
            };
            requirements.Add(target);
            if (target.m_upgraderResource)
            {
                InheritedForgeCosts.GetOrCreateValue(target);
            }
        }
        handled.Add(target);
        ApplyTemplateUpgradeCost(target, template);
        return added;
    }

    private static bool HasUpgradeCost(Piece.Requirement requirement)
    {
        return requirement.m_amountPerLevel > 0 || (requirement.m_upgraderResource && requirement.m_amount > 0);
    }

    private static void ApplyTemplateUpgradeCost(Piece.Requirement target, Piece.Requirement template)
    {
        target.m_amountPerLevel = template.m_amountPerLevel;
        if (template.m_upgraderResource)
        {
            target.m_amount = template.m_amount;
            target.m_extraAmountOnlyOneIngredient = template.m_extraAmountOnlyOneIngredient;
            target.m_recover = template.m_recover;
        }
    }

    private static bool EnsureFallbackUpgradeRequirements(Recipe recipe)
    {
        bool hasUpgradeRequirements = false;
        foreach (Piece.Requirement requirement in recipe.m_resources ?? Array.Empty<Piece.Requirement>())
        {
            if (requirement?.m_resItem == null)
            {
                continue;
            }

            if (!requirement.m_upgraderResource && requirement.m_amountPerLevel <= 0 && requirement.m_amount > 0)
            {
                requirement.m_amountPerLevel = Mathf.Max(1, Mathf.CeilToInt(requirement.m_amount * 0.5f));
            }

            hasUpgradeRequirements |= HasUpgradeCost(requirement);
        }

        return hasUpgradeRequirements;
    }

    private static Piece.Requirement? FindRequirement(
        List<Piece.Requirement> requirements,
        Piece.Requirement template)
    {
        string prefabName = GetPrefabName(template.m_resItem.gameObject);
        foreach (Piece.Requirement requirement in requirements)
        {
            if (requirement?.m_resItem == null || requirement.m_upgraderResource != template.m_upgraderResource)
            {
                continue;
            }

            if (ReferenceEquals(requirement.m_resItem, template.m_resItem) ||
                string.Equals(GetPrefabName(requirement.m_resItem.gameObject), prefabName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(requirement.m_resItem.m_itemData.m_shared.m_name, template.m_resItem.m_itemData.m_shared.m_name, StringComparison.OrdinalIgnoreCase))
            {
                return requirement;
            }
        }

        return null;
    }

    private static int ConfigureWeaponDurability(ItemDrop.ItemData weapon)
    {
        ItemDrop.ItemData.SharedData sharedData = weapon.m_shared;
        if (InventoryLoadWarfareThrowableStackPatch.PreservesSavedStacks)
        {
            sharedData.m_maxStackSize = 1;
        }
        sharedData.m_autoStack = false;
        sharedData.m_useDurability = true;
        sharedData.m_canBeReparied = true;
        sharedData.m_ammoType = "";
        if (sharedData.m_useDurabilityDrain <= 0f)
        {
            sharedData.m_useDurabilityDrain = DefaultUseDurabilityDrain;
        }

        float previousMaxDurability = sharedData.m_maxDurability;
        bool maxDurabilityWasConsumableSized = sharedData.m_maxDurability <= sharedData.m_useDurabilityDrain + 0.001f;
        if (sharedData.m_maxDurability <= 0f || maxDurabilityWasConsumableSized)
        {
            sharedData.m_maxDurability = DefaultMaxDurability;
        }

        int projectileCount = PatchAttack(sharedData.m_attack) + PatchAttack(sharedData.m_secondaryAttack);

        bool initialized = weapon.m_customData.ContainsKey(DurabilityInitializedKey);
        if (!initialized || maxDurabilityWasConsumableSized)
        {
            if (weapon.m_durability <= 0f ||
                maxDurabilityWasConsumableSized && weapon.m_durability <= previousMaxDurability + 0.001f)
            {
                weapon.m_durability = weapon.GetMaxDurability();
            }

            weapon.m_customData[DurabilityInitializedKey] = "true";
        }

        return projectileCount;
    }

    private static void EnsureDropPrefab(ItemDrop.ItemData weapon)
    {
        ObjectDB? objectDb = ObjectDB.instance;
        if (weapon.m_dropPrefab != null || objectDb?.m_items == null || weapon.m_shared == null)
        {
            return;
        }

        EnsureDropPrefabLookup(objectDb);
        if (!DropPrefabsBySharedName.TryGetValue(weapon.m_shared.m_name, out GameObject? itemPrefab))
        {
            return;
        }

        weapon.m_dropPrefab = itemPrefab;
        PatchedWeaponPrefabNames.Add(GetPrefabName(itemPrefab));
        PatchedWeaponSharedNames.Add(weapon.m_shared.m_name);
    }

    private static void EnsureDropPrefabLookup(ObjectDB objectDb)
    {
        if (ReferenceEquals(_cachedDropPrefabObjectDb, objectDb))
        {
            return;
        }

        DropPrefabsBySharedName.Clear();
        _cachedDropPrefabObjectDb = objectDb;
        if (objectDb.m_items == null)
        {
            return;
        }

        foreach (GameObject itemPrefab in objectDb.m_items)
        {
            if (itemPrefab == null)
            {
                continue;
            }

            ItemDrop? itemDrop = itemPrefab.GetComponent<ItemDrop>();
            string? sharedName = itemDrop?.m_itemData?.m_shared?.m_name;
            if (!string.IsNullOrWhiteSpace(sharedName) && !DropPrefabsBySharedName.ContainsKey(sharedName!))
            {
                DropPrefabsBySharedName.Add(sharedName!, itemPrefab);
            }
        }
    }

    private static float GetDurabilityDrain(ItemDrop.ItemData weapon)
    {
        float drain = weapon.m_shared.m_useDurabilityDrain;
        return drain > 0f ? drain : DefaultUseDurabilityDrain;
    }

    // Recognition helpers intentionally accept both patched prefabs and copied item instances.
    private static bool IsWarfareThrowableProjectile(Projectile projectile)
    {
        if (IsWarfareThrowableWeapon(projectile.m_spawnItem) ||
            IsWarfareThrowableItemPrefab(projectile.m_spawnOnHit))
        {
            return true;
        }

        ItemDrop.ItemData? weapon = ProjectileAccess.GetWeapon(projectile);
        if (IsWarfareThrowableWeapon(weapon))
        {
            return true;
        }

        return ShouldPatchProjectilePrefabName(GetPrefabName(projectile.gameObject));
    }

    private static short ResolveProjectileToolTier(Projectile projectile)
    {
        short toolTier = 0;
        HitData? originalHitData = ProjectileAccess.GetOriginalHitData(projectile);
        if (originalHitData != null)
        {
            toolTier = originalHitData.m_toolTier;
        }

        ItemDrop.ItemData? weapon = ProjectileAccess.GetWeapon(projectile);
        if (weapon?.m_shared != null)
        {
            toolTier = (short)Mathf.Max(toolTier, weapon.m_shared.m_toolTier);
        }

        return toolTier;
    }

    internal static bool IsWarfareThrowableWeapon(ItemDrop.ItemData? item)
    {
        ItemDrop.ItemData.SharedData? sharedData = item?.m_shared;
        if (sharedData == null)
        {
            return false;
        }

        string prefabName = GetItemPrefabName(item);
        bool knownSharedName = PatchedWeaponSharedNames.Contains(sharedData.m_name);
        bool knownPrefabName = PatchedWeaponPrefabNames.Contains(prefabName) ||
                               IsWarfareThrowableWeaponPrefabName(prefabName);
        bool hasProjectileAttack = HasProjectileAttack(sharedData);
        if ((knownSharedName || knownPrefabName) && hasProjectileAttack)
        {
            return true;
        }

        if (!HasThrowingSkill(sharedData) || !hasProjectileAttack)
        {
            return false;
        }

        return string.IsNullOrEmpty(prefabName) ||
               IsWarfarePrefabName(prefabName) ||
               HasWarfareThrowableProjectileAttack(sharedData);
    }

    private static bool IsWarfareThrowableItemPrefab(GameObject? prefab)
    {
        if (prefab == null)
        {
            return false;
        }

        string prefabName = GetPrefabName(prefab);
        if (PatchedWeaponPrefabNames.Contains(prefabName) ||
            IsWarfareThrowableWeaponPrefabName(prefabName))
        {
            return true;
        }

        ItemDrop? itemDrop = prefab.GetComponent<ItemDrop>() ?? prefab.GetComponentInChildren<ItemDrop>();
        return IsWarfareThrowableWeapon(itemDrop?.m_itemData);
    }

    private static bool IsWarfareThrowableWeaponPrefab(GameObject itemPrefab, ItemDrop.ItemData.SharedData? sharedData)
    {
        if (sharedData == null || !HasProjectileAttack(sharedData))
        {
            return false;
        }

        string prefabName = GetPrefabName(itemPrefab);
        return IsWarfareThrowableWeaponPrefabName(prefabName) ||
               (HasThrowingSkill(sharedData) && IsWarfarePrefabName(prefabName));
    }

    private static bool HasThrowingSkill(ItemDrop.ItemData.SharedData sharedData)
    {
        return sharedData.m_skillType == ThrowingSkillType;
    }

    private static bool HasProjectileAttack(ItemDrop.ItemData.SharedData sharedData)
    {
        return IsProjectileAttack(sharedData.m_attack) || IsProjectileAttack(sharedData.m_secondaryAttack);
    }

    private static bool HasWarfareThrowableProjectileAttack(ItemDrop.ItemData.SharedData sharedData)
    {
        return UsesWarfareThrowableProjectile(sharedData.m_attack) ||
               UsesWarfareThrowableProjectile(sharedData.m_secondaryAttack);
    }

    private static bool IsProjectileAttack(Attack? attack)
    {
        return attack != null &&
               (attack.m_attackType == Attack.AttackType.Projectile || attack.m_attackProjectile != null);
    }

    private static bool UsesWarfareThrowableProjectile(Attack? attack)
    {
        return attack?.m_attackProjectile != null &&
               ShouldPatchProjectilePrefabName(GetPrefabName(attack.m_attackProjectile));
    }

    private static bool IsWarfareThrowableWeaponPrefabName(string prefabName)
    {
        return prefabName.StartsWith(ThrowableWeaponPrefix, StringComparison.OrdinalIgnoreCase) &&
               prefabName.EndsWith(WarfarePrefabSuffix, StringComparison.OrdinalIgnoreCase) &&
               !prefabName.EndsWith(ThrowableProjectileSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldPatchProjectilePrefabName(string prefabName)
    {
        return PatchedProjectilePrefabNames.Contains(prefabName) ||
               (prefabName.StartsWith(ThrowableProjectilePrefix, StringComparison.OrdinalIgnoreCase) &&
                prefabName.EndsWith(ThrowableProjectileSuffix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsWarfarePrefabName(string prefabName)
    {
        return prefabName.EndsWith(WarfarePrefabSuffix, StringComparison.OrdinalIgnoreCase);
    }

    internal static string GetPrefabName(GameObject prefab)
    {
        return WarfareTweaksCompat.NormalizePrefabName(prefab?.name);
    }

    internal static string GetItemPrefabName(ItemDrop.ItemData? item)
    {
        return item?.m_dropPrefab != null ? GetPrefabName(item.m_dropPrefab) : string.Empty;
    }

    private static bool LooksLikeWarfareThrowableItem(ItemDrop.ItemData? item)
    {
        ItemDrop.ItemData.SharedData? sharedData = item?.m_shared;
        if (sharedData == null)
        {
            return false;
        }

        string prefabName = GetItemPrefabName(item);
        return LooksLikeWarfareThrowableName(prefabName) ||
               LooksLikeWarfareThrowableName(sharedData.m_name) ||
               PatchedWeaponSharedNames.Contains(sharedData.m_name) ||
               PatchedWeaponPrefabNames.Contains(prefabName) ||
               (HasThrowingSkill(sharedData) && HasProjectileAttack(sharedData));
    }

    private static bool LooksLikeWarfareThrowableName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            name!.IndexOf("projectile", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return false;
        }

        return name.IndexOf(ThrowableWeaponPrefix, StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf(ThrowableSharedNameToken, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal readonly struct BrokenRemovalScope
    {
        internal BrokenRemovalScope(
            int depthToken,
            Inventory? previousInventory,
            ItemDrop.ItemData? previousItem)
        {
            DepthToken = depthToken;
            PreviousInventory = previousInventory;
            PreviousItem = previousItem;
        }

        internal int DepthToken { get; }

        internal Inventory? PreviousInventory { get; }

        internal ItemDrop.ItemData? PreviousItem { get; }
    }

    internal readonly struct ProjectileDurabilityDrainState
    {
        internal static readonly ProjectileDurabilityDrainState Empty = new(null, 0f);

        internal ProjectileDurabilityDrainState(ItemDrop.ItemData? weapon, float beforeDurability)
        {
            Weapon = weapon;
            BeforeDurability = beforeDurability;
        }

        internal ItemDrop.ItemData? Weapon { get; }

        internal float BeforeDurability { get; }

        internal bool Applies => Weapon != null;
    }
}
