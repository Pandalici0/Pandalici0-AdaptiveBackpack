using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class SmxBackpackPagingPatches
{
    private static readonly Type? QuartzBackpackType = OptionalTypeResolver.Find("Quartz.XUiC_Backpack");
    private static readonly FieldInfo? ItemControllersField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");
    private static readonly FieldInfo? HandleSlotChangedDelegateField = AccessTools.Field(typeof(XUiC_ItemStackGrid), "handleSlotChangedDelegate");
    private static readonly FieldInfo? MaxSlotCountField = AccessTools.Field(typeof(XUiC_Backpack), "maxSlotCount");
    private static int currentPage;

    [HarmonyPrepare]
    private static bool Prepare()
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx && QuartzBackpackType is not null;
    }

    [HarmonyTargetMethods]
    private static MethodBase[] TargetMethods()
    {
        if (QuartzBackpackType is null || !AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            return Array.Empty<MethodBase>();
        }

        return new MethodBase?[]
        {
            AccessTools.Method(QuartzBackpackType, "OnOpen"),
            AccessTools.Method(QuartzBackpackType, "SetStacks", new[] { typeof(ItemStack[]) }),
            AccessTools.Method(QuartzBackpackType, "HandleSlotChangedEvent", new[] { typeof(int), typeof(ItemStack) }),
            AccessTools.Method(typeof(XUiC_TabSelector), "TabButtonClicked", new[] { typeof(XUiC_TabSelectorButton) }),
            AccessTools.Method(typeof(XUiC_SimpleButton), "Btn_OnPress")
        }.Where(method => method is not null).Cast<MethodBase>().ToArray();
    }

    [HarmonyPrefix]
    private static bool Prefix(MethodBase __originalMethod, object __instance, object[] __args)
    {
        try
        {
            if (__originalMethod.Name == "OnOpen")
            {
                currentPage = 0;
                BackpackSlotLockState.CaptureVisibleLocks(ItemControllersField?.GetValue(__instance) as XUiC_ItemStack[], currentPage);
                return true;
            }

            if (__originalMethod.Name == "SetStacks")
            {
                var stackList = __args.Length > 0 ? __args[0] as ItemStack[] : null;
                return !TryBindQuartzBackpackPage(__instance, stackList);
            }

            if (__originalMethod.Name == "HandleSlotChangedEvent")
            {
                var slotNumber = __args.Length > 0 && __args[0] is int slot ? slot : -1;
                var stack = __args.Length > 1 ? __args[1] as ItemStack : null;
                return !TryHandleQuartzBackpackSlotChanged(__instance, slotNumber, stack);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] SMX backpack paging prefix failed: {exception}");
        }

        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(MethodBase __originalMethod, object __instance, object[] __args)
    {
        try
        {
            if (__originalMethod.Name == "Btn_OnPress" && __instance is XUiController button)
            {
                TryHandleSimplePageButtonClick(button);
                return;
            }

            if (__originalMethod.Name != "TabButtonClicked" || __instance is not XUiC_TabSelector selector)
            {
                return;
            }

            if (!IsInsideWindow(selector, "windowBackpack"))
            {
                return;
            }

            var page = selector.SelectedTabIndex;
            if (page < 0 || page >= GetConfiguredPageCount())
            {
                return;
            }

            var backpack = selector.SelectedTab is not null
                ? FindQuartzBackpack(selector.SelectedTab)
                : FindQuartzBackpack(GetRoot(selector));
            if (backpack is null)
            {
                Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] SMX backpack page {page + 1} selected, but no Quartz backpack controller was found in the selected tab.");
                return;
            }

            BackpackSlotLockState.CaptureVisibleLocks(ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[], currentPage);
            currentPage = page;
            var stacks = GetBackpackStacks(backpack);
            if (stacks is not null)
            {
                TryBindQuartzBackpackPage(backpack, stacks);
                var controllerCount = (ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[])?.Length ?? 0;
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] SMX backpack tab click failed: {exception}");
        }
    }

    private static void TryHandleSimplePageButtonClick(XUiController button)
    {
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            return;
        }

        if (!IsInsideWindow(button, "windowBackpack"))
        {
            return;
        }

        var id = button.ViewComponent?.ID ?? string.Empty;
        if (!id.StartsWith("paddyPage", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!int.TryParse(id.Substring("paddyPage".Length), out var page) || page < 1 || page > GetConfiguredPageCount())
        {
            return;
        }

        TrySelectPage(button.xui, page - 1);
    }

    internal static int CurrentPage => currentPage;

    internal static bool TrySelectPage(XUi? xui, int page)
    {
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx || xui is null || page < 0 || page >= GetConfiguredPageCount())
        {
            return false;
        }

        var backpack = xui.GetChildByType<XUiC_Backpack>();
        if (backpack is null)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] SMX backpack page {page + 1} selected, but no Quartz backpack controller was found.");
            return false;
        }

        var stacks = GetBackpackStacks(backpack);
        if (stacks is null)
        {
            return false;
        }

        BackpackSlotLockState.CaptureVisibleLocks(ItemControllersField?.GetValue(backpack) as XUiC_ItemStack[], currentPage);
        currentPage = page;
        TryBindQuartzBackpackPage(backpack, stacks);
        UpdateSmxPageButtonStates(xui);
        return true;
    }

    private static bool TryBindQuartzBackpackPage(object instance, ItemStack[]? backendItems)
    {
        if (!IsQuartzBackpack(instance) || backendItems is null)
        {
            return false;
        }

        var backpack = instance as XUiC_Backpack;
        var controllers = ItemControllersField?.GetValue(instance) as XUiC_ItemStack[];
        if (backpack is null || controllers is null || controllers.Length <= 0)
        {
            return false;
        }

        var visibleSlots = controllers.Length;
        var maxPage = Math.Max(0, (backendItems.Length - 1) / Math.Max(1, visibleSlots));
        currentPage = Mathf.Clamp(currentPage, 0, Math.Min(GetConfiguredPageCount() - 1, maxPage));
        var start = currentPage * visibleSlots;
        var infoWindow = backpack.xui.GetChildByType<XUiC_ItemInfoWindow>();
        var handler = HandleSlotChangedDelegateField?.GetValue(instance) as XUiEvent_SlotChangedEventHandler;
        var maxSlotCount = GetUnlockedCarrySlots(backpack.xui, backendItems.Length);

        MaxSlotCountField?.SetValue(instance, maxSlotCount);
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
            BackpackLockPatches.ApplyBackpackControllerLock(controller, absoluteIndex < maxSlotCount && BackpackSlotLockState.IsLocked(absoluteIndex));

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
            if (controller.ViewComponent is not null)
            {
                controller.ViewComponent.SetDirty();
            }
        }

        backpack.IsDirty = true;
        if (backpack.ViewComponent is not null)
        {
            backpack.ViewComponent.SetDirty();
        }

        UpdateSmxPageButtonStates(backpack.xui, backendItems, visibleSlots);
        return true;
    }

    private static bool TryHandleQuartzBackpackSlotChanged(object instance, int slotNumber, ItemStack? stack)
    {
        if (!IsQuartzBackpack(instance))
        {
            return false;
        }

        var controllers = ItemControllersField?.GetValue(instance) as XUiC_ItemStack[];
        var backpack = instance as XUiC_Backpack;
        var stacks = GetBackpackStacks(instance);
        if (backpack is null || controllers is null || stacks is null || stacks.Length <= controllers.Length)
        {
            return false;
        }

        if (stack is null || slotNumber < 0 || slotNumber >= stacks.Length)
        {
            return false;
        }

        stacks[slotNumber] = stack.Clone();
        backpack.xui.PlayerInventory.SetBackpackItemStacks(stacks);
        return true;
    }

    private static bool IsQuartzBackpack(object? instance)
    {
        return instance is not null && QuartzBackpackType is not null && QuartzBackpackType.IsInstanceOfType(instance);
    }

    private static ItemStack[]? GetBackpackStacks(object instance)
    {
        return (instance as XUiC_Backpack)?.xui?.PlayerInventory?.GetBackpackItemStacks();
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

    private static XUiController GetRoot(XUiController controller)
    {
        while (controller.Parent is not null)
        {
            controller = controller.Parent;
        }

        return controller;
    }

    private static bool IsInsideWindow(XUiController controller, string windowName)
    {
        while (controller is not null)
        {
            if (string.Equals(controller.ViewComponent?.ID, windowName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            controller = controller.Parent;
        }

        return false;
    }

    private static object? FindQuartzBackpack(XUiController root)
    {
        if (IsQuartzBackpack(root))
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            var found = FindQuartzBackpack(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void UpdateSmxPageButtonStates(XUi? xui, ItemStack[]? backendItems = null, int visibleSlots = 0)
    {
        var backpackWindow = xui?.GetChildByType<XUiC_BackpackWindow>();
        if (backpackWindow is null)
        {
            return;
        }

        UpdateSmxPageButtonStates(GetRoot(backpackWindow), backendItems, visibleSlots);
    }

    private static void UpdateSmxPageButtonStates(XUiController controller, ItemStack[]? backendItems, int visibleSlots)
    {
        if (controller is XUiC_SimpleButton button)
        {
            var id = button.ViewComponent?.ID ?? string.Empty;
            if (id.StartsWith("paddyPage", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.Substring("paddyPage".Length), out var page))
            {
                button.Text = BuildPageButtonText(page, backendItems, visibleSlots);
                button.Button.Selected = page == currentPage + 1;
                button.Button.SetDirty();
            }
        }

        foreach (var child in controller.Children)
        {
            UpdateSmxPageButtonStates(child, backendItems, visibleSlots);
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

    private static int GetConfiguredPageCount()
    {
        return Math.Max(1, AdaptiveBackpackRuntime.Settings?.Paging.FixedPages ?? 4);
    }
}
