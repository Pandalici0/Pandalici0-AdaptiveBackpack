using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Paddy.AdaptiveBackpack.Runtime;

[HarmonyPatch(typeof(XUiC_BackpackWindow), "OnOpen")]
internal static class CompatibilityMessagePatches
{
    private static bool shown;

    [HarmonyPostfix]
    private static void OnOpen_Postfix(XUiC_BackpackWindow __instance)
    {
        if (shown || AdaptiveBackpackRuntime.Settings?.Paging.CompatibilityMessage != true)
        {
            return;
        }

        shown = true;
        var message = BuildMessage();
        if (!TryShowTooltip(__instance.xui, message))
        {
            AdaptiveBackpackLog.Info(message);
        }
    }

    private static string BuildMessage()
    {
        var settings = AdaptiveBackpackRuntime.Settings;
        var ui = AdaptiveBackpackRuntime.ActiveLayoutIsSmx ? "SMX/Quartz" : AdaptiveBackpackRuntime.ActiveLayoutName;
        var slots = settings is null ? "unknown" : settings.Backpack.TotalSlots.ToString();
        return $"Paddy Adaptive Backpack: {ui} detected, backpack {slots} slots.";
    }

    private static bool TryShowTooltip(XUi? xui, string message)
    {
        try
        {
            var player = xui?.playerUI?.entityPlayer;
            if (player is null)
            {
                return false;
            }

            var methods = typeof(GameManager)
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(candidate =>
                {
                    if (!string.Equals(candidate.Name, "ShowTooltip", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    var parameters = candidate.GetParameters();
                    return parameters.Length >= 2 &&
                           parameters.Any(parameter => parameter.ParameterType == typeof(string)) &&
                           parameters.Any(parameter => parameter.ParameterType.IsInstanceOfType(player));
                })
                .ToList();
            var method = methods.FirstOrDefault(candidate => candidate.GetParameters().Length == 2) ?? methods.FirstOrDefault();

            if (method is null)
            {
                return false;
            }

            var parameters = method.GetParameters();
            var args = new object?[parameters.Length];
            for (var index = 0; index < parameters.Length; index++)
            {
                var parameterType = parameters[index].ParameterType;
                if (parameterType == typeof(string))
                {
                    args[index] = message;
                }
                else if (parameterType.IsInstanceOfType(player))
                {
                    args[index] = player;
                }
                else if (parameterType.IsValueType)
                {
                    args[index] = Activator.CreateInstance(parameterType);
                }
            }

            var target = method.IsStatic ? null : GameManager.Instance;
            method.Invoke(target, args);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
