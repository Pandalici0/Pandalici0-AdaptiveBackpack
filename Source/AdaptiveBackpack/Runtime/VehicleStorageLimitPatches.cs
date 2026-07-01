using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch]
internal static class VehicleStorageLimitPatches
{
    private const int SmxDroneLayoutColumns = 5;
    private const int SmxDroneLayoutRows = 4;
    private const int VanillaDroneLayoutColumns = 9;
    private const int VanillaDroneLayoutRows = 2;

    private static FieldInfo? bagItemsField;
    private static FieldInfo? itemStackGridItemsField;
    private static FieldInfo? bagStorageEntityField;
    private static FieldInfo? vehicleLootListField;
    private static bool refreshingSlots;
    private static bool suppressLootContainerChanged;

    private static FieldInfo? BagItemsField => bagItemsField ??= AccessTools.Field(typeof(Bag), "items");
    private static FieldInfo? ItemStackGridItemsField => itemStackGridItemsField ??= AccessTools.Field(typeof(XUiC_ItemStackGrid), "items");
    private static FieldInfo? BagStorageEntityField => bagStorageEntityField ??= AccessTools.Field(typeof(XUiC_BagStorageWindowGroup), "Entity");
    private static FieldInfo? VehicleLootListField => vehicleLootListField ??= AccessTools.Field(typeof(EntityVehicle), "lootList");

    private static int GetMaxSlots(EntityVehicle? vehicle)
    {
        try
        {
            if (vehicle is null)
            {
                return 0;
            }

            var configured = GetConfiguredVehicleSlots(vehicle);
            if (configured > 0)
            {
                return configured;
            }

            var size = vehicle.getStorageSize();
            var sizeSlots = Math.Max(1, size.x * size.y);
            var bagSlots = GetBagItems(vehicle.bag)?.Length ?? 0;
            return Math.Max(sizeSlots, bagSlots);
        }
        catch
        {
            return 0;
        }
    }

    private static EntityVehicle? ResolveOpenVehicle(XUiController? sourceWindow, XUiC_ItemStackGrid? sourceGrid)
    {
        var xui = ResolveXui(sourceWindow, sourceGrid);
        var vehicle = ResolveCurrentVehicle(xui);
        if (vehicle is not null)
        {
            return vehicle;
        }

        return ResolveCurrentVehicle(xui?.GetChildByType<XUiC_BagContainer>()?.xui);
    }

    private static XUiC_BagContainer? ResolveOpenVehicleContainer(XUiController? sourceWindow, XUiC_ItemStackGrid? sourceGrid)
    {
        return sourceWindow?.xui?.GetChildByType<XUiC_BagContainer>() ??
               sourceGrid?.xui?.GetChildByType<XUiC_BagContainer>() ??
               sourceGrid as XUiC_BagContainer;
    }

    private static XUi? ResolveXui(XUiController? sourceWindow, XUiC_ItemStackGrid? sourceGrid)
    {
        return sourceWindow?.xui ?? sourceGrid?.xui;
    }

    private static EntityVehicle? ResolveCurrentVehicle(XUi? xui)
    {
        return xui?.Vehicle?.CurrentVehicle;
    }

    private static ItemStack[]? GetBagItems(Bag? bag)
    {
        return bag is null ? null : BagItemsField?.GetValue(bag) as ItemStack[];
    }

    private static void SetBagItems(Bag? bag, ItemStack[] items)
    {
        if (bag is not null)
        {
            BagItemsField?.SetValue(bag, items);
        }
    }

    private static bool IsItemStackEmpty(ItemStack stack)
    {
        return stack is null || stack.Equals(ItemStack.Empty);
    }

    private static ItemStack[] GetVisibleVehicleItems(EntityVehicle? vehicle)
    {
        var maxSlots = GetMaxSlots(vehicle);
        var bag = vehicle?.bag;
        var current = GetBagItems(bag);

        if (maxSlots <= 0)
        {
            return current ?? ItemStack.CreateArray(0);
        }

        if (current is null)
        {
            var created = ItemStack.CreateArray(maxSlots);
            SetBagItems(bag, created);
            return created;
        }

        if (current.Length < maxSlots)
        {
            var expanded = ItemStack.CreateArray(maxSlots);
            for (var index = 0; index < current.Length; index++)
            {
                expanded[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            SetBagItems(bag, expanded);
            vehicle?.SetBagModified();
            vehicle?.bag?.onBackpackChanged();
            return expanded;
        }

        if (current.Length <= maxSlots)
        {
            return current;
        }

        var visible = ItemStack.CreateArray(maxSlots);
        for (var index = 0; index < maxSlots; index++)
        {
            visible[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        var overflow = CountOverflowStacks(current, maxSlots);
        if (overflow > 0)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Vehicle has {overflow} existing overflow stacks beyond its visible capacity. They are preserved but no new items will be added there.");
        }

        return visible;
    }

    private static int GetConfiguredVehicleSlots(EntityVehicle vehicle)
    {
        var name = GetVehicleLootListName(vehicle);
        if (!string.IsNullOrWhiteSpace(name) &&
            AdaptiveBackpackRuntime.Settings?.Vehicles.TryGetValue(name!, out var configuredSlots) == true &&
            configuredSlots > 0)
        {
            return configuredSlots;
        }

        return 0;
    }

    private static string? GetVehicleLootListName(EntityVehicle vehicle)
    {
        try
        {
            if (VehicleLootListField?.GetValue(vehicle) is string lootList &&
                !string.IsNullOrWhiteSpace(lootList))
            {
                return lootList;
            }

            if (!string.IsNullOrWhiteSpace(vehicle.entityName))
            {
                return vehicle.entityName;
            }
        }
        catch
        {
        }

        return null;
    }

    private static int CountOverflowStacks(ItemStack[] items, int maxSlots)
    {
        var overflow = 0;
        for (var index = maxSlots; index < items.Length; index++)
        {
            if (!IsItemStackEmpty(items[index]))
            {
                overflow++;
            }
        }

        return overflow;
    }

    private static ItemStack[] CreateVisibleSlice(ItemStack[] items, int maxSlots)
    {
        var length = Math.Max(0, Math.Min(maxSlots, items.Length));
        var visible = ItemStack.CreateArray(length);
        for (var index = 0; index < length; index++)
        {
            visible[index] = items[index] != null ? items[index].Clone() : ItemStack.Empty.Clone();
        }

        return visible;
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "SetStacks")]
    [HarmonyPrefix]
    private static void XUiC_BagContainer_SetStacks_Prefix(XUiC_BagContainer __instance, ref ItemStack[] _stackList)
    {
        try
        {
            var visible = GetVisibleVehicleItems(ResolveCurrentVehicle(__instance?.xui));
            if (visible.Length > 0)
            {
                _stackList = visible;
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle SetSlots limit failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "SetSlots")]
    [HarmonyPrefix]
    private static void XUiC_LootContainer_SetSlots_DroneLayout_Prefix(ITileEntityLootable _lootContainer, ref ItemStack[] _stackList)
    {
        try
        {
            if (IsDroneLootable(_lootContainer))
            {
                var desiredColumns = AdaptiveBackpackRuntime.ActiveLayoutIsSmx ? SmxDroneLayoutColumns : VanillaDroneLayoutColumns;
                var desiredRows = AdaptiveBackpackRuntime.ActiveLayoutIsSmx ? SmxDroneLayoutRows : VanillaDroneLayoutRows;
                var desiredSlots = desiredColumns * desiredRows;
                var size = _lootContainer.GetContainerSize();
                if (size.x != desiredColumns || size.y != desiredRows)
                {
                    _lootContainer.SetContainerSize(new Vector2i(desiredColumns, desiredRows), false);
                }

                var items = NormalizeDroneLootableStorage(_lootContainer);
                if (items is not null)
                {
                    _stackList = items;
                }

                return;
            }

            if (TryGetStorageLayoutSize(_lootContainer, out var storageSize))
            {
                var size = _lootContainer.GetContainerSize();
                if (size.x != storageSize.x || size.y != storageSize.y)
                {
                    _lootContainer.SetContainerSize(storageSize, false);
                }

                var items = EnsureLootableItemArray(_lootContainer, storageSize.x * storageSize.y);
                if (items is not null)
                {
                    _stackList = items;
                }

            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot layout correction failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "SetSlots")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void XUiC_LootContainer_SetSlots_StorageLayout_Postfix(XUiC_LootContainer __instance, ITileEntityLootable _lootContainer)
    {
        try
        {
            if (_lootContainer is null || IsDeathBackpackLootable(_lootContainer))
            {
                return;
            }

            var size = _lootContainer.GetContainerSize();
            var layoutSlots = Math.Max(1, size.x * size.y);
            var maxSlots = GetLootableConfiguredMaxSlots(_lootContainer);
            if (maxSlots < layoutSlots)
            {
                HideLootContainerOverflowControllers(__instance, maxSlots);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot overflow slot hide failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "OnOpen")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void XUiC_LootContainer_OnOpen_HideOverflowSlots_Postfix(XUiC_LootContainer __instance)
    {
        try
        {
            var lootable = GetLootContainerLocalTileEntity(__instance);
            if (lootable is null || IsDeathBackpackLootable(lootable))
            {
                return;
            }

            HideLootContainerOverflowControllers(__instance, GetLootableConfiguredMaxSlots(lootable));
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Initial loot overflow slot hide failed: {exception.Message}");
        }
    }

    [HarmonyPatch(typeof(EntityDrone), "LoadMods")]
    [HarmonyPostfix]
    private static void EntityDrone_LoadMods_Postfix(EntityDrone __instance)
    {
        try
        {
            NormalizeDroneEntityStorage(__instance);
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Drone LoadMods storage correction failed: {exception}");
        }
    }

    [HarmonyPatch(typeof(XUiC_ItemStack), "HandleMoveToPreferredLocation")]
    [HarmonyPrefix]
    private static bool XUiC_ItemStack_HandleMoveToPreferredLocation_Prefix(XUiC_ItemStack __instance)
    {
        try
        {
            if (__instance is null ||
                __instance.ItemStack is null ||
                __instance.ItemStack.IsEmpty() ||
                (__instance.StackLocation != XUiC_ItemStack.StackLocationTypes.Backpack &&
                 __instance.StackLocation != XUiC_ItemStack.StackLocationTypes.ToolBelt &&
                 __instance.StackLocation != XUiC_ItemStack.StackLocationTypes.Vehicle))
            {
                return true;
            }

            var xui = __instance.xui;
            var vehicle = ResolveCurrentVehicle(xui);
            if (vehicle is not null && __instance.StackLocation == XUiC_ItemStack.StackLocationTypes.Vehicle)
            {
                var moving = __instance.ItemStack.Clone();
                if (!TryReturnWholeStackToFullBackpack(xui, moving))
                {
                    return false;
                }

                ClearVehicleSourceSlot(vehicle, __instance.SlotNumber);
                RefreshVehicleContainer(xui?.GetChildByType<XUiC_BagContainer>());
                __instance.ItemStack = ItemStack.Empty.Clone();
                __instance.ForceSetItemStack(ItemStack.Empty.Clone());
                __instance.IsDirty = true;
                __instance.ViewComponent?.SetDirty();
                return false;
            }

            if (vehicle is not null)
            {
                if (!TryAddWholeItemWithinVisibleVehicleSlots(vehicle, __instance.ItemStack))
                {
                    return false;
                }

                RefreshVehicleContainer(xui?.GetChildByType<XUiC_BagContainer>());
                ClearPlayerSourceSlot(__instance);
                return false;
            }

            var droneContainer = xui?.GetChildByType<XUiC_BagContainer>();
            var drone = IsActiveDroneStorage(xui, droneContainer) ? ResolveOpenDrone(xui) : null;
            if (drone is not null && droneContainer is not null)
            {
                if (!TryAddWholeItemWithinDroneSlots(drone, __instance.ItemStack))
                {
                    return false;
                }

                RefreshDroneBagContainer(droneContainer, drone);
                ClearPlayerSourceSlot(__instance);
                return false;
            }

            var lootContainer = xui?.GetChildByType<XUiC_LootContainer>();
            var lootable = lootContainer is not null ? GetLootContainerLocalTileEntity(lootContainer) : xui?.LootContainer;
            if (lootable is null || IsDeathBackpackLootable(lootable))
            {
                return true;
            }

            if (IsDroneLootable(lootable))
            {
                NormalizeDroneLootableStorage(lootable);
            }

            var maxSlots = GetLootableConfiguredMaxSlots(lootable);
            if (!TryAddWholeItemWithinLootableSlots(lootable, maxSlots, __instance.ItemStack))
            {
                if (lootContainer is not null)
                {
                    var items = GetLootableItemArray(lootable) ?? lootable.items;
                    if (items is not null)
                    {
                        RefreshLootContainerVisibleSlots(lootContainer, items, maxSlots);
                    }
                }

                return false;
            }

            MarkLootableModifiedWithoutUiRefresh(lootable);
            if (lootContainer is not null)
            {
                var items = GetLootableItemArray(lootable) ?? lootable.items;
                if (items is not null)
                {
                    RefreshLootContainerVisibleSlots(lootContainer, items, maxSlots);
                }
            }

            ClearPlayerSourceSlot(__instance);
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Preferred move guard failed, letting vanilla handle move: {exception.Message}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "AddItem")]
    [HarmonyPrefix]
    private static bool XUiC_BagContainer_AddItem_Prefix(XUiC_BagContainer __instance, ItemStack _itemStack, ref bool __result)
    {
        try
        {
            var vehicle = ResolveCurrentVehicle(__instance?.xui);
            if (vehicle is null)
            {
                if (!IsActiveDroneStorage(__instance?.xui, __instance))
                {
                    return true;
                }

                var drone = ResolveOpenDrone(__instance?.xui);
                if (drone is null)
                {
                    return true;
                }

                __result = TryAddWholeItemWithinDroneSlots(drone, _itemStack);
                if (__result)
                {
                    RefreshDroneBagContainer(__instance, drone);
                }

                return false;
            }

            __result = TryAddWholeItemWithinVisibleVehicleSlots(vehicle, _itemStack);
            if (__result)
            {
                RefreshVehicleContainer(__instance);
            }

            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle AddItem limit failed: {exception}");
            return true;
        }
    }

    [HarmonyPatch(typeof(XUiM_LootContainer), "AddItem")]
    [HarmonyPrefix]
    private static bool XUiM_LootContainer_AddItem_Prefix(ItemStack _itemStack, XUi _xui, ref bool __result)
    {
        try
        {
            var lootContainer = _xui?.GetChildByType<XUiC_LootContainer>();
            var lootable = lootContainer is null ? null : GetLootContainerLocalTileEntity(lootContainer);
            if (lootContainer is null || lootable is null || IsDeathBackpackLootable(lootable))
            {
                return true;
            }

            if (IsDroneLootable(lootable))
            {
                NormalizeDroneLootableStorage(lootable);
            }

            var maxSlots = GetLootableConfiguredMaxSlots(lootable);
            __result = TryAddWholeItemWithinLootableSlots(lootable, maxSlots, _itemStack);
            if (__result)
            {
                MarkLootableModifiedWithoutUiRefresh(lootable);
            }

            var items = GetLootableItemArray(lootable) ?? lootable.items;
            if (items is not null)
            {
                RefreshLootContainerVisibleSlots(lootContainer, items, maxSlots);
            }

            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot/Drone shift-click add guard failed: {exception}");
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiM_LootContainer), "StashItems")]
    [HarmonyPrefix]
    private static bool XUiM_LootContainer_StashItems_Prefix(
        XUiController _srcWindow,
        XUiC_ItemStackGrid _srcGrid,
        IInventory _dstInventory,
        int _ignoreSlots,
        PackedBoolArray _ignoredSlots,
        XUiM_LootContainer.EItemMoveKind _moveKind,
        bool _startBottomRight,
        ref ValueTuple<bool, bool> __result)
    {
        try
        {
            if ((int)_moveKind != 0 || _srcGrid is null || _dstInventory is null)
            {
                return true;
            }

            var vehicle = ResolveOpenVehicle(_srcWindow, _srcGrid);
            var container = ResolveOpenVehicleContainer(_srcWindow, _srcGrid);
            if (_srcGrid is XUiC_LootContainer sourceLootContainer)
            {
                var sourceLootable = GetLootContainerLocalTileEntity(sourceLootContainer);
                if (sourceLootable is not null && !IsDeathBackpackLootable(sourceLootable))
                {
                    __result = MoveAllFromLootableWithinVisibleSlots(sourceLootable, sourceLootContainer, _srcWindow?.xui, _dstInventory, _startBottomRight);
                    return false;
                }
            }

            if (vehicle?.bag is not null && container is not null && _srcGrid is XUiC_BagContainer)
            {
                __result = MoveAllFromVehicleToBackpack(vehicle, container, _srcWindow?.xui, _dstInventory, _startBottomRight);
                return false;
            }

            if (_dstInventory is ITileEntityLootable lootable)
            {
                var lootContainer = _srcWindow?.xui?.GetChildByType<XUiC_LootContainer>();
                if (lootContainer is not null && !IsDeathBackpackLootable(lootable))
                {
                    __result = MoveAllFromFullBackpackIntoLootable(ResolveXui(_srcWindow, _srcGrid), lootable, lootContainer, _srcGrid, _ignoreSlots, _ignoredSlots, _startBottomRight);
                    return false;
                }

                if (!IsDroneLootable(lootable))
                {
                    return true;
                }
            }

            var xui = ResolveXui(_srcWindow, _srcGrid);
            var droneContainer = xui?.GetChildByType<XUiC_BagContainer>();
            var drone = IsActiveDroneStorage(xui, droneContainer) ? ResolveOpenDrone(xui) : null;
            if (drone?.bag is not null &&
                ReferenceEquals(drone.bag, _dstInventory) &&
                droneContainer is not null &&
                _srcGrid is not XUiC_BagContainer)
            {
                __result = MoveAllFromFullBackpackIntoDrone(xui, drone, droneContainer, _srcGrid, _ignoreSlots, _ignoredSlots);
                return false;
            }

            if (vehicle?.bag is not null && container is not null && _srcGrid is not XUiC_BagContainer)
            {
                var vehicleMaxSlots = GetMaxSlots(vehicle);
                if (vehicleMaxSlots <= 0)
                {
                    return true;
                }

                __result = MoveAllFromFullBackpackIntoVehicle(ResolveXui(_srcWindow, _srcGrid), vehicle, container, _srcGrid, _ignoreSlots, _ignoredSlots, _startBottomRight);
                return false;
            }

            if (vehicle?.bag is null || !ReferenceEquals(vehicle.bag, _dstInventory))
            {
                return true;
            }

            var maxSlots = GetMaxSlots(vehicle);
            if (maxSlots <= 0)
            {
                return true;
            }

            __result = MoveAllFromFullBackpackIntoVehicle(ResolveXui(_srcWindow, _srcGrid), vehicle, container, _srcGrid, _ignoreSlots, _ignoredSlots, _startBottomRight);
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle MoveAll limit failed: {exception}");
            return true;
        }
    }

    private static ITileEntityLootable? GetLootContainerLocalTileEntity(XUiC_LootContainer container)
    {
        try
        {
            var field = AccessTools.Field(typeof(XUiC_LootContainer), "localTileEntity");
            return field?.GetValue(container) as ITileEntityLootable;
        }
        catch
        {
            return null;
        }
    }

    private static int GetLootableEntityId(ITileEntityLootable? lootable)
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
            return field?.GetValue(lootable) is int fieldValue ? fieldValue : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static int GetLootableConfiguredMaxSlots(ITileEntityLootable lootable)
    {
        var size = lootable.GetContainerSize();
        var layoutSlots = Math.Max(1, size.x * size.y);
        var name = lootable.lootListName;

        if (!string.IsNullOrWhiteSpace(name) &&
            AdaptiveBackpackRuntime.Settings?.Vehicles.TryGetValue(name, out var configuredSlots) == true &&
            configuredSlots > 0)
        {
            return Math.Min(layoutSlots, configuredSlots);
        }

        if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx && TryGetStorageUsableSlots(name, out var storageSlots))
        {
            return Math.Min(layoutSlots, storageSlots);
        }

        return layoutSlots;
    }

    private static bool TryGetStorageUsableSlots(string? lootListName, out int slots)
    {
        slots = 0;
        if (string.IsNullOrWhiteSpace(lootListName))
        {
            return false;
        }

        if (string.Equals(lootListName, "playerSteelWritableStorage", StringComparison.OrdinalIgnoreCase))
        {
            slots = 80;
            return true;
        }

        if (string.Equals(lootListName, "playerIronWritableStorage", StringComparison.OrdinalIgnoreCase))
        {
            slots = 64;
            return true;
        }

        if (string.Equals(lootListName, "playerWoodWritableStorage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lootListName, "cntStorageGeneric", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lootListName, "cntSecureStorageChest", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lootListName, "cntWoodWritableCrate", StringComparison.OrdinalIgnoreCase))
        {
            slots = 48;
            return true;
        }

        return false;
    }

    private static bool TryGetSmxStorageLayoutSize(ITileEntityLootable lootable, out Vector2i size)
    {
        size = default;
        if (!TryGetStorageUsableSlots(lootable.lootListName, out var usableSlots))
        {
            return false;
        }

        var rows = (int)Math.Ceiling(usableSlots / 5d);
        size = new Vector2i(5, Math.Max(1, rows));
        return true;
    }

    private static bool TryGetStorageLayoutSize(ITileEntityLootable lootable, out Vector2i size)
    {
        if (AdaptiveBackpackRuntime.ActiveLayoutIsSmx)
        {
            return TryGetSmxStorageLayoutSize(lootable, out size);
        }

        size = default;
        var name = lootable.lootListName;
        if (string.Equals(name, "playerSteelWritableStorage", StringComparison.OrdinalIgnoreCase))
        {
            size = new Vector2i(8, 10);
            return true;
        }

        if (string.Equals(name, "playerIronWritableStorage", StringComparison.OrdinalIgnoreCase))
        {
            size = new Vector2i(8, 8);
            return true;
        }

        if (string.Equals(name, "playerWoodWritableStorage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "cntStorageGeneric", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "cntSecureStorageChest", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "cntWoodWritableCrate", StringComparison.OrdinalIgnoreCase))
        {
            size = new Vector2i(8, 6);
            return true;
        }

        return false;
    }

    private static int GetDroneLayoutSlotCount()
    {
        var size = GetDesiredDroneLayoutSize();
        return size.x * size.y;
    }

    private static EntityDrone? ResolveOpenDrone(XUi? xui)
    {
        try
        {
            var group = xui?.GetChildByType<XUiC_BagStorageWindowGroup>();
            return BagStorageEntityField?.GetValue(group) as EntityDrone;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsActiveDroneStorage(XUi? xui, XUiC_BagContainer? container)
    {
        try
        {
            if (xui is null || container is null || HasActiveNonDroneLootContainer(xui))
            {
                return false;
            }

            var group = xui.GetChildByType<XUiC_BagStorageWindowGroup>();
            if (group is null || !IsControllerVisible(group) || !IsControllerVisible(container))
            {
                return false;
            }

            if (container.GetParentByType<XUiC_BagStorageWindowGroup>() is XUiC_BagStorageWindowGroup parentGroup &&
                !ReferenceEquals(parentGroup, group))
            {
                return false;
            }

            if (group.GetChildByType<XUiC_BagContainer>() is XUiC_BagContainer groupContainer &&
                !ReferenceEquals(groupContainer, container))
            {
                return false;
            }

            return ResolveOpenDrone(xui)?.bag is not null;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsControllerVisible(XUiController? controller)
    {
        try
        {
            var view = controller?.ViewComponent;
            if (view is null)
            {
                return false;
            }

            if (!view.IsVisible || !view.Enabled)
            {
                return false;
            }

            var gameObject = view.UiTransform?.gameObject;
            return gameObject is null || gameObject.activeInHierarchy;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasActiveNonDroneLootContainer(XUi? xui)
    {
        var lootContainer = xui?.GetChildByType<XUiC_LootContainer>();
        var lootable = lootContainer is not null ? GetLootContainerLocalTileEntity(lootContainer) : xui?.LootContainer;
        return lootable is not null && !IsDeathBackpackLootable(lootable) && !IsDroneLootable(lootable);
    }

    private static bool IsDroneLootable(ITileEntityLootable? lootable)
    {
        var name = lootable?.lootListName;
        return string.Equals(name, "roboticDrone", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "roboticDrone1", StringComparison.OrdinalIgnoreCase);
    }

    private static Vector2i GetDesiredDroneLayoutSize()
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx
            ? new Vector2i(SmxDroneLayoutColumns, SmxDroneLayoutRows)
            : new Vector2i(VanillaDroneLayoutColumns, VanillaDroneLayoutRows);
    }

    private static void RefreshDroneHiddenSlots(XUiC_LootContainer lootContainer)
    {
        var lootable = GetLootContainerLocalTileEntity(lootContainer);
        if (lootable is null || !IsDroneLootable(lootable))
        {
            return;
        }

        HideLootContainerOverflowControllers(lootContainer, GetLootableConfiguredMaxSlots(lootable));
    }

    private static void NormalizeDroneEntityStorage(EntityDrone drone)
    {
        if (drone is null)
        {
            return;
        }

        var bag = drone.bag;
        if (bag is null)
        {
            return;
        }

        var desiredSize = GetDesiredDroneLayoutSize();
        var desiredSlots = desiredSize.x * desiredSize.y;
        var current = GetBagItems(bag) ?? ItemStack.CreateArray(0);
        var normalized = ItemStack.CreateArray(desiredSlots);
        var copyLimit = Math.Min(current.Length, normalized.Length);
        for (var index = 0; index < copyLimit; index++)
        {
            normalized[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        bag.SetSlots(normalized);
        bag.onBackpackChanged();
    }

    private static ItemStack[] NormalizeDroneLootableStorage(ITileEntityLootable lootable)
    {
        var desiredSize = GetDesiredDroneLayoutSize();
        var desiredSlots = desiredSize.x * desiredSize.y;
        var current = GetLootableItemArray(lootable) ?? lootable.items ?? ItemStack.CreateArray(0);
        var normalized = ItemStack.CreateArray(desiredSlots);
        var usableSlots = AdaptiveBackpackRuntime.Settings?.Vehicles.TryGetValue(lootable.lootListName, out var configuredSlots) == true && configuredSlots > 0
            ? Math.Min(desiredSlots, configuredSlots)
            : desiredSlots;
        var copyLimit = Math.Min(current.Length, normalized.Length);

        for (var index = 0; index < copyLimit; index++)
        {
            normalized[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        var overflow = CountOverflowStacks(current, usableSlots);
        if (overflow > 0)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Drone has {overflow} recoverable overflow stacks beyond usable slot {usableSlots}. Occupied overflow slots remain visible until emptied.");
        }

        lootable.SetContainerSize(desiredSize, false);
        SetLootableItemArray(lootable, normalized);
        return normalized;
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "OnTileEntityChanged")]
    [HarmonyPrefix]
    private static bool XUiC_LootContainer_OnTileEntityChanged_Prefix()
    {
        return !suppressLootContainerChanged;
    }

    [HarmonyPatch(typeof(XUiC_LootContainer), "HandleLootSlotChangedEvent")]
    [HarmonyPrefix]
    private static bool XUiC_LootContainer_HandleLootSlotChangedEvent_Prefix(XUiC_LootContainer __instance, int _slotNumber, ItemStack _stack)
    {
        try
        {
            var lootable = GetLootContainerLocalTileEntity(__instance);
            if (lootable is null || IsDeathBackpackLootable(lootable))
            {
                return true;
            }

            var size = lootable.GetContainerSize();
            var layoutSlots = Math.Max(1, size.x * size.y);
            var maxSlots = GetLootableConfiguredMaxSlots(lootable);
            var items = EnsureLootableItemArray(lootable, layoutSlots);
            if (items is null || _slotNumber < 0 || _slotNumber >= items.Length)
            {
                return false;
            }

            if (_slotNumber >= maxSlots)
            {
                if (_stack is not null && !_stack.IsEmpty())
                {
                    var rejected = _stack.Clone();
                    if (!TryReturnWholeStackToFullBackpack(__instance.xui, rejected))
                    {
                        Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Overflow drop could not be returned to backpack. slot={_slotNumber}, remaining={rejected.count}. Slot remains visible for manual recovery.");
                        return false;
                    }

                    items[_slotNumber] = ItemStack.Empty.Clone();
                    var controllers = __instance.GetItemStackControllers();
                    if (controllers is not null && _slotNumber < controllers.Length)
                    {
                        controllers[_slotNumber]?.ForceSetItemStack(ItemStack.Empty.Clone());
                    }
                }

                HideLootContainerOverflowControllers(__instance, maxSlots);
                return false;
            }

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot/drone slot guard failed: {exception.Message}");
            return false;
        }
    }

    private static bool IsDeathBackpackLootable(ITileEntityLootable lootable)
    {
        try
        {
            var entityId = GetLootableEntityId(lootable);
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

    private static ValueTuple<bool, bool> MoveAllIntoVehicleWithinVisibleSlots(
        EntityVehicle vehicle,
        XUiC_BagContainer? container,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots,
        bool startBottomRight)
    {
        var controllers = srcGrid.GetItemStackControllers();
        if (controllers is null || controllers.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        var allMoved = true;
        var changed = false;
        var index = startBottomRight ? controllers.Length - 1 : 0;

        while (startBottomRight ? index >= 0 : index < controllers.Length)
        {
            if (!StackSortUtil.IsIgnoredSlot(ignoreSlots, ignoredSlots, index))
            {
                var controller = controllers[index];
                if (controller is not null && !controller.StackLock)
                {
                    var stack = controller.ItemStack;
                    if (stack is not null && !stack.IsEmpty())
                    {
                        var acceptedAll = TryAddWholeItemWithinVisibleVehicleSlots(vehicle, stack);
                        if (acceptedAll)
                        {
                            controller.ForceSetItemStack(ItemStack.Empty.Clone());
                            changed = true;
                        }
                        else
                        {
                            controller.ForceSetItemStack(stack);
                            allMoved = false;
                        }
                    }
                }
            }

            index += startBottomRight ? -1 : 1;
        }

        RefreshVehicleContainer(container);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllFromFullBackpackIntoVehicle(
        XUi? xui,
        EntityVehicle vehicle,
        XUiC_BagContainer? container,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots,
        bool startBottomRight)
    {
        startBottomRight = GetBackpackMoveAllStartBottomRight(startBottomRight);
        var stacks = xui?.PlayerInventory?.GetBackpackItemStacks();
        if (stacks is null || stacks.Length <= 0)
        {
            return MoveAllIntoVehicleWithinVisibleSlots(vehicle, container, srcGrid, ignoreSlots, ignoredSlots, startBottomRight);
        }

        CaptureBackpackPageLocks(srcGrid);
        var updatedBackpack = ItemStack.CreateArray(stacks.Length);
        for (var index = 0; index < stacks.Length; index++)
        {
            updatedBackpack[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
        }

        var allMoved = true;
        var changed = false;
        var indexToMove = startBottomRight ? updatedBackpack.Length - 1 : 0;

        while (startBottomRight ? indexToMove >= 0 : indexToMove < updatedBackpack.Length)
        {
            var stack = updatedBackpack[indexToMove];
            if (!BackpackSlotLockState.IsLocked(indexToMove) && stack is not null && !stack.IsEmpty())
            {
                if (TryAddWholeItemWithinVisibleVehicleSlots(vehicle, stack))
                {
                    updatedBackpack[indexToMove] = ItemStack.Empty.Clone();
                    changed = true;
                }
                else
                {
                    allMoved = false;
                }
            }

            indexToMove += startBottomRight ? -1 : 1;
        }

        if (changed)
        {
            xui!.PlayerInventory.SetBackpackItemStacks(updatedBackpack);
        }

        RefreshVehicleContainer(container);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllFromFullBackpackIntoDrone(
        XUi? xui,
        EntityDrone drone,
        XUiC_BagContainer? container,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots)
    {
        NormalizeDroneEntityStorage(drone);
        var stacks = xui?.PlayerInventory?.GetBackpackItemStacks();
        if (stacks is null || stacks.Length <= 0)
        {
            return MoveAllIntoDroneWithinVisibleSlots(drone, container, srcGrid, ignoreSlots, ignoredSlots);
        }

        CaptureBackpackPageLocks(srcGrid);
        var updatedBackpack = ItemStack.CreateArray(stacks.Length);
        for (var index = 0; index < stacks.Length; index++)
        {
            updatedBackpack[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
        }

        var allMoved = true;
        var changed = false;
        for (var indexToMove = 0; indexToMove < updatedBackpack.Length; indexToMove++)
        {
            var stack = updatedBackpack[indexToMove];
            if (BackpackSlotLockState.IsLocked(indexToMove) || stack is null || stack.IsEmpty())
            {
                continue;
            }

            if (TryAddWholeItemWithinDroneSlots(drone, stack))
            {
                updatedBackpack[indexToMove] = ItemStack.Empty.Clone();
                changed = true;
            }
            else
            {
                allMoved = false;
            }
        }

        if (changed)
        {
            xui!.PlayerInventory.SetBackpackItemStacks(updatedBackpack);
            drone.bag?.onBackpackChanged();
        }

        RefreshDroneBagContainer(container, drone);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllIntoDroneWithinVisibleSlots(
        EntityDrone drone,
        XUiC_BagContainer? container,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots)
    {
        var controllers = srcGrid.GetItemStackControllers();
        if (controllers is null || controllers.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        var allMoved = true;
        var changed = false;
        for (var index = 0; index < controllers.Length; index++)
        {
            if (StackSortUtil.IsIgnoredSlot(ignoreSlots, ignoredSlots, index))
            {
                continue;
            }

            var controller = controllers[index];
            if (controller is null || controller.StackLock)
            {
                continue;
            }

            var stack = controller.ItemStack;
            if (stack is null || stack.IsEmpty())
            {
                continue;
            }

            if (TryAddWholeItemWithinDroneSlots(drone, stack))
            {
                controller.ForceSetItemStack(ItemStack.Empty.Clone());
                changed = true;
            }
            else
            {
                allMoved = false;
            }
        }

        if (changed)
        {
            drone.bag?.onBackpackChanged();
        }

        RefreshDroneBagContainer(container, drone);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllIntoLootableWithinVisibleSlots(
        ITileEntityLootable lootable,
        XUiC_LootContainer lootContainer,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots,
        bool startBottomRight)
    {
        if (IsDroneLootable(lootable))
        {
            startBottomRight = false;
        }

        var controllers = srcGrid.GetItemStackControllers();
        if (controllers is null || controllers.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        var targetControllers = lootContainer.GetItemStackControllers();
        var size = lootable.GetContainerSize();
        var layoutSlots = Math.Max(1, size.x * size.y);
        var maxSlots = GetLootableConfiguredMaxSlots(lootable);
        var items = EnsureLootableItemArray(lootable, layoutSlots);
        if (items is null || items.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        maxSlots = Math.Min(maxSlots, items.Length);
        if (targetControllers is not null && targetControllers.Length > 0)
        {
            maxSlots = Math.Min(maxSlots, targetControllers.Length);
        }

        var allMoved = true;
        var changed = false;
        var index = startBottomRight ? controllers.Length - 1 : 0;

        while (startBottomRight ? index >= 0 : index < controllers.Length)
        {
            if (!StackSortUtil.IsIgnoredSlot(ignoreSlots, ignoredSlots, index))
            {
                var controller = controllers[index];
                if (controller is not null && !controller.StackLock)
                {
                    var stack = controller.ItemStack;
                    if (stack is not null && !stack.IsEmpty())
                    {
                        var before = stack.count;
                        var acceptedAll = TryAddItemWithinLootableSlots(lootable, maxSlots, stack);
                        if (acceptedAll)
                        {
                            controller.ForceSetItemStack(ItemStack.Empty.Clone());
                            changed = true;
                        }
                        else if (stack.count != before)
                        {
                            controller.ForceSetItemStack(stack);
                            changed = true;
                            allMoved = false;
                        }
                        else
                        {
                            allMoved = false;
                        }
                    }
                }
            }

            index += startBottomRight ? -1 : 1;
        }

        if (changed)
        {
            MarkLootableModifiedWithoutUiRefresh(lootable);
        }

        RefreshLootContainerVisibleSlots(lootContainer, items, maxSlots);

        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllFromFullBackpackIntoLootable(
        XUi? xui,
        ITileEntityLootable lootable,
        XUiC_LootContainer lootContainer,
        XUiC_ItemStackGrid srcGrid,
        int ignoreSlots,
        PackedBoolArray ignoredSlots,
        bool startBottomRight)
    {
        startBottomRight = GetBackpackMoveAllStartBottomRight(startBottomRight);
        if (IsDroneLootable(lootable))
        {
            startBottomRight = false;
        }

        var stacks = xui?.PlayerInventory?.GetBackpackItemStacks();
        if (stacks is null || stacks.Length <= 0)
        {
            return MoveAllIntoLootableWithinVisibleSlots(lootable, lootContainer, srcGrid, ignoreSlots, ignoredSlots, startBottomRight);
        }

        if (IsDroneLootable(lootable))
        {
            NormalizeDroneLootableStorage(lootable);
        }

        CaptureBackpackPageLocks(srcGrid);
        var size = lootable.GetContainerSize();
        var layoutSlots = Math.Max(1, size.x * size.y);
        var maxSlots = GetLootableConfiguredMaxSlots(lootable);
        var items = EnsureLootableItemArray(lootable, layoutSlots);
        if (items is null || items.Length <= 0 || maxSlots <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        maxSlots = Math.Min(maxSlots, items.Length);
        var updatedBackpack = ItemStack.CreateArray(stacks.Length);
        for (var index = 0; index < stacks.Length; index++)
        {
            updatedBackpack[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
        }

        var allMoved = true;
        var changed = false;
        var indexToMove = startBottomRight ? updatedBackpack.Length - 1 : 0;

        while (startBottomRight ? indexToMove >= 0 : indexToMove < updatedBackpack.Length)
        {
            var stack = updatedBackpack[indexToMove];
            if (!BackpackSlotLockState.IsLocked(indexToMove) && stack is not null && !stack.IsEmpty())
            {
                if (TryAddWholeItemWithinLootableSlots(lootable, maxSlots, stack))
                {
                    updatedBackpack[indexToMove] = ItemStack.Empty.Clone();
                    changed = true;
                }
                else
                {
                    allMoved = false;
                }
            }

            indexToMove += startBottomRight ? -1 : 1;
        }

        if (changed)
        {
            xui!.PlayerInventory.SetBackpackItemStacks(updatedBackpack);
            MarkLootableModifiedWithoutUiRefresh(lootable);
        }

        var refreshedItems = GetLootableItemArray(lootable) ?? lootable.items;
        if (refreshedItems is not null)
        {
            RefreshLootContainerVisibleSlots(lootContainer, refreshedItems, maxSlots);
        }

        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static bool GetBackpackMoveAllStartBottomRight(bool requested)
    {
        return AdaptiveBackpackRuntime.ActiveLayoutIsSmx && requested;
    }

    private static void CaptureBackpackPageLocks(XUiC_ItemStackGrid? srcGrid)
    {
        try
        {
            var controllers = srcGrid?.GetItemStackControllers();
            if (controllers is null || controllers.Length <= 0)
            {
                return;
            }

            var currentPage = AdaptiveBackpackRuntime.ActiveLayoutIsSmx
                ? SmxBackpackPagingPatches.CurrentPage
                : BackpackPageInputPatches.CurrentPage;
            BackpackSlotLockState.CaptureVisibleLocks(controllers, currentPage);
        }
        catch
        {
            // Lock capture is a safety enhancement for paged backpacks; never block vanilla transfer flow if it fails.
        }
    }

    private static ValueTuple<bool, bool> MoveAllFromLootableWithinVisibleSlots(
        ITileEntityLootable lootable,
        XUiC_LootContainer lootContainer,
        XUi? xui,
        IInventory dstInventory,
        bool startBottomRight)
    {
        if (IsDroneLootable(lootable))
        {
            startBottomRight = false;
        }

        var size = lootable.GetContainerSize();
        var layoutSlots = Math.Max(1, size.x * size.y);
        var maxSlots = GetLootableConfiguredMaxSlots(lootable);
        var items = EnsureLootableItemArray(lootable, layoutSlots);
        if (items is null || items.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        maxSlots = Math.Min(maxSlots, items.Length);
        var sourceSlots = items.Length;

        var allMoved = true;
        var changed = false;
        var index = startBottomRight ? sourceSlots - 1 : 0;

        while (startBottomRight ? index >= 0 : index < sourceSlots)
        {
            var stack = items[index];
            if (stack is not null && !stack.IsEmpty())
            {
                var moving = stack.Clone();
                var accepted = TryAddStackToFullBackpack(xui, moving);
                if (!accepted)
                {
                    accepted = dstInventory.AddItem(moving);
                }

                if (accepted || moving.count <= 0)
                {
                    items[index] = ItemStack.Empty.Clone();
                    changed = true;
                }
                else if (moving.count != stack.count)
                {
                    items[index] = moving.Clone();
                    changed = true;
                    allMoved = false;
                }
                else
                {
                    allMoved = false;
                }
            }

            index += startBottomRight ? -1 : 1;
        }

        if (changed)
        {
            MarkLootableModifiedWithoutUiRefresh(lootable);
        }

        RefreshLootContainerVisibleSlots(lootContainer, items, maxSlots);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static ValueTuple<bool, bool> MoveAllFromVehicleToBackpack(
        EntityVehicle vehicle,
        XUiC_BagContainer container,
        XUi? xui,
        IInventory dstInventory,
        bool startBottomRight)
    {
        var maxSlots = GetMaxSlots(vehicle);
        var items = GetBagItems(vehicle.bag);
        if (maxSlots <= 0 || items is null || items.Length <= 0)
        {
            return new ValueTuple<bool, bool>(false, false);
        }

        maxSlots = Math.Min(maxSlots, items.Length);
        var allMoved = true;
        var changed = false;
        var index = startBottomRight ? maxSlots - 1 : 0;

        while (startBottomRight ? index >= 0 : index < maxSlots)
        {
            var stack = items[index];
            if (stack is not null && !stack.IsEmpty())
            {
                var moving = stack.Clone();
                var accepted = TryAddStackToFullBackpack(xui, moving);
                if (!accepted)
                {
                    accepted = dstInventory.AddItem(moving);
                }

                if (accepted || moving.count <= 0)
                {
                    items[index] = ItemStack.Empty.Clone();
                    changed = true;
                }
                else if (moving.count != stack.count)
                {
                    items[index] = moving.Clone();
                    changed = true;
                    allMoved = false;
                }
                else
                {
                    allMoved = false;
                }
            }

            index += startBottomRight ? -1 : 1;
        }

        if (changed)
        {
            vehicle.SetBagModified();
            vehicle.bag?.onBackpackChanged();
        }

        RefreshVehicleContainer(container);
        return new ValueTuple<bool, bool>(allMoved, changed);
    }

    private static bool TryAddStackToFullBackpack(XUi? xui, ItemStack moving)
    {
        try
        {
            if (xui?.PlayerInventory is null || moving is null || moving.IsEmpty())
            {
                return false;
            }

            var stacks = xui.PlayerInventory.GetBackpackItemStacks();
            if (stacks is null || stacks.Length <= 0)
            {
                return false;
            }

            var simulated = ItemStack.CreateArray(stacks.Length);
            for (var index = 0; index < stacks.Length; index++)
            {
                simulated[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
            }

            var working = moving.Clone();
            TryAddItemToArray(simulated, simulated.Length, working);
            if (working.count == moving.count)
            {
                return false;
            }

            xui.PlayerInventory.SetBackpackItemStacks(simulated);
            moving.count = working.count;
            return working.count <= 0;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Full backpack add failed, falling back to vanilla inventory add: {exception.Message}");
            return false;
        }
    }

    private static void ClearPlayerSourceSlot(XUiC_ItemStack source)
    {
        try
        {
            var xui = source.xui;
            var slot = source.SlotNumber;

            if (xui?.PlayerInventory is not null && source.StackLocation == XUiC_ItemStack.StackLocationTypes.Backpack)
            {
                var stacks = xui.PlayerInventory.GetBackpackItemStacks();
                if (stacks is not null && slot >= 0 && slot < stacks.Length)
                {
                    stacks[slot] = ItemStack.Empty.Clone();
                    xui.PlayerInventory.SetBackpackItemStacks(stacks);
                }
            }
            else if (xui?.PlayerInventory is not null && source.StackLocation == XUiC_ItemStack.StackLocationTypes.ToolBelt)
            {
                var stacks = xui.PlayerInventory.GetToolbeltItemStacks();
                if (stacks is not null && slot >= 0 && slot < stacks.Length)
                {
                    stacks[slot] = ItemStack.Empty.Clone();
                    xui.PlayerInventory.SetToolbeltItemStacks(stacks);
                }
            }

            source.ItemStack = ItemStack.Empty.Clone();
            source.ForceSetItemStack(ItemStack.Empty.Clone());
            source.IsDirty = true;
            source.ViewComponent?.SetDirty();
            xui?.GetChildByType<XUiC_Backpack>()?.windowGroup?.Controller?.SetAllChildrenDirty();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Clearing source slot after guarded transfer failed: {exception.Message}");
        }
    }

    private static void ClearVehicleSourceSlot(EntityVehicle vehicle, int slot)
    {
        try
        {
            var items = GetBagItems(vehicle.bag);
            if (items is null || slot < 0 || slot >= items.Length)
            {
                return;
            }

            items[slot] = ItemStack.Empty.Clone();
            vehicle.SetBagModified();
            vehicle.bag?.onBackpackChanged();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Clearing vehicle source slot failed: {exception.Message}");
        }
    }

    private static bool TryReturnWholeStackToFullBackpack(XUi? xui, ItemStack moving)
    {
        try
        {
            if (xui?.PlayerInventory is null || moving is null || moving.IsEmpty())
            {
                return false;
            }

            var stacks = xui.PlayerInventory.GetBackpackItemStacks();
            if (stacks is null || stacks.Length <= 0)
            {
                return false;
            }

            var simulated = ItemStack.CreateArray(stacks.Length);
            for (var index = 0; index < stacks.Length; index++)
            {
                simulated[index] = stacks[index] != null ? stacks[index].Clone() : ItemStack.Empty.Clone();
            }

            var working = moving.Clone();
            TryAddItemToArray(simulated, simulated.Length, working);
            if (working.count > 0)
            {
                return false;
            }

            xui.PlayerInventory.SetBackpackItemStacks(simulated);
            moving.count = 0;
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Whole overflow stack return failed: {exception.Message}");
            return false;
        }
    }

    private static ItemStack[]? EnsureLootableItemArray(ITileEntityLootable lootable, int desiredSlots)
    {
        try
        {
            var current = GetLootableItemArray(lootable);
            if (current is null)
            {
                current = lootable.items;
            }

            if (current is null)
            {
                return null;
            }

            if (current.Length >= desiredSlots)
            {
                return current;
            }

            var expanded = ItemStack.CreateArray(desiredSlots);
            for (var index = 0; index < current.Length; index++)
            {
                expanded[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            SetLootableItemArray(lootable, expanded);
            return expanded;
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Loot/drone storage expansion failed: {exception}");
            return GetLootableItemArray(lootable) ?? lootable.items;
        }
    }

    private static ItemStack[]? GetLootableItemArray(ITileEntityLootable lootable)
    {
        return lootable.items;
    }

    private static void SetLootableItemArray(ITileEntityLootable lootable, ItemStack[] items)
    {
        lootable.items = items;
    }

    private static void MarkLootableModifiedWithoutUiRefresh(ITileEntityLootable lootable)
    {
        suppressLootContainerChanged = true;
        try
        {
            lootable.SetModified();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot/drone SetModified failed during guarded MoveAll: {exception.Message}");
        }
        finally
        {
            suppressLootContainerChanged = false;
        }
    }

    private static void RefreshLootContainerVisibleSlots(XUiC_LootContainer lootContainer, ItemStack[] items, int maxSlots)
    {
        try
        {
            ItemStackGridItemsField?.SetValue(lootContainer, items);
            var controllers = lootContainer.GetItemStackControllers();
            if (controllers is not null)
            {
                var limit = Math.Min(controllers.Length, items.Length);
                for (var index = 0; index < limit; index++)
                {
                    var controller = controllers[index];
                    if (controller is null)
                    {
                        continue;
                    }

                    if (index >= maxSlots && IsItemStackEmpty(items[index]))
                    {
                        controller.ForceSetItemStack(ItemStack.Empty.Clone());
                        controller.AttributeLock = false;
                        controller.ViewComponent.IsVisible = false;
                        continue;
                    }

                    controller.AttributeLock = false;
                    controller.ViewComponent.IsVisible = true;
                    controller.ForceSetItemStack(items[index] != null ? items[index].Clone() : ItemStack.Empty.Clone());
                }
            }

            lootContainer.RefreshBindings();
            HideLootContainerOverflowControllers(lootContainer, maxSlots);
            lootContainer.IsDirty = true;
            lootContainer.windowGroup?.Controller?.SetAllChildrenDirty();
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Loot/drone guarded UI refresh failed: {exception.Message}");
        }
    }

    private static void HideLootContainerOverflowControllers(XUiC_LootContainer lootContainer, int maxSlots)
    {
        var controllers = lootContainer.GetItemStackControllers();
        if (controllers is null)
        {
            return;
        }

        var lootable = GetLootContainerLocalTileEntity(lootContainer);
        var items = lootable is null ? null : GetLootableItemArray(lootable) ?? lootable.items;

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller?.ViewComponent is null)
            {
                continue;
            }

            if (index >= maxSlots)
            {
                if (items is not null && index < items.Length && !IsItemStackEmpty(items[index]))
                {
                    controller.AttributeLock = false;
                    controller.ViewComponent.IsVisible = true;
                    controller.IsDirty = true;
                    continue;
                }

                controller.AttributeLock = false;
                controller.ViewComponent.IsVisible = false;
                controller.IsDirty = true;
            }
        }
    }

    internal static bool TryGetSmxLootVisibleSlotCount(XUiC_LootContainer? lootContainer, out int visibleSlots)
    {
        visibleSlots = 0;
        if (!AdaptiveBackpackRuntime.ActiveLayoutIsSmx || lootContainer is null)
        {
            return false;
        }

        var lootable = GetLootContainerLocalTileEntity(lootContainer);
        if (lootable is null || IsDeathBackpackLootable(lootable))
        {
            return false;
        }

        var size = lootable.GetContainerSize();
        var layoutSlots = Math.Max(1, size.x * size.y);
        visibleSlots = GetLootableConfiguredMaxSlots(lootable);
        return visibleSlots < layoutSlots;
    }

    internal static void RefreshSmxLootOverflowVisibility(XUiC_LootContainer lootContainer)
    {
        if (!TryGetSmxLootVisibleSlotCount(lootContainer, out var visibleSlots))
        {
            return;
        }

        lootContainer.RefreshBindings();
        HideLootContainerOverflowControllers(lootContainer, visibleSlots);
    }

    internal static void HideSmxLootOverflowItemStack(XUiC_ItemStack itemStack)
    {
        var lootContainer = itemStack.GetParentByType<XUiC_LootContainer>();
        if (!TryGetSmxLootVisibleSlotCount(lootContainer, out var visibleSlots) ||
            itemStack.SlotNumber < visibleSlots ||
            itemStack.ViewComponent is null)
        {
            return;
        }

        var lootable = GetLootContainerLocalTileEntity(lootContainer!);
        var items = lootable is null ? null : GetLootableItemArray(lootable) ?? lootable.items;
        var hasRecoverableItem = items is not null &&
                                 itemStack.SlotNumber < items.Length &&
                                 !IsItemStackEmpty(items[itemStack.SlotNumber]);

        itemStack.AttributeLock = false;
        itemStack.ViewComponent.IsVisible = hasRecoverableItem;
        itemStack.IsDirty = true;
    }

    private static bool TryAddItemWithinLootableSlots(ITileEntityLootable lootable, int maxSlots, ItemStack itemStack)
    {
        var items = EnsureLootableItemArray(lootable, maxSlots);
        if (items is null || maxSlots <= 0 || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        var working = itemStack.Clone();
        var limit = Math.Min(maxSlots, items.Length);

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

            var added = working.Clone();
            items[index] = added;
            working.count = 0;
        }

        itemStack.count = working.count;
        var addedAll = working.count <= 0;
        if (!addedAll)
        {
        }

        return addedAll;
    }

    private static bool TryAddWholeItemWithinLootableSlots(ITileEntityLootable lootable, int maxSlots, ItemStack itemStack)
    {
        var items = EnsureLootableItemArray(lootable, maxSlots);
        if (items is null || maxSlots <= 0 || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        var limit = Math.Min(maxSlots, items.Length);
        var simulated = ItemStack.CreateArray(items.Length);
        for (var index = 0; index < items.Length; index++)
        {
            simulated[index] = items[index] != null ? items[index].Clone() : ItemStack.Empty.Clone();
        }

        var working = itemStack.Clone();
        if (!TryAddItemToArray(simulated, limit, working) || working.count > 0)
        {
            return false;
        }

        for (var index = 0; index < limit; index++)
        {
            items[index] = simulated[index] != null ? simulated[index].Clone() : ItemStack.Empty.Clone();
        }

        return true;
    }

    private static bool CanFitWholeItemWithinLootableSlots(ITileEntityLootable lootable, int maxSlots, ItemStack itemStack)
    {
        var items = EnsureLootableItemArray(lootable, maxSlots);
        if (items is null || maxSlots <= 0 || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        var limit = Math.Min(maxSlots, items.Length);
        var simulated = ItemStack.CreateArray(items.Length);
        for (var index = 0; index < items.Length; index++)
        {
            simulated[index] = items[index] != null ? items[index].Clone() : ItemStack.Empty.Clone();
        }

        var working = itemStack.Clone();
        return TryAddItemToArray(simulated, limit, working) && working.count <= 0;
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

    private static bool TryAddWholeItemWithinVisibleVehicleSlots(EntityVehicle? vehicle, ItemStack itemStack)
    {
        var maxSlots = GetMaxSlots(vehicle);
        var bag = vehicle?.bag;
        var current = GetBagItems(bag);

        if (maxSlots <= 0 || bag is null || current is null || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        if (current.Length < maxSlots)
        {
            var expanded = ItemStack.CreateArray(maxSlots);
            for (var index = 0; index < current.Length; index++)
            {
                expanded[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            current = expanded;
            SetBagItems(bag, current);
        }

        var limit = Math.Min(maxSlots, current.Length);
        var simulated = ItemStack.CreateArray(current.Length);
        for (var index = 0; index < current.Length; index++)
        {
            simulated[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        var working = itemStack.Clone();
        if (!TryAddItemToArray(simulated, limit, working) || working.count > 0)
        {
            return false;
        }

        for (var index = 0; index < limit; index++)
        {
            current[index] = simulated[index] != null ? simulated[index].Clone() : ItemStack.Empty.Clone();
        }

        vehicle?.SetBagModified();
        bag.onBackpackChanged();
        return true;
    }

    private static bool TryAddWholeItemWithinDroneSlots(EntityDrone? drone, ItemStack itemStack)
    {
        var bag = drone?.bag;
        var current = GetBagItems(bag);
        var maxSlots = GetDroneLayoutSlotCount();

        if (maxSlots <= 0 || bag is null || current is null || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        if (current.Length < maxSlots)
        {
            var expanded = ItemStack.CreateArray(maxSlots);
            for (var index = 0; index < current.Length; index++)
            {
                expanded[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            current = expanded;
            SetBagItems(bag, current);
        }

        var limit = Math.Min(maxSlots, current.Length);
        var simulated = ItemStack.CreateArray(current.Length);
        for (var index = 0; index < current.Length; index++)
        {
            simulated[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        var working = itemStack.Clone();
        if (!TryAddItemToArray(simulated, limit, working) || working.count > 0)
        {
            return false;
        }

        for (var index = 0; index < limit; index++)
        {
            current[index] = simulated[index] != null ? simulated[index].Clone() : ItemStack.Empty.Clone();
        }

        bag.onBackpackChanged();
        return true;
    }

    private static bool CanFitWholeItemWithinVisibleVehicleSlots(EntityVehicle? vehicle, ItemStack itemStack)
    {
        var maxSlots = GetMaxSlots(vehicle);
        var current = GetBagItems(vehicle?.bag);

        if (maxSlots <= 0 || current is null || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        var simulationLength = Math.Max(current.Length, maxSlots);
        var simulated = ItemStack.CreateArray(simulationLength);
        for (var index = 0; index < current.Length; index++)
        {
            simulated[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
        }

        var working = itemStack.Clone();
        return TryAddItemToArray(simulated, Math.Min(maxSlots, simulated.Length), working) && working.count <= 0;
    }

    private static void RefreshVehicleContainer(XUiC_BagContainer? container)
    {
        try
        {
            if (container is null || refreshingSlots)
            {
                return;
            }

            var visible = GetVisibleVehicleItems(ResolveCurrentVehicle(container.xui));
            if (visible.Length <= 0)
            {
                return;
            }

            refreshingSlots = true;
            try
            {
                ItemStackGridItemsField?.SetValue(container, visible);
                RefreshBagContainerVisibleSlots(container, visible, XUiC_ItemStack.StackLocationTypes.Vehicle);
                container.RefreshBindings();
                container.IsDirty = true;
                container.ViewComponent?.SetDirty();
                container.windowGroup?.Controller?.SetAllChildrenDirty();
            }
            finally
            {
                refreshingSlots = false;
            }
        }
        catch (Exception exception)
        {
            refreshingSlots = false;
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle UI refresh failed: {exception}");
        }
    }

    private static void RefreshDroneBagContainer(XUiC_BagContainer? container, EntityDrone? drone)
    {
        try
        {
            if (container is null || drone?.bag is null || refreshingSlots)
            {
                return;
            }

            NormalizeDroneEntityStorage(drone);
            var items = GetBagItems(drone.bag);
            if (items is null || items.Length <= 0)
            {
                return;
            }

            refreshingSlots = true;
            try
            {
                ItemStackGridItemsField?.SetValue(container, items);
                RefreshBagContainerVisibleSlots(container, items, XUiC_ItemStack.StackLocationTypes.LootContainer);
                container.IsDirty = true;
                container.ViewComponent?.SetDirty();
                container.windowGroup?.Controller?.SetAllChildrenDirty();
            }
            finally
            {
                refreshingSlots = false;
            }
        }
        catch (Exception exception)
        {
            refreshingSlots = false;
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Drone UI refresh failed: {exception}");
        }
    }

    private static void RefreshBagContainerVisibleSlots(XUiC_BagContainer container, ItemStack[] visible, XUiC_ItemStack.StackLocationTypes stackLocation)
    {
        var controllers = container.GetItemStackControllers();
        if (controllers is null)
        {
            for (var index = 0; index < visible.Length; index++)
            {
                container.SetItemInSlot(index, visible[index] != null ? visible[index].Clone() : ItemStack.Empty.Clone());
            }

            return;
        }

        for (var index = 0; index < controllers.Length; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            var visibleSlot = index < visible.Length;
            controller.SlotNumber = index;
            controller.StackLocation = stackLocation;
            controller.AttributeLock = false;

            if (visibleSlot)
            {
                controller.ForceSetItemStack(visible[index] != null ? visible[index].Clone() : ItemStack.Empty.Clone());
                controller.ViewComponent.IsVisible = true;
                controller.ViewComponent.Enabled = true;
                controller.ViewComponent.UiTransform?.gameObject?.SetActive(true);
            }
            else
            {
                controller.ForceSetItemStack(ItemStack.Empty.Clone());
                controller.ViewComponent.IsVisible = false;
                controller.ViewComponent.Enabled = false;
            }

            controller.IsDirty = true;
            controller.ViewComponent?.SetDirty();
        }
    }

    private static bool TryAddItemWithinVisibleVehicleSlots(EntityVehicle? vehicle, ItemStack itemStack)
    {
        var maxSlots = GetMaxSlots(vehicle);
        var bag = vehicle?.bag;
        var current = GetBagItems(bag);

        if (maxSlots <= 0 || bag is null || current is null || itemStack is null || itemStack.IsEmpty())
        {
            return false;
        }

        if (current.Length < maxSlots)
        {
            var expanded = ItemStack.CreateArray(maxSlots);
            for (var index = 0; index < current.Length; index++)
            {
                expanded[index] = current[index] != null ? current[index].Clone() : ItemStack.Empty.Clone();
            }

            current = expanded;
            SetBagItems(bag, current);
        }

        var working = itemStack.Clone();
        var limit = Math.Min(maxSlots, current.Length);

        for (var index = 0; index < limit && working.count > 0; index++)
        {
            var slot = current[index];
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
        }

        for (var index = 0; index < limit && working.count > 0; index++)
        {
            var slot = current[index];
            if (slot is not null && !slot.IsEmpty())
            {
                continue;
            }

            current[index] = working.Clone();
            working.count = 0;
        }

        itemStack.count = working.count;
        vehicle?.SetBagModified();

        var addedAll = working.count <= 0;
        if (!addedAll)
        {
        }

        return addedAll;
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "HandleBagSlotChangedEvent")]
    [HarmonyPrefix]
    private static bool XUiC_BagContainer_HandleBagSlotChangedEvent_Prefix(XUiC_BagContainer __instance, int _slotNumber, ItemStack _stack)
    {
        try
        {
            var maxSlots = GetMaxSlots(ResolveCurrentVehicle(__instance?.xui));
            if (maxSlots > 0 && _slotNumber >= maxSlots)
            {
                Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Blocked vehicle slot write outside capacity. slot={_slotNumber}, max={maxSlots}.");
                return false;
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle slot guard failed: {exception}");
        }

        return true;
    }

    [HarmonyPatch(typeof(XUiC_BagContainer), "OnOpen")]
    [HarmonyPostfix]
    private static void XUiC_BagContainer_OnOpen_Postfix(XUiC_BagContainer __instance)
    {
        try
        {
            RefreshVehicleContainer(__instance);
        }
        catch (Exception exception)
        {
            refreshingSlots = false;
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Vehicle OnOpen refresh failed: {exception}");
        }
    }
}
