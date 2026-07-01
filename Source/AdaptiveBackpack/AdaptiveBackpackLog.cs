using System;
using UnityEngine;

namespace Paddy.AdaptiveBackpack;

internal static class AdaptiveBackpackLog
{
    private static bool debugEnabled;

    public static void Configure(bool enableDebugLogs)
    {
        debugEnabled = enableDebugLogs;
    }

    public static void Info(string message)
    {
        if (debugEnabled)
        {
            Status(message);
        }
    }

    public static void Status(string message) => Debug.Log((object)$"[PaddyAdaptiveBackpack] {message}");
    public static void Warn(string message) => Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] {message}");
    public static void Error(string message, Exception exception) => Debug.LogError((object)$"[PaddyAdaptiveBackpack] {message} {exception}");
}
