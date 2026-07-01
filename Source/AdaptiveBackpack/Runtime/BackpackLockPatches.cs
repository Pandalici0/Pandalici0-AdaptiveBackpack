using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class BackpackLockPatches
{
    private static readonly FieldInfo? ItemControllersField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");
    private static bool applyingPageMask;

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls), "get_LockedSlots")]
    [HarmonyPostfix]
    private static void XUiC_ContainerStandardControls_get_LockedSlots_Postfix(XUiC_ContainerStandardControls __instance, ref PackedBoolArray __result)
    {
        try
        {
            if (!TryGetBackpackLockContext(__instance, out _, out var visibleSlots, out var currentPage, out var maxSlotCount))
            {
                return;
            }

            __result = BackpackSlotLockState.CreatePageMask(currentPage, visibleSlots, maxSlotCount);
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Page lock read failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls), "set_LockedSlots")]
    [HarmonyPrefix]
    private static void XUiC_ContainerStandardControls_set_LockedSlots_Prefix(XUiC_ContainerStandardControls __instance, ref PackedBoolArray value)
    {
        try
        {
            if (!TryGetBackpackLockContext(__instance, out _, out var visibleSlots, out var currentPage, out var maxSlotCount))
            {
                return;
            }

            var currentMask = BackpackSlotLockState.CreatePageMask(currentPage, visibleSlots, maxSlotCount);
            if (value is null || value.Length < visibleSlots)
            {
                value = currentMask;
                return;
            }

            if (!MasksEqual(value, currentMask))
            {
                BackpackSlotLockState.ApplyPageMask(value, currentPage, visibleSlots, maxSlotCount);
                currentMask = BackpackSlotLockState.CreatePageMask(currentPage, visibleSlots, maxSlotCount);
            }

            value = currentMask;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Page lock write failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_ItemStack), "set_UserLockedSlot")]
    [HarmonyPostfix]
    private static void XUiC_ItemStack_set_UserLockedSlot_Postfix(XUiC_ItemStack __instance, bool value)
    {
        try
        {
            if (applyingPageMask || __instance is null ||
                __instance.StackLocation != XUiC_ItemStack.StackLocationTypes.Backpack ||
                !IsInsideWindow(__instance, "windowBackpack"))
            {
                return;
            }

            BackpackSlotLockState.SetLocked(__instance.SlotNumber, value);
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Page lock capture failed: {exception.Message}");
        }
    }

    private static bool TryGetBackpackLockContext(
        XUiC_ContainerStandardControls? controls,
        out XUiC_Backpack? backpack,
        out int visibleSlots,
        out int currentPage,
        out int maxSlotCount)
    {
        backpack = null;
        visibleSlots = 0;
        currentPage = 0;
        maxSlotCount = 0;

        if (controls?.xui is null || !IsInsideWindow(controls, "windowBackpack"))
        {
            return false;
        }

        backpack = controls.xui.GetChildByType<XUiC_Backpack>();
        var controllers = ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[];
        if (backpack is null || controllers is null || controllers.Length <= 0)
        {
            return false;
        }

        var stacks = controls.xui.PlayerInventory?.GetBackpackItemStacks();
        if (stacks is null || stacks.Length <= controllers.Length)
        {
            return false;
        }

        visibleSlots = controllers.Length;
        currentPage = AdaptiveBackpackRuntime.ActiveLayoutIsSmx
            ? SmxBackpackPagingPatches.CurrentPage
            : BackpackPageInputPatches.CurrentPage;
        maxSlotCount = GetUnlockedCarrySlots(controls.xui, stacks.Length);
        BackpackSlotLockState.EnsureLength(stacks.Length);
        return true;
    }

    internal static void ApplyBackpackControllerLock(XUiC_ItemStack controller, bool locked)
    {
        applyingPageMask = true;
        try
        {
            controller.UserLockedSlot = locked;
        }
        finally
        {
            applyingPageMask = false;
        }
    }

    private static bool MasksEqual(PackedBoolArray? left, PackedBoolArray? right)
    {
        if (left is null || right is null || left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (left[index] != right[index])
            {
                return false;
            }
        }

        return true;
    }

    private static int GetUnlockedCarrySlots(XUi? xui, int fallback)
    {
        try
        {
            var player = xui?.playerUI?.entityPlayer;
            if (player is null)
            {
                return fallback;
            }

            var value = EffectManager.GetValue(
                PassiveEffects.CarryCapacity,
                null,
                0f,
                player,
                null,
                default,
                true,
                true,
                true,
                true,
                true,
                -1,
                true,
                false);

            return Math.Max(0, Mathf.RoundToInt(value));
        }
        catch
        {
            return fallback;
        }
    }

    private static bool IsInsideWindow(XUiController controller, string windowId)
    {
        for (var current = controller; current is not null; current = current.Parent)
        {
            var id = current.ViewComponent?.ID ?? string.Empty;
            if (id.Equals(windowId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
