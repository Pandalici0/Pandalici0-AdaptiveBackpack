using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

internal static class BackpackSlotLockState
{
    private static bool[] locks = Array.Empty<bool>();
    private static bool loaded;

    public static void CaptureVisibleLocks(XUiC_ItemStack[]? controllers, int currentPage)
    {
        if (controllers is null || controllers.Length <= 0 || currentPage < 0)
        {
            return;
        }

        var visibleSlots = controllers.Length;
        var start = currentPage * visibleSlots;
        EnsureLength(start + visibleSlots);
        var changedAny = false;

        for (var index = 0; index < visibleSlots; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            SetLockedInternal(start + index, controller.UserLockedSlot || controller.StackLock, out var changed);
            changedAny |= changed;
        }

        if (changedAny)
        {
            Save();
        }
    }

    public static void ApplyVisibleLocks(XUiC_ItemStack[]? controllers, int currentPage, int maxSlotCount)
    {
        if (controllers is null || controllers.Length <= 0 || currentPage < 0)
        {
            return;
        }

        var visibleSlots = controllers.Length;
        var start = currentPage * visibleSlots;
        EnsureLength(start + visibleSlots);

        for (var index = 0; index < visibleSlots; index++)
        {
            var controller = controllers[index];
            if (controller is null)
            {
                continue;
            }

            var absoluteIndex = start + index;
            controller.UserLockedSlot = absoluteIndex < maxSlotCount && IsLocked(absoluteIndex);
        }
    }

    public static void SetLocked(int absoluteSlot, bool locked)
    {
        if (absoluteSlot < 0)
        {
            return;
        }

        EnsureLength(absoluteSlot + 1);
        if (SetLockedInternal(absoluteSlot, locked, out var changed) && changed)
        {
            Save();
        }
    }

    public static PackedBoolArray CreateIgnoredSlots(int length)
    {
        var ignored = new PackedBoolArray(Math.Max(0, length));
        var limit = Math.Min(length, locks.Length);
        for (var index = 0; index < limit; index++)
        {
            ignored[index] = locks[index];
        }

        return ignored;
    }

    public static PackedBoolArray CreatePageMask(int currentPage, int visibleSlots, int maxSlotCount)
    {
        var mask = new PackedBoolArray(Math.Max(0, visibleSlots));
        if (currentPage < 0 || visibleSlots <= 0)
        {
            return mask;
        }

        var start = currentPage * visibleSlots;
        EnsureLength(start + visibleSlots);
        for (var index = 0; index < visibleSlots; index++)
        {
            var absoluteIndex = start + index;
            mask[index] = absoluteIndex < maxSlotCount && IsLocked(absoluteIndex);
        }

        return mask;
    }

    public static void ApplyPageMask(PackedBoolArray? pageMask, int currentPage, int visibleSlots, int maxSlotCount)
    {
        if (pageMask is null || currentPage < 0 || visibleSlots <= 0)
        {
            return;
        }

        var start = currentPage * visibleSlots;
        EnsureLength(start + visibleSlots);
        var limit = Math.Min(visibleSlots, pageMask.Length);
        var changedAny = false;
        for (var index = 0; index < limit; index++)
        {
            var absoluteIndex = start + index;
            if (absoluteIndex < maxSlotCount)
            {
                SetLockedInternal(absoluteIndex, pageMask[index], out var changed);
                changedAny |= changed;
            }
        }

        if (changedAny)
        {
            Save();
        }
    }

    public static bool IsLocked(int absoluteSlot)
    {
        return absoluteSlot >= 0 && absoluteSlot < locks.Length && locks[absoluteSlot];
    }

    public static void EnsureLength(int length)
    {
        Load();

        if (length <= locks.Length)
        {
            return;
        }

        Array.Resize(ref locks, length);
    }

    public static void Load()
    {
        if (loaded)
        {
            return;
        }

        loaded = true;

        try
        {
            var path = GetStoragePath();
            MigrateLegacyStorage(path);
            if (!File.Exists(path))
            {
                return;
            }

            var text = File.ReadAllText(path).Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                locks = Array.Empty<bool>();
                return;
            }

            var indices = text
                .Split(new[] { ',', ';', '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : -1)
                .Where(index => index >= 0)
                .Distinct()
                .OrderBy(index => index)
                .ToArray();

            if (indices.Length <= 0)
            {
                locks = Array.Empty<bool>();
                return;
            }

            locks = new bool[indices[indices.Length - 1] + 1];
            foreach (var index in indices)
            {
                locks[index] = true;
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Could not load backpack slot locks: {exception.Message}");
        }
    }

    private static bool SetLockedInternal(int absoluteSlot, bool locked, out bool changed)
    {
        changed = false;
        if (absoluteSlot < 0)
        {
            return false;
        }

        EnsureLength(absoluteSlot + 1);
        if (locks[absoluteSlot] == locked)
        {
            return true;
        }

        locks[absoluteSlot] = locked;
        changed = true;
        return true;
    }

    private static void Save()
    {
        Load();

        try
        {
            var path = GetStoragePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");

            var lockedIndices = new List<string>();
            for (var index = 0; index < locks.Length; index++)
            {
                if (locks[index])
                {
                    lockedIndices.Add(index.ToString(CultureInfo.InvariantCulture));
                }
            }

            File.WriteAllText(path, string.Join(",", lockedIndices));
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Could not save backpack slot locks: {exception.Message}");
        }
    }

    private static string GetStoragePath()
    {
        var modRoot = Path.GetDirectoryName(typeof(BackpackSlotLockState).Assembly.Location) ?? ".";
        return Path.Combine(modRoot, "Config", "Persistent", "SlotLocks.dat");
    }

    private static void MigrateLegacyStorage(string newPath)
    {
        try
        {
            if (File.Exists(newPath))
            {
                return;
            }

            var modRoot = Path.GetDirectoryName(typeof(BackpackSlotLockState).Assembly.Location) ?? ".";
            var legacyPath = Path.Combine(modRoot, "Config", "BackpackSlotLocks.txt");
            if (!File.Exists(legacyPath))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(newPath) ?? ".");
            File.Copy(legacyPath, newPath, false);
        }
        catch (Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Could not migrate legacy backpack slot locks: {exception.Message}");
        }
    }
}
