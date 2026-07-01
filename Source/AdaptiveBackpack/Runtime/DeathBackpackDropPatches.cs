using System;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class DeathBackpackDropPatches
{
    private static int dropBackpackDepth;

    private static int DesiredSlots => Math.Max(
        AdaptiveBackpackRuntime.Settings?.DeathBackpack.TotalSlots ?? 225,
        (AdaptiveBackpackRuntime.Settings?.Backpack.TotalSlots ?? 180) + 45);

    [HarmonyPatch(typeof(EntityPlayerLocal), "dropBackpack")]
    [HarmonyPrefix]
    private static void EntityPlayerLocal_DropBackpack_Prefix(EntityPlayerLocal __instance)
    {
        AdaptiveLootPagingPatches.CaptureDeathRecoverySnapshot(__instance);
        dropBackpackDepth++;
    }

    [HarmonyPatch(typeof(EntityPlayerLocal), "dropBackpack")]
    [HarmonyFinalizer]
    private static void EntityPlayerLocal_DropBackpack_Finalizer()
    {
        dropBackpackDepth = Math.Max(0, dropBackpackDepth - 1);
    }

    [HarmonyPatch(typeof(Bag), nameof(Bag.AddItem))]
    [HarmonyPostfix]
    private static void Bag_AddItem_Postfix(Bag __instance, ItemStack _itemStack, ref bool __result)
    {
        try
        {
            if (__result || dropBackpackDepth <= 0 || __instance is null || _itemStack is null || _itemStack.IsEmpty())
            {
                return;
            }

            var slots = __instance.GetSlots();
            if (slots is null || slots.Length >= DesiredSlots)
            {
                return;
            }

            var expanded = ItemStack.CreateArray(DesiredSlots);
            for (var index = 0; index < slots.Length; index++)
            {
                expanded[index] = slots[index] != null ? slots[index].Clone() : ItemStack.Empty.Clone();
            }

            __instance.SetSlots(expanded);
            __result = __instance.AddItem(_itemStack);
            Debug.Log((object)$"[PaddyAdaptiveBackpack] Expanded death backpack during drop from {slots.Length} to {DesiredSlots} slots; retry result={__result}, remaining={_itemStack.count}.");
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death backpack drop expansion failed: {exception}");
        }
    }
}
