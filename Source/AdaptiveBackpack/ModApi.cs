using System;
using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack;

public sealed class ModApi : IModApi
{
    private static Harmony? harmony;

    public void InitMod(Mod modInstance)
    {
        try
        {
            Runtime.BackpackUiXmlAutoApply.LoadAndApply();
            AdaptiveBackpackRuntime.Initialize();

            if (harmony is null)
            {
                harmony = new Harmony("paddy.adaptivebackpack");
                harmony.PatchAll(typeof(ModApi).Assembly);
            }
        }
        catch (Exception exception)
        {
            Debug.LogError((object)$"[PaddyAdaptiveBackpack] Init failed: {exception}");
        }
    }
}
