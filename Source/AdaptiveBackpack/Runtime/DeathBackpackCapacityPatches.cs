using System;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class DeathBackpackCapacityPatches
{
    private static int DesiredSlots => Math.Max(
        AdaptiveBackpackRuntime.Settings?.DeathBackpack.TotalSlots ?? 225,
        (AdaptiveBackpackRuntime.Settings?.Backpack.TotalSlots ?? 180) + 45);

    [HarmonyPatch(typeof(EntityFactory), nameof(EntityFactory.CreateEntity), new[] { typeof(int), typeof(Vector3) })]
    [HarmonyPostfix]
    private static void EntityFactory_CreateEntity_Postfix(Entity __result)
    {
        EnsureDeathBackpackCapacity(__result);
    }

    [HarmonyPatch(typeof(EntityBackpack), "Start")]
    [HarmonyPostfix]
    private static void EntityBackpack_Start_Postfix(EntityBackpack __instance)
    {
        EnsureDeathBackpackCapacity(__instance);
    }

    [HarmonyPatch(typeof(EntityBackpack), "Read")]
    [HarmonyPostfix]
    private static void EntityBackpack_Read_Postfix(EntityBackpack __instance)
    {
        EnsureDeathBackpackCapacity(__instance);
    }

    private static void EnsureDeathBackpackCapacity(Entity? entity)
    {
        try
        {
            if (entity is not EntityBackpack backpack || backpack.bag is null)
            {
                return;
            }

            var current = backpack.bag.GetSlots();
            if (current is null || current.Length >= DesiredSlots)
            {
                return;
            }

            var resized = ItemStack.CreateArray(DesiredSlots);
            for (var index = 0; index < current.Length; index++)
            {
                resized[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            backpack.bag.SetSlots(resized);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death backpack capacity patch failed: {exception}");
        }
    }
}
