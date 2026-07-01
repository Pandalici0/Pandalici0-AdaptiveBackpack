using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class SmxLootOverflowVisibilityPatches
{
    private static readonly Type? QuartzItemStackType = OptionalTypeResolver.Find("Quartz.XUiC_ItemStack");
    private static readonly Type? QuartzLootContainerType = OptionalTypeResolver.Find("Quartz.XUiC_LootContainer");

    [HarmonyPrepare]
    private static bool Prepare()
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx && QuartzItemStackType is not null;
    }

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx || QuartzItemStackType is null)
        {
            yield break;
        }

        var method = AccessTools.Method(
            QuartzItemStackType,
            "GetBindingValueInternal",
            new[] { typeof(string).MakeByRefType(), typeof(string) });
        if (method is not null)
        {
            yield return method;
        }
    }

    internal static MethodBase? GetQuartzLootContainerOnOpen()
    {
        return QuartzLootContainerType is null
            ? null
            : AccessTools.DeclaredMethod(QuartzLootContainerType, "OnOpen", Type.EmptyTypes);
    }

    internal static MethodBase? GetQuartzItemStackUpdate()
    {
        return QuartzItemStackType is null
            ? null
            : AccessTools.DeclaredMethod(QuartzItemStackType, "Update", new[] { typeof(float) });
    }

    [HarmonyPostfix]
    private static void GetBindingValueInternal_Postfix(object __instance, ref string __0, string __1, ref bool __result)
    {
        if (!string.Equals(__1, "container_slots", StringComparison.OrdinalIgnoreCase) ||
            __instance is not XUiController itemStack)
        {
            return;
        }

        var lootContainer = itemStack.GetParentByType<XUiC_LootContainer>();
        if (!VehicleStorageLimitPatches.TryGetSmxLootVisibleSlotCount(lootContainer, out var visibleSlots))
        {
            return;
        }

        __0 = visibleSlots.ToString(CultureInfo.InvariantCulture);
        __result = true;
    }
}

[HarmonyPatch]
internal static class SmxLootOverflowItemStackUpdatePatches
{
    [HarmonyPrepare]
    private static bool Prepare()
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx &&
               SmxLootOverflowVisibilityPatches.GetQuartzItemStackUpdate() is not null;
    }

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            yield break;
        }

        var method = SmxLootOverflowVisibilityPatches.GetQuartzItemStackUpdate();
        if (method is not null)
        {
            yield return method;
        }
    }

    [HarmonyPostfix]
    private static void Update_Postfix(object __instance)
    {
        if (__instance is XUiC_ItemStack itemStack)
        {
            VehicleStorageLimitPatches.HideSmxLootOverflowItemStack(itemStack);
        }
    }
}

[HarmonyPatch]
internal static class SmxLootOverflowOnOpenPatches
{
    [HarmonyPrepare]
    private static bool Prepare()
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx &&
               SmxLootOverflowVisibilityPatches.GetQuartzLootContainerOnOpen() is not null;
    }

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            yield break;
        }

        var method = SmxLootOverflowVisibilityPatches.GetQuartzLootContainerOnOpen();
        if (method is not null)
        {
            yield return method;
        }
    }

    [HarmonyPostfix]
    private static void OnOpen_Postfix(object __instance)
    {
        if (__instance is XUiC_LootContainer lootContainer)
        {
            VehicleStorageLimitPatches.RefreshSmxLootOverflowVisibility(lootContainer);
        }
    }
}
