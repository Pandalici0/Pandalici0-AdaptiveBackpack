using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class DeathBackpackBagStoragePagingPatches
{
    private const int VisibleColumns = 9;
    private const int VisibleRows = 5;
    private const int VisibleSlots = VisibleColumns * VisibleRows;

    private static readonly Dictionary<Bag, DeathBagState> StateByBag = new();
    private static readonly Dictionary<XUiC_BagContainer, DeathBagState> StateByContainer = new();
    private static readonly Dictionary<int, int> PageByEntityId = new();

    private static FieldInfo? itemControllersField;
    private static FieldInfo? itemsField;
    private static FieldInfo? gridField;
    private static FieldInfo? onBagModifiedField;
    private static bool directShortcutHeld;

    private static FieldInfo? ItemControllersField => itemControllersField ??= AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");
    private static FieldInfo? ItemsField => itemsField ??= AccessTools.Field(typeof(XUiC_ItemStackGrid), "items");
    private static FieldInfo? GridField => gridField ??= AccessTools.Field(typeof(XUiC_BagContainer), "grid");
    private static FieldInfo? OnBagModifiedField => onBagModifiedField ??= AccessTools.Field(typeof(XUiC_BagContainer), "onBagModified");

    private sealed class DeathBagState
    {
        public DeathBagState(XUi xui, EntityBackpack entity, Bag bag, LootContainer? lootContainer, string containerName)
        {
            Xui = xui;
            Entity = entity;
            Bag = bag;
            LootContainer = lootContainer;
            ContainerName = containerName;
        }

        public XUi Xui { get; }

        public EntityBackpack Entity { get; }

        public Bag Bag { get; }

        public LootContainer? LootContainer { get; }

        public string ContainerName { get; }
    }

    [HarmonyPatch(typeof(XUiC_BagStorageWindowGroup), "Open")]
    [HarmonyPrefix]
    private static void XUiC_BagStorageWindowGroup_Open_Prefix(
        XUi _xui,
        Entity _entity,
        Bag _bag,
        LootContainer _lootContainer,
        string _containerName)
    {
        try
        {
            if (_xui is null || _entity is not EntityBackpack backpack || _bag is null)
            {
                return;
            }

            if (_lootContainer is not null)
            {
                _lootContainer.size = new Vector2i(VisibleColumns, VisibleRows);
            }

            StateByBag[_bag] = new DeathBagState(_xui, backpack, _bag, _lootContainer, _containerName ?? string.Empty);
            Debug.Log((object)$"[PaddyAdaptiveBackpack] Death Backpack bagStorage open detected: entity={backpack.entityId}, slots={_bag.GetSlots()?.Length ?? -1}, visibleSlots={VisibleSlots}.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death Backpack bagStorage detection failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "SetBag")]
    [HarmonyPostfix]
    private static void XUiC_BagContainer_SetBag_Postfix(XUiC_BagContainer __instance, Bag _bag)
    {
        try
        {
            if (__instance is null)
            {
                return;
            }

            if (_bag is null || !StateByBag.TryGetValue(_bag, out var state))
            {
                StateByContainer.Remove(__instance);
                UpdatePageButtonStates(__instance, null);
                return;
            }

            StateByContainer[__instance] = state;
            ConfigureVisibleGrid(__instance);
            RebindVisiblePage(__instance, state);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack SetBag paging failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_BagContainer_OnOpen_Postfix(XUiC_BagContainer __instance)
    {
        try
        {
            if (TryGetState(__instance, out var state))
            {
                ConfigureVisibleGrid(__instance);
                RebindVisiblePage(__instance, state);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack OnOpen paging failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "OnClose")]
    [HarmonyPostfix]
    private static void XUiC_BagContainer_OnClose_Postfix(XUiC_BagContainer __instance)
    {
        if (__instance is null)
        {
            return;
        }

        if (StateByContainer.TryGetValue(__instance, out var state))
        {
            StateByContainer.Remove(__instance);
        }

        UpdatePageButtonStates(__instance, null);
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "OnBagItemChangedInternal")]
    [HarmonyPrefix]
    private static bool XUiC_BagContainer_OnBagItemChangedInternal_Prefix(XUiC_BagContainer __instance)
    {
        try
        {
            if (!TryGetState(__instance, out var state))
            {
                return true;
            }

            RebindVisiblePage(__instance, state);
            InvokeOnBagModified(__instance, state);
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack bag refresh failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "HandleBagSlotChangedEvent")]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static bool XUiC_BagContainer_HandleBagSlotChangedEvent_Prefix(XUiC_BagContainer __instance, int _slotNumber, ItemStack _stack)
    {
        try
        {
            if (!TryGetState(__instance, out var state))
            {
                return true;
            }

            var slots = state.Bag.GetSlots();
            if (slots is null || _slotNumber < 0 || _slotNumber >= slots.Length)
            {
                return false;
            }

            state.Bag.SetSlot(_slotNumber, _stack, true);
            InvokeOnBagModified(__instance, state);
            RebindVisiblePage(__instance, state);
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack slot write failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "Update")]
    [HarmonyPostfix]
    private static void XUiC_BagContainer_Update_Postfix(XUiC_BagContainer __instance)
    {
        try
        {
            if (!TryGetState(__instance, out var state))
            {
                return;
            }

            var requestedPage = ReadDirectPageShortcut();
            if (requestedPage < 0)
            {
                return;
            }

            var oldPage = GetCurrentPage(state);
            SetCurrentPage(state, requestedPage);
            if (GetCurrentPage(state) != oldPage)
            {
                RebindVisiblePage(__instance, state);
            }
            else
            {
                ApplyVisibleWindow(__instance, state);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack direct paging failed: {exception}");
        }
    }

    private static int ReadDirectPageShortcut()
    {
        var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!alt)
        {
            directShortcutHeld = false;
            return -1;
        }

        var page = GetHeldNumberPage();
        if (page < 0)
        {
            directShortcutHeld = false;
            return -1;
        }

        if (directShortcutHeld)
        {
            return -1;
        }

        directShortcutHeld = true;
        return page;
    }

    private static int GetHeldNumberPage()
    {
        if (Input.GetKey(KeyCode.Alpha1) || Input.GetKey(KeyCode.Keypad1)) return 0;
        if (Input.GetKey(KeyCode.Alpha2) || Input.GetKey(KeyCode.Keypad2)) return 1;
        if (Input.GetKey(KeyCode.Alpha3) || Input.GetKey(KeyCode.Keypad3)) return 2;
        if (Input.GetKey(KeyCode.Alpha4) || Input.GetKey(KeyCode.Keypad4)) return 3;
        if (Input.GetKey(KeyCode.Alpha5) || Input.GetKey(KeyCode.Keypad5)) return 4;
        if (Input.GetKey(KeyCode.Alpha6) || Input.GetKey(KeyCode.Keypad6)) return 5;
        if (Input.GetKey(KeyCode.Alpha7) || Input.GetKey(KeyCode.Keypad7)) return 6;
        if (Input.GetKey(KeyCode.Alpha8) || Input.GetKey(KeyCode.Keypad8)) return 7;
        if (Input.GetKey(KeyCode.Alpha9) || Input.GetKey(KeyCode.Keypad9)) return 8;
        if (Input.GetKey(KeyCode.Alpha0) || Input.GetKey(KeyCode.Keypad0)) return 9;
        return -1;
    }

    [HarmonyPatch(typeof(XUiC_ItemStack), "Update")]
    [HarmonyPostfix]
    private static void XUiC_ItemStack_Update_Postfix(XUiC_ItemStack __instance)
    {
        try
        {
            var container = __instance?.GetParentByType<XUiC_BagContainer>();
            if (!TryGetState(container, out var state))
            {
                return;
            }

            ApplyItemStackVisibility(__instance!, state);
        }
        catch
        {
            // Avoid log spam from per-slot UI updates.
        }
    }

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls), "MoveAll")]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static bool XUiC_ContainerStandardControls_MoveAll_Prefix(XUiC_ContainerStandardControls __instance)
    {
        try
        {
            var container = ResolveBagContainer(__instance);
            if (!TryGetState(container, out var state))
            {
                return true;
            }

            MoveAllDeathBackpackToPlayer(container!, state);
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack TakeAll failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_SimpleButton), "Btn_OnPress")]
    [HarmonyPostfix]
    private static void XUiC_SimpleButton_Btn_OnPress_Postfix(XUiC_SimpleButton __instance)
    {
        try
        {
            if (__instance?.xui is null)
            {
                return;
            }

            var id = __instance.ViewComponent?.ID ?? string.Empty;
            if (!id.StartsWith("paddyDeathPage", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(id.Substring("paddyDeathPage".Length), out var page) ||
                page < 1)
            {
                return;
            }

            if (!IsInsideWindow(__instance, "windowBagStorage"))
            {
                return;
            }

            var container = __instance.GetParentByType<XUiC_BagContainer>() ??
                            __instance.xui.GetChildByType<XUiC_BagContainer>();
            if (!TryGetState(container, out var state))
            {
                return;
            }

            SetCurrentPage(state, page - 1);
            RebindVisiblePage(container!, state);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Death Backpack page button failed: {exception}");
        }
    }

    private static XUiC_BagContainer? ResolveBagContainer(XUiC_ContainerStandardControls? controls)
    {
        if (controls is null)
        {
            return null;
        }

        return controls.GetParentByType<XUiC_BagContainer>() ??
               controls.WindowGroup?.Controller?.GetChildByType<XUiC_BagContainer>() ??
               controls.xui?.GetChildByType<XUiC_BagContainer>();
    }

    private static bool TryGetState(XUiC_BagContainer? container, out DeathBagState state)
    {
        state = null!;
        if (container is null)
        {
            return false;
        }

        if (StateByContainer.TryGetValue(container, out state!))
        {
            return true;
        }

        var bag = container.Bag;
        if (bag is not null && StateByBag.TryGetValue(bag, out state!))
        {
            StateByContainer[container] = state;
            return true;
        }

        return false;
    }

    private static void ConfigureVisibleGrid(XUiC_BagContainer container)
    {
        if (GridField?.GetValue(container) is not XUiV_Grid grid)
        {
            return;
        }

        grid.Columns = VisibleColumns;
        grid.Rows = VisibleRows;
        grid.RepeatCount = VisibleSlots;
        grid.updateData();
    }

    private static bool RebindVisiblePage(XUiC_BagContainer container, DeathBagState state)
    {
        var backendItems = state.Bag.GetSlots();
        var controllers = GetItemControllers(container);
        if (backendItems is null || controllers is null || controllers.Length <= 0)
        {
            return false;
        }

        ConfigureVisibleGrid(container);
        var visibleSlots = Math.Min(VisibleSlots, controllers.Length);
        var currentPage = GetCurrentPage(state);
        var start = currentPage * visibleSlots;
        var infoWindow = container.xui?.GetChildByType<XUiC_ItemInfoWindow>();

        ItemsField?.SetValue(container, backendItems);

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            controller.SlotChangedEvent -= container.HandleBagSlotChangedEvent;
            controller.InfoWindow = infoWindow;
            controller.StackLocation = XUiC_ItemStack.StackLocationTypes.LootContainer;

            var absoluteIndex = start + index;
            var visible = index < visibleSlots && absoluteIndex < backendItems.Length;
            controller.SlotNumber = absoluteIndex;
            controller.AttributeLock = false;

            if (visible)
            {
                controller.ForceSetItemStack(backendItems[absoluteIndex] != null
                    ? backendItems[absoluteIndex].Clone()
                    : ItemStack.Empty.Clone());
                controller.ViewComponent.IsVisible = true;
                controller.SlotChangedEvent += container.HandleBagSlotChangedEvent;
            }
            else
            {
                controller.ItemStack = ItemStack.Empty.Clone();
                controller.ViewComponent.IsVisible = false;
            }

            controller.IsDirty = true;
            controller.ViewComponent?.SetDirty();
        }

        container.RefreshBindings();
        container.IsDirty = true;
        container.ViewComponent?.SetDirty();
        container.windowGroup?.Controller?.SetAllChildrenDirty();
        ApplyVisibleWindow(container, state);
        UpdatePageButtonStates(container, state);
        return true;
    }

    private static XUiC_ItemStack[]? GetItemControllers(XUiC_BagContainer container)
    {
        return ItemControllersField?.GetValue(container) as XUiC_ItemStack[];
    }

    private static void ApplyVisibleWindow(XUiC_BagContainer container, DeathBagState state)
    {
        var controllers = GetItemControllers(container);
        if (controllers is null)
        {
            return;
        }

        foreach (var controller in controllers)
        {
            if (controller is not null)
            {
                ApplyItemStackVisibility(controller, state);
            }
        }
    }

    private static void ApplyItemStackVisibility(XUiC_ItemStack controller, DeathBagState state)
    {
        var pageStart = GetCurrentPage(state) * VisibleSlots;
        var pageEnd = pageStart + VisibleSlots;
        var visible = controller.SlotNumber >= pageStart && controller.SlotNumber < pageEnd;

        if (controller.ViewComponent is null)
        {
            return;
        }

        controller.ViewComponent.IsVisible = visible;
        controller.ViewComponent.Enabled = visible;
        if (!visible)
        {
            controller.ViewComponent.Position = new Vector2i(99999, 99999);
            controller.ViewComponent.Size = new Vector2i(1, 1);
            controller.ViewComponent.UiTransform?.gameObject?.SetActive(false);
            controller.ItemStack = ItemStack.Empty.Clone();
        }
        else
        {
            controller.ViewComponent.UiTransform?.gameObject?.SetActive(true);
        }

        controller.IsDirty = true;
        controller.ViewComponent.SetDirty();
    }

    private static int GetCurrentPage(DeathBagState state)
    {
        if (!PageByEntityId.TryGetValue(state.Entity.entityId, out var page))
        {
            page = 0;
        }

        return Mathf.Clamp(page, 0, GetMaxPage(state));
    }

    private static void SetCurrentPage(DeathBagState state, int page)
    {
        PageByEntityId[state.Entity.entityId] = Mathf.Clamp(page, 0, GetMaxPage(state));
    }

    private static int GetMaxPage(DeathBagState state)
    {
        var slots = state.Bag.GetSlots();
        if (slots is null || slots.Length <= 0)
        {
            return 0;
        }

        return Math.Max(0, (slots.Length - 1) / VisibleSlots);
    }

    private static void MoveAllDeathBackpackToPlayer(XUiC_BagContainer container, DeathBagState state)
    {
        var sourceSlots = state.Bag.GetSlots();
        if (sourceSlots is null)
        {
            return;
        }

        var remaining = AdaptiveLootPagingPatches.MoveAllStacksToPlayer(state.Xui, CloneStacks(sourceSlots), state.Entity);
        state.Bag.SetSlots(remaining);
        state.Entity.OnBagModified();
        InvokeOnBagModified(container, state);

        var remainingCount = AdaptiveLootPagingPatches.CountNonEmpty(remaining);
        Debug.Log((object)$"[PaddyAdaptiveBackpack] Death Backpack TakeAll moved bagStorage entity={state.Entity.entityId}, remaining={remainingCount}.");
        if (remainingCount <= 0)
        {
            SetCurrentPage(state, 0);
            RebindVisiblePage(container, state);
            CloseBagStorageAfterEmptyTakeAll(state.Xui);
            return;
        }

        SetCurrentPage(state, GetFirstNonEmptyPage(remaining));
        RebindVisiblePage(container, state);
        Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death Backpack TakeAll left {remainingCount} stack(s) because the player inventory/equipment targets were full or blocked. Showing the first page with remaining items.");
    }

    private static int GetFirstNonEmptyPage(ItemStack[] stacks)
    {
        for (var index = 0; index < stacks.Length; index++)
        {
            var stack = stacks[index];
            if (stack is not null && !stack.IsEmpty())
            {
                return Math.Max(0, index / VisibleSlots);
            }
        }

        return 0;
    }

    private static ItemStack[] CloneStacks(ItemStack[] stacks)
    {
        var cloned = ItemStack.CreateArray(stacks.Length);
        for (var index = 0; index < stacks.Length; index++)
        {
            cloned[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
        }

        return cloned;
    }

    private static void InvokeOnBagModified(XUiC_BagContainer container, DeathBagState state)
    {
        try
        {
            if (OnBagModifiedField?.GetValue(container) is Action action)
            {
                action.Invoke();
                return;
            }

            state.Entity.OnBagModified();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death Backpack modified callback failed: {exception.Message}");
        }
    }

    private static void CloseBagStorageAfterEmptyTakeAll(XUi xui)
    {
        try
        {
            var windowManager = xui.playerUI?.windowManager;
            if (windowManager is null)
            {
                return;
            }

            windowManager.Close("bagStorage");
            windowManager.Close("backpack");
            Debug.Log((object)"[PaddyAdaptiveBackpack] Requested close for bagStorage after empty Death Backpack TakeAll.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Closing bagStorage after Death Backpack TakeAll failed: {exception.Message}");
        }
    }

    private static void UpdatePageButtonStates(XUiC_BagContainer container, DeathBagState? state)
    {
        var root = container.windowGroup?.Controller ?? GetRoot(container);
        var currentPage = state is null ? -1 : GetCurrentPage(state);
        var maxPage = state is null ? -1 : GetMaxPage(state);
        UpdatePageButtonStates(root, currentPage, maxPage);
    }

    private static void UpdatePageButtonStates(XUiController? controller, int currentPage, int maxPage)
    {
        if (controller is null)
        {
            return;
        }

        if (controller is XUiC_SimpleButton button)
        {
            var id = button.ViewComponent?.ID ?? string.Empty;
            if (id.StartsWith("paddyDeathPage", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.Substring("paddyDeathPage".Length), out var page))
            {
                var visible = page - 1 <= maxPage;
                if (button.ViewComponent is not null)
                {
                    button.ViewComponent.IsVisible = visible;
                }

                button.Button.Selected = visible && page == currentPage + 1;
                button.Button.SetDirty();
            }
        }

        foreach (var child in controller.Children)
        {
            UpdatePageButtonStates(child, currentPage, maxPage);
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
