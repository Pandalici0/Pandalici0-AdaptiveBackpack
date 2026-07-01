using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class BagSizePatches
{
    private static FieldInfo? bagItemsField;
    private static bool warnedShrinkOverflow;

    internal static int DesiredSlots => AdaptiveBackpackRuntime.Settings?.Backpack.TotalSlots ?? 180;

    private static FieldInfo? BagItemsField => bagItemsField ??= AccessTools.Field(typeof(Bag), "items");

    private static ItemStack[] NormalizeSlots(ItemStack[]? original, int desired)
    {
        desired = Math.Max(1, desired);

        if (original is null)
        {
            return ItemStack.CreateArray(desired);
        }

        if (original.Length == desired)
        {
            return original;
        }

        var resized = ItemStack.CreateArray(desired);
        var copy = Math.Min(original.Length, desired);

        for (var index = 0; index < copy; index++)
        {
            resized[index] = original[index] != null ? original[index].Clone() : ItemStack.Empty.Clone();
        }

        if (original.Length < desired)
        {
            return resized;
        }

        var leftovers = new List<ItemStack>();
        for (var index = desired; index < original.Length; index++)
        {
            var stack = original[index];
            if (stack is null || stack.IsEmpty())
            {
                continue;
            }

            var moving = stack.Clone();
            if (!TryAddItemToArray(resized, desired, moving) || moving.count > 0)
            {
                leftovers.Add(moving.Clone());
            }
        }

        if (leftovers.Count <= 0)
        {
            return resized;
        }

        var preserved = ItemStack.CreateArray(desired + leftovers.Count);
        for (var index = 0; index < desired; index++)
        {
            preserved[index] = resized[index] != null ? resized[index].Clone() : ItemStack.Empty.Clone();
        }

        for (var index = 0; index < leftovers.Count; index++)
        {
            preserved[desired + index] = leftovers[index] != null ? leftovers[index].Clone() : ItemStack.Empty.Clone();
        }

        if (!warnedShrinkOverflow)
        {
            warnedShrinkOverflow = true;
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Backpack page count was reduced, but {leftovers.Count} overflow stack(s) could not fit into the new {desired} slots. They are preserved in temporary recovery slots; move them into valid space before adding more items.");
        }

        return preserved;
    }

    private static bool TryAddItemToArray(ItemStack[] target, int limit, ItemStack moving)
    {
        if (target is null || moving is null || moving.IsEmpty() || limit <= 0)
        {
            return false;
        }

        limit = Math.Min(limit, target.Length);

        for (var index = 0; index < limit && moving.count > 0; index++)
        {
            var slot = target[index];
            if (slot is null || slot.IsEmpty())
            {
                continue;
            }

            var transfer = slot.StackTransferCount(moving);
            if (transfer <= 0)
            {
                continue;
            }

            slot.count += transfer;
            moving.count -= transfer;
            target[index] = slot;
        }

        for (var index = 0; index < limit && moving.count > 0; index++)
        {
            var slot = target[index];
            if (slot is not null && !slot.IsEmpty())
            {
                continue;
            }

            target[index] = moving.Clone();
            moving.count = 0;
        }

        return moving.count <= 0;
    }

    internal static void EnsureBagSize(Bag? bag)
    {
        try
        {
            if (bag is null || BagItemsField is null)
            {
                return;
            }

            var current = BagItemsField.GetValue(bag) as ItemStack[];
            var resized = NormalizeSlots(current, DesiredSlots);

            if (!ReferenceEquals(current, resized))
            {
                BagItemsField.SetValue(bag, resized);
                bag.onBackpackChanged();
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] EnsureBagSize failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(Bag), "Clear")]
    [HarmonyPostfix]
    private static void Bag_Clear_Postfix(Bag __instance)
    {
        EnsureBagSize(__instance);
    }

    [HarmonyPatch(typeof(XUiC_Backpack), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_Backpack_OnOpen_Postfix(XUiC_Backpack __instance)
    {
        EnsureBagSize(__instance?.xui?.playerUI?.entityPlayer?.bag);
    }

    [HarmonyPatch(typeof(XUiC_BackpackWindow), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_BackpackWindow_OnOpen_Postfix(XUiC_BackpackWindow __instance)
    {
        EnsureBagSize(__instance?.xui?.playerUI?.entityPlayer?.bag);
    }
}

[HarmonyPatch]
internal static class LegacyBagCheckAssignedPatch
{
    [HarmonyPrepare]
    private static bool Prepare()
    {
        return TargetMethod() is not null;
    }

    [HarmonyTargetMethod]
    private static MethodBase? TargetMethod()
    {
        return typeof(Bag).GetMethod("checkBagAssigned", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    }

    [HarmonyPrefix]
    private static void Prefix(Bag __instance, ref int slotCount)
    {
        if (slotCount < BagSizePatches.DesiredSlots)
        {
            slotCount = BagSizePatches.DesiredSlots;
        }

        BagSizePatches.EnsureBagSize(__instance);
    }
}
