using HarmonyLib;
using UnityEngine;

namespace Paddy.AdaptiveBackpack.Runtime;

internal static class VehicleWaypointVisibilityPatches
{
    [HarmonyPatch(typeof(WaypointCollection), nameof(WaypointCollection.UpdateEntityVehicleWayPoint))]
    [HarmonyPostfix]
    private static void WaypointCollection_UpdateEntityVehicleWayPoint_Postfix(WaypointCollection __instance, EntityVehicle vehicle)
    {
        try
        {
            ForceVehicleWaypointVisible(__instance, vehicle);
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning((object)$"[PaddyAdaptiveBackpack] Vehicle waypoint visibility fix failed: {exception.Message}");
        }
    }

    private static void ForceVehicleWaypointVisible(WaypointCollection? waypoints, EntityVehicle? vehicle)
    {
        if (waypoints is null || vehicle is null || !vehicle.LocalPlayerIsOwner())
        {
            return;
        }

        var waypoint = waypoints.GetLastKnownPositionWaypoint(vehicle.entityId);
        if (waypoint is null || waypoint.lastKnownPositionEntityType != eLastKnownPositionEntityType.Vehicle)
        {
            return;
        }

        waypoint.hiddenOnMap = false;
        waypoint.icon = vehicle.GetMapIcon();
        waypoint.pos = World.worldToBlockPos(vehicle.position);

        if (waypoint.navObject is not null)
        {
            waypoint.navObject.hiddenOnMap = false;
            waypoint.navObject.OverrideSpriteName = vehicle.GetMapIcon();
            waypoint.navObject.TrackedPosition = vehicle.position;
        }
    }
}
