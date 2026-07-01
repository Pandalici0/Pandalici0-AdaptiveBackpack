using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class BackpackPageInputPatches
{
    private static readonly FieldInfo? ItemControllersField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");
    private static readonly FieldInfo? HandleSlotChangedDelegateField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "handleSlotChangedDelegate");
    private static readonly FieldInfo? MaxSlotCountField = AccessTools.Field(typeof(XUiC_Backpack), "maxSlotCount");

    private static float nextWheelInputTime;
    private static int vanillaCurrentPage;

    [HarmonyPatch(typeof(XUiC_Backpack), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_Backpack_OnOpen_Postfix(XUiC_Backpack __instance)
    {
        if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            return;
        }

        TryBindVanillaBackpackPage(__instance, GetBackpackStacks(__instance));
    }

    [HarmonyPatch(typeof(XUiC_Backpack), "SetStacks")]
    [HarmonyPrefix]
    private static bool XUiC_Backpack_SetStacks_Prefix(XUiC_Backpack __instance, object[] __args)
    {
        try
        {
            if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
            {
                return true;
            }

            var stackList = __args.Length > 0 ? __args[0] as ItemStack[] : null;
            return !TryBindVanillaBackpackPage(__instance, stackList);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vanilla backpack SetStacks paging failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_Backpack), "UpdateBackend")]
    [HarmonyPrefix]
    private static bool XUiC_Backpack_UpdateBackend_Prefix(XUiC_Backpack __instance, object[] __args)
    {
        try
        {
            if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
            {
                return true;
            }

            var visibleSlots = __args.Length > 0 ? __args[0] as ItemStack[] : null;
            if (visibleSlots is null || visibleSlots.Length <= 0)
            {
                return true;
            }

            var mutableItems = GetMutableBackpackStacks(__instance);
            var backendItems = mutableItems ?? GetBackpackStacks(__instance);
            if (backendItems is null || backendItems.Length <= visibleSlots.Length)
            {
                return true;
            }

            var controllers = ItemControllersField?.GetValue(__instance) as XUiC_ItemStack[];
            if (controllers is null || controllers.Length <= 0)
            {
                return true;
            }

            var wroteAny = false;
            for (var index = 0; index < visibleSlots.Length && index < controllers.Length; index++)
            {
                var absoluteIndex = controllers[index]?.SlotNumber ?? -1;
                if (absoluteIndex < 0 || absoluteIndex >= backendItems.Length)
                {
                    continue;
                }

                if (StacksEquivalent(visibleSlots[index], backendItems[absoluteIndex]))
                {
                    continue;
                }

                backendItems[absoluteIndex] = visibleSlots[index] != null ? visibleSlots[index].Clone() : ItemStack.Empty.Clone();
                wroteAny = true;
            }

            if (!wroteAny)
            {
                return false;
            }

            if (mutableItems is null && !TrySetBackpackStacksLightweight(__instance.xui, backendItems))
            {
                __instance.xui.PlayerInventory.SetBackpackItemStacks(backendItems);
            }

            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vanilla backpack UpdateBackend paging failed: {exception}");
            return true;
        }
    }

    private static bool StacksEquivalent(ItemStack? left, ItemStack? right)
    {
        var leftEmpty = left is null || left.IsEmpty();
        var rightEmpty = right is null || right.IsEmpty();
        if (leftEmpty || rightEmpty)
        {
            return leftEmpty == rightEmpty;
        }

        return left!.count == right!.count && left.itemValue.Equals(right.itemValue);
    }

    [HarmonyPatch(typeof(XUiC_BackpackWindow), "UpdateInput")]
    [HarmonyPostfix]
    private static void XUiC_BackpackWindow_UpdateInput_Postfix(XUiC_BackpackWindow __instance)
    {
        try
        {
            if (__instance?.xui is null || !__instance.IsOpen)
            {
                return;
            }

            var requestedPage = ReadWheelPage(__instance.xui);

            if (requestedPage >= 0)
            {
                TrySelectPage(__instance, requestedPage);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Backpack page input failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_SimpleButton), "Btn_OnPress")]
    [HarmonyPostfix]
    private static void XUiC_SimpleButton_Btn_OnPress_Postfix(XUiC_SimpleButton __instance)
    {
        try
        {
            if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx || __instance?.xui is null)
            {
                return;
            }

            if (!IsInsideWindow(__instance, "windowBackpack"))
            {
                return;
            }

            var id = __instance.ViewComponent?.ID ?? string.Empty;
            if (!id.StartsWith("paddyPage", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!int.TryParse(id.Substring("paddyPage".Length), out var page) || page < 1 || page > GetConfiguredPageCount())
            {
                return;
            }

            TrySelectVanillaPage(__instance.xui, page - 1);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vanilla backpack page button failed: {exception}");
        }
    }

    private static int ReadWheelPage(XUi xui)
    {
        if (AdaptiveBackpackRuntime.Settings?.Paging.ShiftMouseWheel != true)
        {
            return -1;
        }

        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (!shift || Time.unscaledTime < nextWheelInputTime)
        {
            return -1;
        }

        var delta = Input.mouseScrollDelta.y;
        if (Mathf.Abs(delta) < 0.01f)
        {
            delta = Input.GetAxis("Mouse ScrollWheel");
        }

        if (Mathf.Abs(delta) < 0.01f)
        {
            return -1;
        }

        nextWheelInputTime = Time.unscaledTime + 0.15f;
        var current = AdaptiveBackpackRuntime.ActiveLayoutIsSmx
            ? SmxBackpackPagingPatches.CurrentPage
            : vanillaCurrentPage;
        return Mathf.Clamp(current + (delta > 0 ? -1 : 1), 0, GetConfiguredPageCount() - 1);
    }

    private static void TrySelectPage(XUiC_BackpackWindow window, int page)
    {
        if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            SmxBackpackPagingPatches.TrySelectPage(window.xui, page);
            return;
        }

        TrySelectVanillaPage(window.xui, page);
    }

    internal static int CurrentPage => vanillaCurrentPage;

    internal static bool TryRefreshCurrentPage(XUi? xui)
    {
        return TrySelectVanillaPage(xui, vanillaCurrentPage);
    }

    private static bool TrySelectVanillaPage(XUi? xui, int page)
    {
        if (xui is null || page < 0 || page >= GetConfiguredPageCount())
        {
            return false;
        }

        var backpack = xui.GetChildByType<XUiC_Backpack>();
        if (backpack is null)
        {
            return false;
        }

        BackpackSlotLockState.CaptureVisibleLocks(ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[], vanillaCurrentPage);
        vanillaCurrentPage = page;
        return TryBindVanillaBackpackPage(backpack, GetBackpackStacks(backpack));
    }

    private static bool TryBindVanillaBackpackPage(XUiC_Backpack? backpack, ItemStack[]? backendItems)
    {
        if (backpack is null || backendItems is null || AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            return false;
        }

        var controllers = ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[];
        if (controllers is null || controllers.Length <= 0 || backendItems.Length <= controllers.Length)
        {
            return false;
        }

        var visibleSlots = controllers.Length;
        var maxPage = Math.Max(0, (backendItems.Length - 1) / Math.Max(1, visibleSlots));
        vanillaCurrentPage = Mathf.Clamp(vanillaCurrentPage, 0, Math.Min(GetConfiguredPageCount() - 1, maxPage));
        var start = vanillaCurrentPage * visibleSlots;
        var infoWindow = backpack.xui?.GetChildByType<XUiC_ItemInfoWindow>();
        var handler = HandleSlotChangedDelegateField?.GetValue(backpack) as XUiEvent_SlotChangedEventHandler;
        var maxSlotCount = GetUnlockedCarrySlots(backpack.xui, backendItems.Length);

        MaxSlotCountField?.SetValue(backpack, maxSlotCount);
        BackpackSlotLockState.EnsureLength(backendItems.Length);

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            if (handler is not null)
            {
                controller.SlotChangedEvent -= handler;
            }

            var absoluteIndex = start + index;
            var visibleStack = absoluteIndex < backendItems.Length
                ? backendItems[absoluteIndex].Clone()
                : ItemStack.Empty.Clone();

            controller.ForceSetItemStack(visibleStack);
            controller.SlotNumber = absoluteIndex;
            controller.InfoWindow = infoWindow;
            controller.StackLocation = XUiC_ItemStack.StackLocationTypes.Backpack;
            BackpackLockPatches.ApplyBackpackControllerLock(controller, BackpackSlotLockState.IsLocked(absoluteIndex));

            var locked = absoluteIndex >= maxSlotCount;
            if (controller.AttributeLock != locked)
            {
                controller.AttributeLock = locked;
            }

            controller.ForceRefreshItemStack();

            if (handler is not null)
            {
                controller.SlotChangedEvent += handler;
            }

            controller.IsDirty = true;
            controller.ViewComponent?.SetDirty();
        }

        backpack.IsDirty = true;
        backpack.ViewComponent?.SetDirty();
        UpdateVanillaPageButtonStates(backpack.xui, backendItems, visibleSlots);
        return true;
    }

    private static ItemStack[]? GetBackpackStacks(XUiC_Backpack? backpack)
    {
        return backpack?.xui?.PlayerInventory?.GetBackpackItemStacks();
    }

    private static ItemStack[]? GetMutableBackpackStacks(XUiC_Backpack? backpack)
    {
        try
        {
            return backpack?.xui?.playerUI?.entityPlayer?.bag?.GetSlots();
        }
        catch
        {
            return null;
        }
    }

    private static bool TrySetBackpackStacksLightweight(XUi? xui, ItemStack[] stacks)
    {
        try
        {
            var bag = xui?.playerUI?.entityPlayer?.bag;
            if (bag is null)
            {
                return false;
            }

            bag.SetSlots(stacks);
            return true;
        }
        catch
        {
            return false;
        }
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

    private static void UpdateVanillaPageButtonStates(XUi? xui, ItemStack[]? backendItems = null, int visibleSlots = 0)
    {
        var backpackWindow = xui?.GetChildByType<XUiC_BackpackWindow>();
        if (backpackWindow is null)
        {
            return;
        }

        UpdateVanillaPageButtonStates(GetRoot(backpackWindow), backendItems, visibleSlots);
    }

    private static void UpdateVanillaPageButtonStates(XUiController controller, ItemStack[]? backendItems, int visibleSlots)
    {
        if (controller is XUiC_SimpleButton button)
        {
            var id = button.ViewComponent?.ID ?? string.Empty;
            if (id.StartsWith("paddyPage", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.Substring("paddyPage".Length), out var page))
            {
                button.Text = BuildPageButtonText(page, backendItems, visibleSlots);
                button.Button.Selected = page == vanillaCurrentPage + 1;
                button.Button.SetDirty();
            }
        }

        foreach (var child in controller.Children)
        {
            UpdateVanillaPageButtonStates(child, backendItems, visibleSlots);
        }
    }

    private static string BuildPageButtonText(int page, ItemStack[]? backendItems, int visibleSlots)
    {
        var mode = AdaptiveBackpackRuntime.Settings?.Paging.PageFillDisplayMode ?? "count";
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase) || backendItems is null || visibleSlots <= 0 || page <= 0)
        {
            return page.ToString();
        }

        var start = (page - 1) * visibleSlots;
        if (start >= backendItems.Length)
        {
            return page.ToString();
        }

        var limit = Math.Min(visibleSlots, backendItems.Length - start);
        var used = 0;
        for (var index = 0; index < limit; index++)
        {
            var stack = backendItems[start + index];
            if (stack is not null && !stack.IsEmpty())
            {
                used++;
            }
        }

        if (string.Equals(mode, "percent", StringComparison.OrdinalIgnoreCase))
        {
            var percent = limit <= 0 ? 0 : Mathf.RoundToInt(used * 100f / limit);
            return $"{page}\n{percent}%";
        }

        return $"{page}\n{used}/{limit}";
    }

    private static XUiController GetRoot(XUiController controller)
    {
        while (controller.Parent is not null)
        {
            controller = controller.Parent;
        }

        return controller;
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

    private static int GetConfiguredPageCount()
    {
        return Math.Max(1, AdaptiveBackpackRuntime.Settings?.Paging.FixedPages ?? 4);
    }
}
