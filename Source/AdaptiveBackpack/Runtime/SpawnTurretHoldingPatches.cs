using System;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

internal static class SpawnTurretHoldingPatches
{
    private static bool loggedMissingPreview;

    [HarmonyPatch(typeof(ItemActionSpawnTurret), nameof(ItemActionSpawnTurret.StartHolding))]
    [HarmonyFinalizer]
    private static Exception? ItemActionSpawnTurret_StartHolding_Finalizer(Exception? __exception, ItemActionData _actionData)
    {
        if (__exception is not ArgumentException argumentException ||
            argumentException.Message?.IndexOf("instantiate is null", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return __exception;
        }

        if (_actionData is ItemActionSpawnTurret.ItemActionDataSpawnTurret data)
        {
            ClearPreview(data);
        }

        LogMissingPreviewOnce();
        return null;
    }

    private static void ClearPreview(ItemActionSpawnTurret.ItemActionDataSpawnTurret data)
    {
        if (data.TurretPreviewT is not null)
        {
            UnityEngine.Object.DestroyImmediate(data.TurretPreviewT.gameObject);
            data.TurretPreviewT = null;
        }
    }

    private static void LogMissingPreviewOnce()
    {
        if (loggedMissingPreview)
        {
            return;
        }

        loggedMissingPreview = true;
        Debug.LogWarning((object)"[PaddyAdaptiveBackpack] Suppressed missing held-item preview mesh for ItemActionSpawnTurret.");
    }
}
