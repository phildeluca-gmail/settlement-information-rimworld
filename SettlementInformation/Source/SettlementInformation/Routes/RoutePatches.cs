using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace SettlementInformation.Routes
{
    // The one approved Harmony patch of the routes feature (Q208.6-A): a postfix on
    // Caravan.GetGizmos that adds the "Follow route" button. Vehicle Framework's
    // VehicleCaravan.GetGizmos calls base.GetGizmos() and then drops every gizmo that is a
    // Command with an icon, so the button is a Command whose icon field stays null and which
    // draws its own picture in DrawIcon; that passes the filter. Applied by hand after startup.
    public static class RoutePatches
    {
        public static void Apply()
        {
            try
            {
                MethodInfo target = AccessTools.DeclaredMethod(typeof(Caravan), "GetGizmos");
                if (target == null)
                {
                    Log.Warning("[SettlementInformation] Routes: Caravan.GetGizmos not found, no Follow route button.");
                    return;
                }
                var harmony = new Harmony("phildeluca.settlementinformation.routes");
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(RoutePatches), "GetGizmos_Post"));
                Log.Message("[SettlementInformation] Routes: Follow route button patched into Caravan.GetGizmos.");
            }
            catch (Exception e)
            {
                Log.Warning("[SettlementInformation] Routes: patch failed: " + e.Message);
            }
        }

        public static IEnumerable<Gizmo> GetGizmos_Post(IEnumerable<Gizmo> __result, Caravan __instance)
        {
            foreach (Gizmo g in __result)
            {
                yield return g;
            }
            if (__instance.IsPlayerControlled && RouteComponent.Instance != null)
            {
                yield return new RouteGizmo(__instance);
            }
        }
    }

    public class RouteGizmo : Command_Action
    {
        public RouteGizmo(Caravan caravan)
        {
            RouteComponent comp = RouteComponent.Instance;
            RouteRun run = comp.FindRun(caravan.ID);
            if (run == null)
            {
                defaultLabel = "Follow route";
                defaultDesc = "Make this caravan travel through the points of a saved route, in order.";
            }
            else
            {
                defaultLabel = run.Waiting ? "Route: continue" : "Route: " + run.RouteName;
                defaultDesc = "This caravan is following route " + run.RouteName + ", point " + (run.Next + 1) + " of " + run.Tiles.Count + ".";
            }
            string unavailable = CaravanPath.Unavailable(caravan);
            if (unavailable != null)
            {
                Disable(unavailable);
            }
            else if (run == null && comp.Routes.Count == 0)
            {
                Disable("No routes saved. Open the world map, press Routes, then New route.");
            }
            alsoClickIfOtherInGroupClicked = false;
            action = () => RouteComponent.Instance.OpenFollowMenu(caravan);
        }

        // icon stays null on purpose (see RoutePatches); draw the picture here
        public override void DrawIcon(Rect rect, Material buttonMat, GizmoRenderParms parms)
        {
            Widgets.DrawTextureFitted(rect, RouteComponent.RouteTex, 0.85f);
        }
    }
}
