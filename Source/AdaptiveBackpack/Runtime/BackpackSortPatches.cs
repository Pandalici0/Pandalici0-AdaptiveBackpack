using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class BackpackSortPatches
{
    private static readonly FieldInfo? ItemControllersField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls), "Sort")]
    [HarmonyPrefix]
    private static bool XUiC_ContainerStandardControls_Sort_Prefix(XUiC_ContainerStandardControls __instance)
    {
        try
        {
            if (__instance?.xui is null || !IsInsideWindow(__instance, "windowBackpack"))
            {
                return true;
            }

            var backpack = __instance.xui.GetChildByType<XUiC_Backpack>();
            if (backpack is null)
            {
                return true;
            }

            var controllers = ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[];
            var inventory = __instance.xui.PlayerInventory;
            var stacks = inventory?.GetBackpackItemStacks();
            if (inventory is null || controllers is null || controllers.Length <= 0 || stacks is null || stacks.Length <= controllers.Length)
            {
                return true;
            }

            var currentPage = AdaptiveBackpackRuntime.ActiveLayoutIsSmx
                ? SmxBackpackPagingPatches.CurrentPage
                : BackpackPageInputPatches.CurrentPage;
            BackpackSlotLockState.CaptureVisibleLocks(controllers, currentPage);
            BackpackSlotLockState.EnsureLength(stacks.Length);

            var sorted = StackSortUtil.CombineAndSortStacks(stacks, 0, BackpackSlotLockState.CreateIgnoredSlots(stacks.Length));
            if (sorted is null || sorted.Length <= 0)
            {
                return true;
            }

            inventory.SetBackpackItemStacks(sorted);
            if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
            {
                SmxBackpackPagingPatches.TrySelectPage(__instance.xui, currentPage);
            }
            else
            {
                BackpackPageInputPatches.TryRefreshCurrentPage(__instance.xui);
            }

            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Backpack page-aware sort failed: {exception}");
            return true;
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
