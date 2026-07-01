using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class AdaptiveLootPagingPatches
{
    private const int DeathBackpackVisibleSlots = 45;

    private static readonly Dictionary<int, int> PageByEntityId = new();
    private static readonly Dictionary<int, int> PageByBackpackEntityId = new();
    private static readonly Dictionary<int, string> LastBackpackUiStateByEntityId = new();
    private static readonly Dictionary<int, DeathRecoverySnapshot> DeathRecoverySnapshotsByPlayerId = new();
    private static float nextPageInputTime;
    private static bool moveAllPagesRunning;
    private static ITileEntityLootable? lastOpenedLootable;
    private static string lastOpenedLootName = string.Empty;
    private static MethodInfo? moveAllMethod;
    private static FieldInfo? itemControllersField;
    private static FieldInfo? itemsField;
    private static FieldInfo? localTileEntityField;
    private static FieldInfo? worldEntityListField;
    private static FieldInfo? playerInventoryField;

    private static FieldInfo? ItemControllersField => itemControllersField ??= AccessTools.Field(typeof(XUiC_ItemStackGrid), "itemControllers");
    private static FieldInfo? ItemsField => itemsField ??= AccessTools.Field(typeof(XUiC_ItemStackGrid), "items");
    private static FieldInfo? LocalTileEntityField => localTileEntityField ??= AccessTools.Field(typeof(XUiC_LootContainer), "localTileEntity");
    private static MethodInfo? MoveAllMethod => moveAllMethod ??= AccessTools.Method(typeof(XUiC_ContainerStandardControls), "MoveAll");
    private static FieldInfo? PlayerInventoryField => playerInventoryField ??= AccessTools.Field(typeof(EntityPlayerLocal), "inventory");

    private enum RecoveryTargetKind
    {
        Backpack,
        Toolbelt,
        Equipment
    }

    private sealed class RecoveryTarget
    {
        public RecoveryTarget(RecoveryTargetKind kind, int slot, int count)
        {
            Kind = kind;
            Slot = slot;
            Count = count;
        }

        public RecoveryTargetKind Kind { get; }

        public int Slot { get; }

        public int Count { get; }
    }

    private sealed class DeathRecoverySnapshot
    {
        private readonly Dictionary<string, Queue<RecoveryTarget>> targetsByItem = new();

        public void Add(ItemStack stack, RecoveryTargetKind kind, int slot)
        {
            if (stack is null || stack.IsEmpty())
            {
                return;
            }

            Add(ItemKey(stack.itemValue), new RecoveryTarget(kind, slot, stack.count));
        }

        public void Add(ItemValue itemValue, RecoveryTargetKind kind, int slot)
        {
            if (itemValue is null || itemValue.type <= 0)
            {
                return;
            }

            Add(ItemKey(itemValue), new RecoveryTarget(kind, slot, 1));
        }

        public bool TryTake(ItemStack stack, out RecoveryTarget target)
        {
            target = null!;
            if (stack is null || stack.IsEmpty())
            {
                return false;
            }

            var key = ItemKey(stack.itemValue);
            if (!targetsByItem.TryGetValue(key, out var targets))
            {
                return false;
            }

            while (targets.Count > 0)
            {
                target = targets.Dequeue();
                return true;
            }

            targetsByItem.Remove(key);
            return false;
        }

        private void Add(string key, RecoveryTarget target)
        {
            if (!targetsByItem.TryGetValue(key, out var targets))
            {
                targets = new Queue<RecoveryTarget>();
                targetsByItem[key] = targets;
            }

            targets.Enqueue(target);
        }
    }

    internal static void CaptureDeathRecoverySnapshot(EntityPlayerLocal? player)
    {
        try
        {
            if (player is null)
            {
                return;
            }

            var snapshot = new DeathRecoverySnapshot();

            var equipmentItems = player.equipment?.GetItems();
            if (equipmentItems is not null)
            {
                for (var slot = 0; slot < equipmentItems.Length; slot++)
                {
                    snapshot.Add(equipmentItems[slot], RecoveryTargetKind.Equipment, slot);
                }
            }

            if (PlayerInventoryField?.GetValue(player) is Inventory inventory)
            {
                AddSnapshotStacks(snapshot, inventory.GetSlots(), RecoveryTargetKind.Toolbelt);
            }

            AddSnapshotStacks(snapshot, player.bag?.GetSlots(), RecoveryTargetKind.Backpack);

            DeathRecoverySnapshotsByPlayerId[player.entityId] = snapshot;
            Debug.Log((object)$"[PaddyAdaptiveBackpack] Captured death recovery snapshot for player={player.entityId}.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death recovery snapshot failed: {exception.Message}");
        }
    }

    private static void AddSnapshotStacks(DeathRecoverySnapshot snapshot, ItemStack[]? stacks, RecoveryTargetKind kind)
    {
        if (stacks is null)
        {
            return;
        }

        for (var slot = 0; slot < stacks.Length; slot++)
        {
            snapshot.Add(stacks[slot], kind, slot);
        }
    }

    private static string ItemKey(ItemValue itemValue)
    {
        return $"{itemValue.type}:{itemValue.GetHashCode()}";
    }

    private static XUiC_ItemStack[]? GetItemControllers(XUiC_LootContainer container)
    {
        return ItemControllersField?.GetValue(container) as XUiC_ItemStack[];
    }

    private static void SetUiItems(XUiC_LootContainer container, ItemStack[] items)
    {
        ItemsField?.SetValue(container, items);
    }

    private static ITileEntityLootable? GetLocalTileEntity(XUiC_LootContainer container)
    {
        return LocalTileEntityField?.GetValue(container) as ITileEntityLootable;
    }

    private static int GetVisibleSlots(XUiC_LootContainer container)
    {
        return GetVisibleSlots(GetLocalTileEntity(container), container);
    }

    private static int GetVisibleSlots(ITileEntityLootable? lootable, XUiC_LootContainer container)
    {
        var controllers = GetItemControllers(container);
        var controllerSlots = Math.Max(1, controllers?.Length ?? 0);
        if (IsDeathBackpackLootable(lootable))
        {
            return Math.Min(controllerSlots, DeathBackpackVisibleSlots);
        }

        return controllerSlots;
    }

    private static int GetEntityId(ITileEntityLootable? lootable)
    {
        if (lootable is null)
        {
            return -1;
        }

        try
        {
            var type = lootable.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var property = type.GetProperty("EntityId", flags);
            if (property?.GetValue(lootable) is int propertyValue)
            {
                return propertyValue;
            }

            var field = type.GetField("EntityId", flags) ?? type.GetField("entityId", flags);
            if (field?.GetValue(lootable) is int fieldValue)
            {
                return fieldValue;
            }

            return RuntimeHelpers.GetHashCode(lootable);
        }
        catch
        {
            return -1;
        }
    }

    private static int GetMaxPage(ITileEntityLootable? lootable, int visibleSlots)
    {
        if (lootable?.items is null || lootable.items.Length <= 0)
        {
            return 0;
        }

        return Math.Max(0, (lootable.items.Length - 1) / Math.Max(1, visibleSlots));
    }

    private static int GetMaxPage(EntityBackpack? backpack, int visibleSlots)
    {
        var slots = backpack?.bag?.GetSlots();
        if (slots is null || slots.Length <= 0)
        {
            return 0;
        }

        return Math.Max(0, (slots.Length - 1) / Math.Max(1, visibleSlots));
    }

    private static int GetCurrentPage(ITileEntityLootable lootable, int visibleSlots)
    {
        var id = GetEntityId(lootable);
        if (id < 0 || !PageByEntityId.TryGetValue(id, out var page))
        {
            page = 0;
        }

        return Mathf.Clamp(page, 0, GetMaxPage(lootable, visibleSlots));
    }

    private static void SetCurrentPage(ITileEntityLootable lootable, int page, int visibleSlots)
    {
        var id = GetEntityId(lootable);
        if (id < 0)
        {
            return;
        }

        PageByEntityId[id] = Mathf.Clamp(page, 0, GetMaxPage(lootable, visibleSlots));
    }

    private static int GetCurrentPage(EntityBackpack backpack, int visibleSlots)
    {
        if (!PageByBackpackEntityId.TryGetValue(backpack.entityId, out var page))
        {
            page = 0;
        }

        return Mathf.Clamp(page, 0, GetMaxPage(backpack, visibleSlots));
    }

    private static void SetCurrentPage(EntityBackpack backpack, int page, int visibleSlots)
    {
        PageByBackpackEntityId[backpack.entityId] = Mathf.Clamp(page, 0, GetMaxPage(backpack, visibleSlots));
    }

    private static bool IsPagedContainer(ITileEntityLootable? lootable, XUiC_LootContainer container)
    {
        if (lootable?.items is null)
        {
            return false;
        }

        if (!IsDeathBackpackLootable(lootable))
        {
            return false;
        }

        var controllers = GetItemControllers(container);
        if (controllers is null || controllers.Length <= 0)
        {
            return false;
        }

        return lootable.items.Length > GetVisibleSlots(lootable, container);
    }

    private static bool IsDeathBackpackLootable(ITileEntityLootable? lootable)
    {
        try
        {
            if (string.Equals(lootable?.lootListName, "playerBackpack", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var typeName = lootable?.GetType().Name ?? string.Empty;
            if (typeName.IndexOf("Backpack", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (lastOpenedLootable is not null && ReferenceEquals(lastOpenedLootable, lootable) && IsDeathBackpackName(lastOpenedLootName))
            {
                return true;
            }

            var entityId = GetEntityId(lootable);
            if (entityId < 0 || GameManager.Instance?.World is null)
            {
                return false;
            }

            return GameManager.Instance.World.GetEntity(entityId) is EntityBackpack;
        }
        catch
        {
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_LootWindowGroup), "OpenLooting")]
    [HarmonyPrefix]
    private static void XUiC_LootWindowGroup_OpenLooting_Prefix(object[] __args)
    {
        LogLootable("OpenLooting", ReadLootName(__args), ReadLootable(__args));
    }

    [HarmonyPatch(typeof(XUiC_LootWindowGroup), "openContainer")]
    [HarmonyPrefix]
    private static void XUiC_LootWindowGroup_OpenContainer_Prefix(object[] __args)
    {
        LogLootable("openContainer", ReadLootName(__args), ReadLootable(__args));
    }

    private static string ReadLootName(object[] args)
    {
        return args.Length > 0 ? args[0] as string ?? string.Empty : string.Empty;
    }

    private static ITileEntityLootable? ReadLootable(object[] args)
    {
        return args.Length > 1 ? args[1] as ITileEntityLootable : null;
    }

    private static void LogLootable(string source, string lootName, ITileEntityLootable? lootable)
    {
        try
        {
            lastOpenedLootable = lootable;
            lastOpenedLootName = lootName ?? string.Empty;

            var entityId = GetEntityId(lootable);
            var entity = entityId >= 0 && GameManager.Instance?.World is not null
                ? GameManager.Instance.World.GetEntity(entityId)
                : null;
            Debug.Log((object)$"[PaddyAdaptiveBackpack] Loot {source}: name={lootName}, lootList={lootable?.lootListName ?? "<null>"}, lootableType={lootable?.GetType().Name ?? "<null>"}, entityId={entityId}, entityType={entity?.GetType().Name ?? "<none>"}, death={IsDeathBackpackLootable(lootable)}, backendSlots={lootable?.items?.Length ?? -1}, visibleSlots={DeathBackpackVisibleSlots}.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot {source} diagnostics failed: {exception.Message}");
        }
    }

    private static bool IsDeathBackpackName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value!.IndexOf("backpack", StringComparison.OrdinalIgnoreCase) >= 0 ||
               value.IndexOf("rucksack", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void RebindVisiblePage(XUiC_LootContainer container)
    {
        var lootable = GetLocalTileEntity(container);
        if (lootable?.items is null)
        {
            return;
        }

        var controllers = GetItemControllers(container);
        if (controllers is null || controllers.Length <= 0)
        {
            return;
        }

        var visibleSlots = GetVisibleSlots(lootable, container);
        var currentPage = GetCurrentPage(lootable, visibleSlots);
        var start = currentPage * visibleSlots;
        var backendItems = lootable.items;
        var infoWindow = container.xui.GetChildByType<XUiC_ItemInfoWindow>();

        SetUiItems(container, backendItems);

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            controller.SlotChangedEvent -= container.HandleLootSlotChangedEvent;
            controller.InfoWindow = infoWindow;
            controller.StackLocation = XUiC_ItemStack.StackLocationTypes.LootContainer;

            var absoluteIndex = start + index;
            var visible = index < visibleSlots && absoluteIndex < backendItems.Length;

            controller.SlotNumber = absoluteIndex;
            if (visible)
            {
                controller.ForceSetItemStack(backendItems[absoluteIndex].Clone());
                controller.ViewComponent.IsVisible = true;
                controller.SlotChangedEvent += container.HandleLootSlotChangedEvent;
            }
            else
            {
                controller.ItemStack = ItemStack.Empty.Clone();
                controller.ViewComponent.IsVisible = false;
            }
        }

        container.windowGroup.Controller.SetAllChildrenDirty();
        container.IsDirty = true;

    }

    private static bool RebindEntityBackpackPage(XUiC_LootContainer container, EntityBackpack backpack)
    {
        var backendItems = backpack.bag?.GetSlots();
        var controllers = GetItemControllers(container);
        if (backendItems is null || controllers is null || controllers.Length <= 0)
        {
            return false;
        }

        var visibleSlots = Math.Min(controllers.Length, DeathBackpackVisibleSlots);
        var currentPage = GetCurrentPage(backpack, visibleSlots);
        var start = currentPage * visibleSlots;
        var infoWindow = container.xui.GetChildByType<XUiC_ItemInfoWindow>();

        SetUiItems(container, backendItems);

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            controller.SlotChangedEvent -= container.HandleLootSlotChangedEvent;
            controller.InfoWindow = infoWindow;
            controller.StackLocation = XUiC_ItemStack.StackLocationTypes.LootContainer;

            var absoluteIndex = start + index;
            var visible = index < visibleSlots && absoluteIndex < backendItems.Length;
            controller.SlotNumber = absoluteIndex;

            if (visible)
            {
                controller.ForceSetItemStack(backendItems[absoluteIndex].Clone());
                controller.ViewComponent.IsVisible = true;
                controller.SlotChangedEvent += container.HandleLootSlotChangedEvent;
            }
            else
            {
                controller.ItemStack = ItemStack.Empty.Clone();
                controller.ViewComponent.IsVisible = false;
            }
        }

        container.windowGroup.Controller.SetAllChildrenDirty();
        container.IsDirty = true;
        UpdateEntityBackpackLootPageButtonStates(container.xui, backpack, visibleSlots);
        LogEntityBackpackUiState(backpack, currentPage, visibleSlots, backendItems.Length, controllers.Length);
        return true;
    }

    private static void LogEntityBackpackUiState(EntityBackpack backpack, int currentPage, int visibleSlots, int backendSlots, int controllerSlots)
    {
        var state = $"{currentPage}:{visibleSlots}:{backendSlots}:{controllerSlots}";
        if (LastBackpackUiStateByEntityId.TryGetValue(backpack.entityId, out var previous) &&
            string.Equals(previous, state, StringComparison.Ordinal))
        {
            return;
        }

        LastBackpackUiStateByEntityId[backpack.entityId] = state;
        Debug.Log((object)$"[PaddyAdaptiveBackpack] Death backpack UI page {currentPage + 1}/{GetMaxPage(backpack, visibleSlots) + 1}, visibleSlots={visibleSlots}, backendSlots={backendSlots}, uiControllers={controllerSlots}.");
    }

    private static XUiC_LootContainer? TryFindOpenLootContainer(XUi xui)
    {
        var lootWindow = xui.GetChildByType<XUiC_LootContainer>();
        if (lootWindow is not null && lootWindow.IsOpen)
        {
            return lootWindow;
        }

        var lootWindows = xui.GetChildrenByType<XUiC_LootContainer>();
        foreach (var candidate in lootWindows)
        {
            if (candidate is not null && candidate.IsOpen)
            {
                return candidate;
            }
        }

        return lootWindow ?? lootWindows.Find(candidate => candidate is not null);
    }

    private static XUiC_LootContainer? TryFindOpenLootContainer(XUiC_ContainerStandardControls controls)
    {
        try
        {
            var parentLoot = controls.GetParentByType<XUiC_LootContainer>();
            if (parentLoot is not null && parentLoot.IsOpen)
            {
                return parentLoot;
            }

            var groupLoot = controls.WindowGroup?.Controller?.GetChildByType<XUiC_LootContainer>();
            if (groupLoot is not null && groupLoot.IsOpen)
            {
                return groupLoot;
            }

            var groupLoots = controls.WindowGroup?.Controller?.GetChildrenByType<XUiC_LootContainer>(new List<XUiC_LootContainer>());
            if (groupLoots is not null)
            {
                foreach (var candidate in groupLoots)
                {
                    if (candidate is not null && candidate.IsOpen)
                    {
                        return candidate;
                    }
                }

                foreach (var candidate in groupLoots)
                {
                    if (candidate is not null)
                    {
                        return candidate;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot window parent search failed: {exception.Message}");
        }

        return controls.xui is null ? null : TryFindOpenLootContainer(controls.xui);
    }

    private static ITileEntityLootable? GetActiveLootable(XUi? xui, XUiC_LootContainer? lootWindow)
    {
        var lootable = lootWindow is null ? null : GetLocalTileEntity(lootWindow);
        if (lootable is not null)
        {
            return lootable;
        }

        lootable = xui?.LootContainer;
        if (lootable is not null && lootWindow is not null)
        {
            LocalTileEntityField?.SetValue(lootWindow, lootable);
        }

        return lootable;
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_LootContainer_OnOpen_Postfix(XUiC_LootContainer __instance)
    {
        try
        {
            var lootable = GetLocalTileEntity(__instance);
            LogLootContainerOpen(__instance, lootable);
            if (lootable is null)
            {
                var entityBackpack = TryFindNearestEntityBackpack(__instance.xui);
                if (entityBackpack is not null && RebindEntityBackpackPage(__instance, entityBackpack))
                {
                    return;
                }
            }

            if (!IsPagedContainer(lootable, __instance))
            {
                UpdateSmxLootPageButtonStates(__instance.xui, lootable, GetVisibleSlots(__instance));
                return;
            }

            SetCurrentPage(lootable!, 0, GetVisibleSlots(__instance));
            RebindVisiblePage(__instance);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot OnOpen paging failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "SetStacks")]
    [HarmonyPostfix]
    private static void XUiC_LootContainer_SetStacks_Postfix(XUiC_LootContainer __instance)
    {
        try
        {
            if (__instance?.xui is null || GetLocalTileEntity(__instance) is not null)
            {
                return;
            }

            var entityBackpack = TryFindNearestEntityBackpack(__instance.xui);
            if (entityBackpack is not null)
            {
                RebindEntityBackpackPage(__instance, entityBackpack);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death backpack SetStacks paging failed: {exception.Message}");
        }
    }

    private static void LogLootContainerOpen(XUiC_LootContainer container, ITileEntityLootable? lootable)
    {
        try
        {
            var entityId = GetEntityId(lootable);
            var entity = entityId >= 0 && GameManager.Instance?.World is not null
                ? GameManager.Instance.World.GetEntity(entityId)
                : null;
            var controllers = GetItemControllers(container);
            var backendSlots = lootable?.items?.Length ?? -1;
            var controllerSlots = controllers?.Length ?? -1;
            var isDeathBackpack = entity is EntityBackpack;

            if (isDeathBackpack || string.Equals(lootable?.lootListName, "playerBackpack", StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log((object)$"[PaddyAdaptiveBackpack] Loot open: lootList={lootable?.lootListName ?? "<null>"}, entityId={entityId}, entityType={entity?.GetType().Name ?? "<none>"}, deathBackpack={isDeathBackpack}, backendSlots={backendSlots}, uiControllers={controllerSlots}, visibleSlots={GetVisibleSlots(lootable, container)}.");
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot open diagnostics failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "OnClose")]
    [HarmonyPostfix]
    private static void XUiC_LootContainer_OnClose_Postfix(XUiC_LootContainer __instance)
    {
        var id = GetEntityId(GetLocalTileEntity(__instance));
        if (id >= 0)
        {
            PageByEntityId.Remove(id);
        }

        var entityBackpack = __instance?.xui is null ? null : TryFindNearestEntityBackpack(__instance.xui);
        if (entityBackpack is not null)
        {
            PageByBackpackEntityId.Remove(entityBackpack.entityId);
            LastBackpackUiStateByEntityId.Remove(entityBackpack.entityId);
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "SetSlots")]
    [HarmonyPrefix]
    private static bool XUiC_LootContainer_SetSlots_Prefix(XUiC_LootContainer __instance, ITileEntityLootable _lootContainer, ItemStack[] _stackList)
    {
        try
        {
            if (_stackList is null || !IsPagedContainer(_lootContainer, __instance))
            {
                return true;
            }

            LocalTileEntityField?.SetValue(__instance, _lootContainer);
            SetUiItems(__instance, _lootContainer.items);

            var entityId = GetEntityId(_lootContainer);
            if (!PageByEntityId.ContainsKey(entityId))
            {
                PageByEntityId[entityId] = 0;
            }

            RebindVisiblePage(__instance);
            UpdateSmxLootPageButtonStates(__instance.xui, _lootContainer, GetVisibleSlots(_lootContainer, __instance));
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot SetSlots paging failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "OnTileEntityChanged")]
    [HarmonyPrefix]
    private static bool XUiC_LootContainer_OnTileEntityChanged_Prefix(XUiC_LootContainer __instance, ITileEntity _te)
    {
        try
        {
            if (!IsPagedContainer(GetLocalTileEntity(__instance), __instance))
            {
                return true;
            }

            RebindVisiblePage(__instance);
            UpdateSmxLootPageButtonStates(__instance.xui, GetLocalTileEntity(__instance), GetVisibleSlots(__instance));
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot OnTileEntityChanged paging failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "HandleLootSlotChangedEvent")]
    [HarmonyPostfix]
    private static void XUiC_LootContainer_HandleLootSlotChangedEvent_Postfix(XUiC_LootContainer __instance)
    {
        try
        {
            if (__instance?.xui is null || GetLocalTileEntity(__instance) is not null)
            {
                return;
            }

            var entityBackpack = TryFindNearestEntityBackpack(__instance.xui);
            if (entityBackpack?.bag is null)
            {
                return;
            }

            if (ItemsField?.GetValue(__instance) is not ItemStack[] updatedItems)
            {
                return;
            }

            entityBackpack.bag.SetSlots(CloneStacks(updatedItems) ?? updatedItems);
            entityBackpack.OnBagModified();
            RebindEntityBackpackPage(__instance, entityBackpack);
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death backpack slot change sync failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_ContainerStandardControls), "MoveAll")]
    [HarmonyPrefix]
    private static bool XUiC_ContainerStandardControls_MoveAll_Prefix(XUiC_ContainerStandardControls __instance)
    {
        try
        {
            if (moveAllPagesRunning || __instance?.xui is null)
            {
                return true;
            }

            var lootWindow = TryFindOpenLootContainer(__instance);
            var lootable = GetActiveLootable(__instance.xui, lootWindow);
            var deathLootable = IsDeathBackpackLootable(lootable)
                ? lootable
                : IsDeathBackpackLootable(lastOpenedLootable)
                    ? lastOpenedLootable
                    : null;

            if (deathLootable?.items is not null)
            {
                MoveAllDeathBackpackToPlayer(__instance.xui, lootWindow, deathLootable);
                return false;
            }

            var entityBackpack = lootWindow is null ? null : TryFindNearestEntityBackpack(__instance.xui);
            if (entityBackpack?.bag is not null)
            {
                MoveAllEntityBackpackToPlayer(__instance.xui, lootWindow, entityBackpack);
                return false;
            }

            if (lootWindow is null)
            {
                return true;
            }

            if (!IsPagedContainer(lootable, lootWindow) || MoveAllMethod is null)
            {
                return true;
            }

            var visibleSlots = GetVisibleSlots(lootWindow);
            var maxPage = GetMaxPage(lootable, visibleSlots);
            moveAllPagesRunning = true;

            try
            {
                for (var page = 0; page <= maxPage; page++)
                {
                    SetCurrentPage(lootable!, page, visibleSlots);
                    RebindVisiblePage(lootWindow);
                    MoveAllMethod.Invoke(__instance, null);
                }
            }
            finally
            {
                moveAllPagesRunning = false;
            }

            SetCurrentPage(lootable!, 0, visibleSlots);
            RebindVisiblePage(lootWindow);
            UpdateSmxLootPageButtonStates(__instance.xui, lootable, visibleSlots);
            return false;
        }
        catch (Exception exception)
        {
            moveAllPagesRunning = false;
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] MoveAll across pages failed: {exception}");
            return true;
        }
    }

    private static EntityBackpack? TryFindNearestEntityBackpack(XUi xui)
    {
        try
        {
            var world = GameManager.Instance?.World;
            var player = xui.playerUI?.entityPlayer ?? world?.GetPrimaryPlayer();
            if (world is null || player is null)
            {
                return null;
            }

            worldEntityListField ??= AccessTools.Field(world.Entities.GetType(), "list");
            if (worldEntityListField?.GetValue(world.Entities) is not List<Entity> entities)
            {
                return null;
            }

            var playerPosition = player.GetPosition();
            EntityBackpack? closest = null;
            var closestDistanceSq = 25f;

            foreach (var entity in entities)
            {
                if (entity is not EntityBackpack backpack || backpack.bag is null)
                {
                    continue;
                }

                var slots = backpack.bag.GetSlots();
                if (slots is null || !ContainsAnyItem(slots))
                {
                    continue;
                }

                var distanceSq = (backpack.GetPosition() - playerPosition).sqrMagnitude;
                if (distanceSq >= closestDistanceSq)
                {
                    continue;
                }

                closest = backpack;
                closestDistanceSq = distanceSq;
            }

            return closest;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death backpack fallback search failed: {exception.Message}");
            return null;
        }
    }

    private static bool ContainsAnyItem(ItemStack[] stacks)
    {
        foreach (var stack in stacks)
        {
            if (stack is not null && !stack.IsEmpty())
            {
                return true;
            }
        }

        return false;
    }

    private static void MoveAllEntityBackpackToPlayer(XUi xui, XUiC_LootContainer? lootWindow, EntityBackpack backpackEntity)
    {
        var sourceSlots = backpackEntity.bag?.GetSlots();
        if (sourceSlots is null)
        {
            return;
        }

        var source = CloneStacks(sourceSlots);
        if (source is null)
        {
            return;
        }

        var remaining = MoveAllStacksToPlayer(xui, source, backpackEntity);
        backpackEntity.bag!.SetSlots(remaining);
        backpackEntity.OnBagModified();

        if (lootWindow is not null)
        {
            SetUiItems(lootWindow, remaining);
            RebindVisiblePage(lootWindow);
        }

        var remainingCount = CountNonEmpty(remaining);
        Debug.Log((object)$"[PaddyAdaptiveBackpack] Death backpack fallback TakeAll moved items from entity={backpackEntity.entityId}, remaining={remainingCount}.");
        if (remainingCount <= 0)
        {
            CloseLootWindowAfterEmptyTakeAll(xui, lootWindow);
        }
    }

    private static void MoveAllDeathBackpackToPlayer(XUi xui, XUiC_LootContainer? lootWindow, ITileEntityLootable lootable)
    {
        if (xui.PlayerInventory is null || lootable.items is null)
        {
            return;
        }

        var backpack = xui.PlayerInventory.GetBackpackItemStacks();
        var toolbelt = xui.PlayerInventory.GetToolbeltItemStacks();
        if ((backpack is null || backpack.Length <= 0) && (toolbelt is null || toolbelt.Length <= 0))
        {
            return;
        }

        var updatedBackpack = CloneStacks(backpack);
        var updatedToolbelt = CloneStacks(toolbelt);
        var changed = false;

        for (var index = 0; index < lootable.items.Length; index++)
        {
            var source = lootable.items[index];
            if (source is null || source.IsEmpty())
            {
                continue;
            }

            var moving = source.Clone();
            if (updatedBackpack is not null)
            {
                TryAddItemToArray(updatedBackpack, updatedBackpack.Length, moving);
            }

            if (updatedToolbelt is not null)
            {
                TryAddItemToArray(updatedToolbelt, updatedToolbelt.Length, moving);
            }

            if (moving.count == source.count)
            {
                continue;
            }

            changed = true;
            lootable.items[index] = moving.count > 0 ? moving.Clone() : ItemStack.Empty.Clone();
        }

        if (!changed)
        {
            if (lootWindow is not null)
            {
                RebindVisiblePage(lootWindow);
            }
            return;
        }

        if (updatedBackpack is not null)
        {
            xui.PlayerInventory.SetBackpackItemStacks(updatedBackpack);
        }

        if (updatedToolbelt is not null)
        {
            xui.PlayerInventory.SetToolbeltItemStacks(updatedToolbelt);
        }

        MarkLootableModified(lootable);
        if (lootWindow is not null)
        {
            SetCurrentPage(lootable, 0, GetVisibleSlots(lootable, lootWindow));
            RebindVisiblePage(lootWindow);
            UpdateSmxLootPageButtonStates(xui, lootable, GetVisibleSlots(lootable, lootWindow));
        }

        if (CountNonEmpty(lootable.items) <= 0)
        {
            CloseLootWindowAfterEmptyTakeAll(xui, lootWindow);
        }
    }

    private static void CloseLootWindowAfterEmptyTakeAll(XUi xui, XUiC_LootContainer? lootWindow)
    {
        try
        {
            var windowManager = xui.playerUI?.windowManager;
            if (windowManager is null)
            {
                return;
            }

            var groupId = lootWindow?.windowGroup?.Id;
            if (!string.IsNullOrWhiteSpace(groupId))
            {
                windowManager.Close(groupId);
                Debug.Log((object)$"[PaddyAdaptiveBackpack] Requested close for loot window group '{groupId}' after empty Death Backpack TakeAll.");
            }

            windowManager.Close("looting");
            Debug.Log((object)"[PaddyAdaptiveBackpack] Requested close for loot window 'looting' after empty Death Backpack TakeAll.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Closing loot window after Death Backpack TakeAll failed: {exception.Message}");
        }
    }

    internal static ItemStack[] MoveAllStacksToPlayer(XUi xui, ItemStack[] sourceSlots, EntityBackpack? sourceBackpack)
    {
        var player = xui.playerUI?.entityPlayer;
        var playerBag = player?.bag;
        if (xui.PlayerInventory is null && playerBag is null)
        {
            return sourceSlots;
        }

        var backpack = playerBag?.GetSlots() ?? xui.PlayerInventory?.GetBackpackItemStacks();
        var inventory = player is null ? null : PlayerInventoryField?.GetValue(player) as Inventory;
        var toolbelt = inventory?.GetSlots() ?? xui.PlayerInventory?.GetToolbeltItemStacks();
        var equipment = player?.equipment;
        var equipmentItems = equipment?.GetItems();
        var snapshot = GetDeathRecoverySnapshot(player, sourceBackpack);
        var updatedBackpack = CloneStacks(backpack);
        var updatedToolbelt = CloneStacks(toolbelt);
        var updatedEquipment = CloneItemValues(equipmentItems);
        var remaining = CloneStacks(sourceSlots) ?? sourceSlots;
        var restored = 0;
        var equipped = 0;

        for (var index = 0; index < remaining.Length; index++)
        {
            var source = remaining[index];
            if (source is null || source.IsEmpty())
            {
                continue;
            }

            var moving = source.Clone();
            while (snapshot is not null && moving.count > 0 && snapshot.TryTake(moving, out var target))
            {
                if (TryRestoreToOriginalTarget(target, moving, updatedBackpack, updatedToolbelt, updatedEquipment))
                {
                    restored++;
                    if (target.Kind == RecoveryTargetKind.Equipment)
                    {
                        equipped++;
                    }
                }
            }

            if (updatedBackpack is not null)
            {
                TryAddItemToArray(updatedBackpack, updatedBackpack.Length, moving);
            }

            if (updatedToolbelt is not null)
            {
                TryAddItemToArray(updatedToolbelt, updatedToolbelt.Length, moving);
            }

            remaining[index] = moving.count > 0 ? moving.Clone() : ItemStack.Empty.Clone();
        }

        if (updatedBackpack is not null && playerBag is not null)
        {
            playerBag.SetSlots(updatedBackpack);
        }
        else if (updatedBackpack is not null && xui.PlayerInventory is not null)
        {
            xui.PlayerInventory.SetBackpackItemStacks(updatedBackpack);
        }

        if (updatedToolbelt is not null && inventory is not null)
        {
            inventory.SetSlots(updatedToolbelt, true);
        }
        else if (updatedToolbelt is not null && xui.PlayerInventory is not null)
        {
            xui.PlayerInventory.SetToolbeltItemStacks(updatedToolbelt);
        }

        if (updatedEquipment is not null && equipment is not null)
        {
            for (var slot = 0; slot < updatedEquipment.Length; slot++)
            {
                var item = updatedEquipment[slot];
                if (item is not null && item.type > 0)
                {
                    equipment.SetSlotItem(slot, item.Clone(), true);
                }
            }

            xui.PlayerEquipment?.RefreshEquipment();
        }

        RefreshPlayerBackpackWindow(xui);
        if (restored > 0)
        {
            Debug.Log((object)$"[PaddyAdaptiveBackpack] Death recovery restored {restored} original slots, equipped={equipped}.");
        }

        return remaining;
    }

    private static DeathRecoverySnapshot? GetDeathRecoverySnapshot(EntityPlayerLocal? player, EntityBackpack? sourceBackpack)
    {
        if (sourceBackpack is not null && DeathRecoverySnapshotsByPlayerId.TryGetValue(sourceBackpack.RefPlayerId, out var byBackpackOwner))
        {
            return byBackpackOwner;
        }

        return player is not null && DeathRecoverySnapshotsByPlayerId.TryGetValue(player.entityId, out var byPlayer)
            ? byPlayer
            : null;
    }

    private static bool TryRestoreToOriginalTarget(
        RecoveryTarget target,
        ItemStack moving,
        ItemStack[]? backpack,
        ItemStack[]? toolbelt,
        ItemValue[]? equipment)
    {
        return target.Kind switch
        {
            RecoveryTargetKind.Backpack => TryRestoreToStackArray(backpack, target.Slot, target.Count, moving),
            RecoveryTargetKind.Toolbelt => TryRestoreToStackArray(toolbelt, target.Slot, target.Count, moving),
            RecoveryTargetKind.Equipment => TryRestoreToEquipmentSlot(equipment, target.Slot, moving),
            _ => false
        };
    }

    private static bool TryRestoreToStackArray(ItemStack[]? stacks, int slot, int originalCount, ItemStack moving)
    {
        if (stacks is null || slot < 0 || slot >= stacks.Length || moving.count <= 0)
        {
            return false;
        }

        var current = stacks[slot];
        if (current is not null && !current.IsEmpty())
        {
            return false;
        }

        var count = Math.Max(1, Math.Min(originalCount, moving.count));
        stacks[slot] = new ItemStack(moving.itemValue.Clone(), count);
        moving.count -= count;
        return true;
    }

    private static bool TryRestoreToEquipmentSlot(ItemValue[]? equipment, int slot, ItemStack moving)
    {
        if (equipment is null || slot < 0 || slot >= equipment.Length || moving.count <= 0)
        {
            return false;
        }

        var current = equipment[slot];
        if (current is not null && current.type > 0)
        {
            return false;
        }

        equipment[slot] = moving.itemValue.Clone();
        moving.count--;
        return true;
    }

    private static void RefreshPlayerBackpackWindow(XUi xui)
    {
        try
        {
            var backpack = xui.GetChildByType<XUiC_Backpack>();
            if (backpack is null)
            {
                return;
            }

            backpack.IsDirty = true;
            backpack.ViewComponent?.SetDirty();
            backpack.windowGroup?.Controller?.SetAllChildrenDirty();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Backpack refresh after death TakeAll failed: {exception.Message}");
        }
    }

    internal static int CountNonEmpty(ItemStack[] stacks)
    {
        var count = 0;
        foreach (var stack in stacks)
        {
            if (stack is not null && !stack.IsEmpty())
            {
                count++;
            }
        }

        return count;
    }

    private static ItemStack[]? CloneStacks(ItemStack[]? stacks)
    {
        if (stacks is null)
        {
            return null;
        }

        var cloned = ItemStack.CreateArray(stacks.Length);
        for (var index = 0; index < stacks.Length; index++)
        {
            cloned[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
        }

        return cloned;
    }

    private static ItemValue[]? CloneItemValues(ItemValue[]? values)
    {
        if (values is null)
        {
            return null;
        }

        var cloned = new ItemValue[values.Length];
        for (var index = 0; index < values.Length; index++)
        {
            cloned[index] = values[index] != null ? values[index].Clone() : ItemValue.None.Clone();
        }

        return cloned;
    }

    private static bool TryAddItemToArray(ItemStack[] items, int limit, ItemStack working)
    {
        for (var index = 0; index < limit && working.count > 0; index++)
        {
            var slot = items[index];
            if (slot is null || slot.IsEmpty())
            {
                continue;
            }

            var transfer = slot.StackTransferCount(working);
            if (transfer <= 0)
            {
                continue;
            }

            slot.count += transfer;
            working.count -= transfer;
            items[index] = slot;
        }

        for (var index = 0; index < limit && working.count > 0; index++)
        {
            var slot = items[index];
            if (slot is not null && !slot.IsEmpty())
            {
                continue;
            }

            items[index] = working.Clone();
            working.count = 0;
        }

        return working.count <= 0;
    }

    private static void MarkLootableModified(ITileEntityLootable lootable)
    {
        try
        {
            lootable.SetModified();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Death backpack SetModified failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_TabSelector), "Update")]
    [HarmonyPostfix]
    private static void XUiC_TabSelector_Update_Postfix(XUiC_TabSelector __instance)
    {
        try
        {
            var settings = AdaptiveBackpackRuntime.Settings;
            if (settings is null || __instance?.xui is null || Time.unscaledTime < nextPageInputTime)
            {
                return;
            }

            var lootWindow = TryFindOpenLootContainer(__instance.xui);
            if (lootWindow is null)
            {
                return;
            }

            var lootable = GetLocalTileEntity(lootWindow);
            if (!IsPagedContainer(lootable, lootWindow))
            {
                var entityBackpack = TryFindNearestEntityBackpack(__instance.xui);
                if (entityBackpack is null || entityBackpack.bag?.GetSlots()?.Length <= DeathBackpackVisibleSlots)
                {
                    return;
                }

                var shiftForEntityBackpack = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (!shiftForEntityBackpack)
                {
                    return;
                }

                var entityDelta = Input.mouseScrollDelta.y;
                if (Mathf.Abs(entityDelta) < 0.01f)
                {
                    entityDelta = Input.GetAxis("Mouse ScrollWheel");
                }

                if (Mathf.Abs(entityDelta) < 0.01f)
                {
                    return;
                }

                var entityVisibleSlots = Math.Min(GetItemControllers(lootWindow)?.Length ?? DeathBackpackVisibleSlots, DeathBackpackVisibleSlots);
                var entityOldPage = GetCurrentPage(entityBackpack, entityVisibleSlots);
                SetCurrentPage(entityBackpack, entityOldPage + (entityDelta > 0 ? -1 : 1), entityVisibleSlots);
                var entityNewPage = GetCurrentPage(entityBackpack, entityVisibleSlots);
                if (entityNewPage != entityOldPage)
                {
                    RebindEntityBackpackPage(lootWindow, entityBackpack);
                }

                nextPageInputTime = Time.unscaledTime + 0.15f;
                return;
            }

            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!shift)
            {
                return;
            }

            var delta = Input.mouseScrollDelta.y;
            if (Mathf.Abs(delta) < 0.01f)
            {
                delta = Input.GetAxis("Mouse ScrollWheel");
            }

            if (Mathf.Abs(delta) < 0.01f)
            {
                return;
            }

            var visibleSlots = GetVisibleSlots(lootWindow);
            var oldPage = GetCurrentPage(lootable!, visibleSlots);
            SetCurrentPage(lootable!, oldPage + (delta > 0 ? -1 : 1), visibleSlots);
            var newPage = GetCurrentPage(lootable!, visibleSlots);

            if (newPage != oldPage)
            {
                RebindVisiblePage(lootWindow);
                UpdateSmxLootPageButtonStates(__instance.xui, lootable, visibleSlots);
            }

            nextPageInputTime = Time.unscaledTime + 0.15f;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot paging input failed: {exception}");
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
            if (!id.StartsWith("paddyLootPage", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(id.Substring("paddyLootPage".Length), out var page) ||
                page < 1)
            {
                return;
            }

            if (!IsInsideWindow(__instance, "windowLooting"))
            {
                return;
            }

            TrySelectOpenLootPage(__instance.xui, page - 1);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] SMX loot page button failed: {exception}");
        }
    }

    private static bool TrySelectOpenLootPage(XUi xui, int page)
    {
        var lootWindow = TryFindOpenLootContainer(xui);
        if (lootWindow is null)
        {
            return false;
        }

        var lootable = GetLocalTileEntity(lootWindow);
        if (!IsPagedContainer(lootable, lootWindow))
        {
            var entityBackpack = TryFindNearestEntityBackpack(xui);
            if (entityBackpack is null || entityBackpack.bag?.GetSlots()?.Length <= DeathBackpackVisibleSlots)
            {
                return false;
            }

            var visibleSlotsForEntityBackpack = Math.Min(GetItemControllers(lootWindow)?.Length ?? DeathBackpackVisibleSlots, DeathBackpackVisibleSlots);
            SetCurrentPage(entityBackpack, page, visibleSlotsForEntityBackpack);
            RebindEntityBackpackPage(lootWindow, entityBackpack);
            return true;
        }

        var visibleSlots = GetVisibleSlots(lootable, lootWindow);
        SetCurrentPage(lootable!, page, visibleSlots);
        RebindVisiblePage(lootWindow);
        UpdateSmxLootPageButtonStates(xui, lootable, visibleSlots);
        return true;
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

    private static void UpdateSmxLootPageButtonStates(XUi? xui, ITileEntityLootable? lootable, int visibleSlots)
    {
        if (xui is null)
        {
            return;
        }

        var lootWindow = TryFindOpenLootContainer(xui);
        if (lootWindow is null || !IsPagedContainer(lootable, lootWindow))
        {
            UpdateSmxLootPageButtonStates(xui.GetChildByType<XUiC_LootWindowGroup>(), -1, -1);
            return;
        }

        var currentPage = GetCurrentPage(lootable!, visibleSlots);
        var maxPage = GetMaxPage(lootable, visibleSlots);
        UpdateSmxLootPageButtonStates(lootWindow.windowGroup?.Controller, currentPage, maxPage);
    }

    private static void UpdateEntityBackpackLootPageButtonStates(XUi? xui, EntityBackpack backpack, int visibleSlots)
    {
        if (xui is null)
        {
            return;
        }

        var lootWindow = TryFindOpenLootContainer(xui);
        if (lootWindow is null)
        {
            UpdateSmxLootPageButtonStates(xui.GetChildByType<XUiC_LootWindowGroup>(), -1, -1);
            return;
        }

        var currentPage = GetCurrentPage(backpack, visibleSlots);
        var maxPage = GetMaxPage(backpack, visibleSlots);
        UpdateSmxLootPageButtonStates(lootWindow.windowGroup?.Controller, currentPage, maxPage);
    }

    private static void UpdateSmxLootPageButtonStates(XUiController? controller, int currentPage, int maxPage)
    {
        if (controller is null)
        {
            return;
        }

        if (controller is XUiC_SimpleButton button)
        {
            var id = button.ViewComponent?.ID ?? string.Empty;
            if (id.StartsWith("paddyLootPage", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.Substring("paddyLootPage".Length), out var page))
            {
                var enabled = page - 1 <= maxPage;
                if (button.ViewComponent is not null)
                {
                    button.ViewComponent.IsVisible = enabled;
                }

                button.Button.Selected = enabled && page == currentPage + 1;
                button.Button.SetDirty();
            }
        }

        foreach (var child in controller.Children)
        {
            UpdateSmxLootPageButtonStates(child, currentPage, maxPage);
        }
    }
}
