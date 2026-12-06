using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace SettlementInformation.Vehicles
{
    // Harmony patches for the vehicle state log, si-architecture section 11.
    // Applied by hand after startup, never PatchAll, so a missing Vehicle Framework
    // means no patches and no error. Vehicle Framework types are resolved by name;
    // patch methods take object / __args so nothing names a VF type.
    // Every VF member below was checked by reflection on Vehicles.dll 1.5
    // (workshop 3014915404), 2026-12-05. Each patch applied is one log line,
    // each not found is one warning.
    public static class VehicleLogPatches
    {
        private static readonly BindingFlags Decl = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static Harmony harmony;
        private static int applied;
        private static int missing;
        // set while Pawn.SetFaction runs so the SetFactionDirect it calls is not logged twice
        private static int inSetFaction;

        public static void Apply()
        {
            Type vehicle = AccessTools.TypeByName("Vehicles.VehiclePawn");
            if (vehicle == null)
            {
                Log.Message("[SettlementInformation] Vehicle log: Vehicle Framework not found, no vehicle patches applied.");
                return;
            }
            VehicleLog.VehicleType = vehicle;
            VehicleLog.AerialType = AccessTools.TypeByName("Vehicles.AerialVehicleInFlight");
            VehicleLog.StatHandlerField = AccessTools.Field(vehicle, "statHandler");
            if (VehicleLog.StatHandlerField != null)
            {
                VehicleLog.HealthPercentProp = AccessTools.Property(VehicleLog.StatHandlerField.FieldType, "HealthPercent");
            }
            if (VehicleLog.AerialType != null)
            {
                VehicleLog.AerialVehicleField = AccessTools.Field(VehicleLog.AerialType, "vehicle");
            }
            Type caravan = AccessTools.TypeByName("Vehicles.VehicleCaravan");
            if (caravan != null)
            {
                VehicleLog.CaravanVehicles = AccessTools.Property(caravan, "VehiclesListForReading");
            }

            VehicleLog.AllPawnsAboardProp = AccessTools.Property(vehicle, "AllPawnsAboard");

            harmony = new Harmony("phildeluca.settlementinformation.vehiclelog");

            // 1 appears on / leaves a map
            P(vehicle, "SpawnSetup", 2, null, "SpawnSetup_Post");
            P(vehicle, "DeSpawn", 1, "DeSpawn_Pre", null);
            // 2 caravans and flight
            P(AccessTools.TypeByName("Vehicles.CaravanHelper"), "MakeVehicleCaravan", 4, null, "MakeCaravan_Post");
            P(caravan, "PostRemove", 0, "CaravanRemoved_Pre", null);
            P(VehicleLog.AerialType, "Create", 2, null, "Launch_Post");
            P(VehicleLog.AerialType, "LandAtTile", 1, "Land_Pre", null);
            P(VehicleLog.AerialType, "InitiateCrashEvent", 2, "Crash_Pre", null);
            // 3 killed, destroyed, world pawns, discarded
            // Kill(DamageInfo?, Hediff) only forwards to this three-argument Kill (IL read
            // 2026-12-05), so patching both logged every kill twice.
            P(vehicle, "Kill", 3, "Kill_Pre", null);
            P(vehicle, "Destroy", 1, "Destroy_Pre", null);
            P(typeof(WorldPawns), "PassToWorld", 2, "PassToWorld_Pre", null);
            P(typeof(WorldPawns), "Notify_PawnDestroyed", 1, "WorldDestroyed_Pre", null);
            P(typeof(Pawn), "Discard", 1, "Discard_Pre", null);
            // 4 faction (owner change, row 4c, is not built: Q138.4 unanswered)
            P(typeof(Pawn), "SetFaction", 2, "SetFaction_Pre", null, "SetFaction_Fin");
            P(typeof(Thing), "SetFactionDirect", 1, "SetFactionDirect_Pre", null);
            // 5 boarding
            P(vehicle, "Notify_Boarded", 2, null, "Boarded_Post");
            P(vehicle, "Notify_BoardedCaravan", 2, "BoardedCaravan_Pre", null);
            // DisembarkPawn always ends in RemovePawn, so only RemovePawn is patched
            // (patching both logged every disembark twice).
            P(vehicle, "RemovePawn", 1, "Disembark_Pre", null);
            P(vehicle, "DisembarkAll", 0, "DisembarkAll_Pre", null);
            // 6 cargo, Vehicle Framework's own methods only (Q138.3). The one-argument
            // AddOrTransfer calls the three-argument one, so only that is patched.
            P(vehicle, "AddOrTransfer", 3, null, "CargoAdd_Post");
            P(vehicle, "TakeFromInventory", 1, "CargoTake1_Pre", null);
            P(vehicle, "TakeFromInventory", 2, "CargoTake2_Pre", null);
            // 7 damage and repair
            P(AccessTools.TypeByName("Vehicles.VehicleStatHandler"), "ApplyDamage", 2, "Damage_Pre", null);
            P(AccessTools.TypeByName("Vehicles.VehicleComponent"), "HealComponent", 1, "Heal_Pre", null);

            Log.Message("[SettlementInformation] Vehicle log: " + applied + " patches applied, " + missing + " not found.");
        }

        // Finds the method declared on 'type' with this name and parameter count and patches it.
        private static void P(Type type, string name, int paramCount, string prefix, string postfix, string finalizer = null)
        {
            MethodInfo target = null;
            if (type != null)
            {
                foreach (MethodInfo m in type.GetMethods(Decl))
                {
                    if (m.Name == name && m.GetParameters().Length == paramCount && !m.IsAbstract)
                    {
                        target = m;
                        break;
                    }
                }
            }
            if (target == null)
            {
                missing++;
                Log.Warning("[SettlementInformation] Vehicle log: patch target not found: " + (type != null ? type.FullName : "(type missing)") + "." + name + "/" + paramCount);
                return;
            }
            try
            {
                harmony.Patch(target, H(prefix), H(postfix), null, H(finalizer));
                applied++;
            }
            catch (Exception e)
            {
                missing++;
                Log.Warning("[SettlementInformation] Vehicle log: patching " + type.FullName + "." + name + " failed: " + e.Message);
            }
        }

        private static HarmonyMethod H(string name)
        {
            return name == null ? null : new HarmonyMethod(typeof(VehicleLogPatches).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ---- 1 map ----

        // VehiclePawn.SpawnSetup(Map, bool): a vehicle of ours is on a map.
        private static void SpawnSetup_Post(object __instance)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.Event("appeared on map", (Pawn)__instance, null);
                }
            }
            catch (Exception e) { VehicleLog.Warn("SpawnSetup", e); }
        }

        // VehiclePawn.DeSpawn(DestroyMode): prefix, because Map is null afterwards.
        private static void DeSpawn_Pre(object __instance, object[] __args)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    Pawn v = (Pawn)__instance;
                    VehicleLog.FlushVehicle(v);
                    VehicleLog.Event("left map", v, "mode " + __args[0]);
                }
            }
            catch (Exception e) { VehicleLog.Warn("DeSpawn", e); }
        }

        // ---- 2 caravans and flight ----

        // CaravanHelper.MakeVehicleCaravan: a vehicle caravan was formed or rebuilt.
        private static void MakeCaravan_Post(object __result)
        {
            try
            {
                if (!VehicleLog.Enabled || __result == null)
                {
                    return;
                }
                foreach (Pawn v in VehiclesOf(__result))
                {
                    if (VehicleLog.IsPlayerVehicle(v))
                    {
                        VehicleLog.Event("joined caravan", v, null);
                    }
                }
            }
            catch (Exception e) { VehicleLog.Warn("MakeCaravan", e); }
        }

        // VehicleCaravan.PostRemove: the caravan object is going away.
        private static void CaravanRemoved_Pre(object __instance)
        {
            try
            {
                if (!VehicleLog.Enabled)
                {
                    return;
                }
                foreach (Pawn v in VehiclesOf(__instance))
                {
                    if (VehicleLog.IsPlayerVehicle(v))
                    {
                        VehicleLog.Event("caravan removed", v, "caravan '" + ((Caravan)__instance).LabelCap + "'");
                    }
                }
            }
            catch (Exception e) { VehicleLog.Warn("CaravanRemoved", e); }
        }

        // AerialVehicleInFlight.Create(VehiclePawn, int): a launch.
        private static void Launch_Post(object[] __args)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__args[0]))
                {
                    VehicleLog.Event("launched", (Pawn)__args[0], "from tile " + __args[1]);
                }
            }
            catch (Exception e) { VehicleLog.Warn("Launch", e); }
        }

        // AerialVehicleInFlight.LandAtTile(int): prefix so the flight object still exists.
        private static void Land_Pre(object __instance, object[] __args)
        {
            try
            {
                Pawn v = AerialPawn(__instance);
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(v))
                {
                    VehicleLog.Event("landing", v, "at tile " + __args[0]);
                }
            }
            catch (Exception e) { VehicleLog.Warn("Land", e); }
        }

        // AerialVehicleInFlight.InitiateCrashEvent(WorldObject, string[]): a crash in flight.
        private static void Crash_Pre(object __instance, object[] __args)
        {
            try
            {
                Pawn v = AerialPawn(__instance);
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(v))
                {
                    string[] reasons = __args[1] as string[];
                    VehicleLog.Event("crashed in flight", v, "culprit " + __args[0] + ", reasons " + (reasons != null ? string.Join("/", reasons) : "none"));
                }
            }
            catch (Exception e) { VehicleLog.Warn("Crash", e); }
        }

        // ---- 3 killed, destroyed, world pawns ----

        // VehiclePawn.Kill (both overloads).
        private static void Kill_Pre(object __instance, object[] __args)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    Pawn v = (Pawn)__instance;
                    VehicleLog.FlushVehicle(v);
                    VehicleLog.Event("kill called", v, "args " + string.Join(", ", Array.ConvertAll(__args, a => a == null ? "null" : a.ToString())) + "; spawned " + v.Spawned + "; caller " + VehicleLog.Caller());
                }
            }
            catch (Exception e) { VehicleLog.Warn("Kill", e); }
        }

        // VehiclePawn.Destroy(DestroyMode).
        private static void Destroy_Pre(object __instance, object[] __args)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    Pawn v = (Pawn)__instance;
                    VehicleLog.FlushVehicle(v);
                    VehicleLog.Event("destroy called", v, "mode " + __args[0] + "; spawned " + v.Spawned + "; caller " + VehicleLog.Caller());
                }
            }
            catch (Exception e) { VehicleLog.Warn("Destroy", e); }
        }

        // WorldPawns.PassToWorld(Pawn, PawnDiscardDecideMode): the vehicle is handed to the world-pawn list.
        private static void PassToWorld_Pre(Pawn pawn, PawnDiscardDecideMode discardMode)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(pawn))
                {
                    VehicleLog.Event("passed to world pawns", pawn, "decide mode " + discardMode + ", dead " + pawn.Dead + ", destroyed " + pawn.Destroyed + "; caller " + VehicleLog.Caller());
                }
            }
            catch (Exception e) { VehicleLog.Warn("PassToWorld", e); }
        }

        // WorldPawns.Notify_PawnDestroyed(Pawn): a destroyed vehicle is filed in the world-pawn list.
        private static void WorldDestroyed_Pre(Pawn p)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(p))
                {
                    VehicleLog.Event("world pawns notified of destruction", p, "dead " + p.Dead + ", destroyed " + p.Destroyed + "; caller " + VehicleLog.Caller());
                }
            }
            catch (Exception e) { VehicleLog.Warn("WorldDestroyed", e); }
        }

        // Pawn.Discard(bool): the pawn is thrown away for good.
        private static void Discard_Pre(Pawn __instance, bool silentlyRemoveReferences)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.Event("discarded", __instance, "silent " + silentlyRemoveReferences + "; caller " + VehicleLog.Caller());
                }
            }
            catch (Exception e) { VehicleLog.Warn("Discard", e); }
        }

        // ---- 4 faction ----

        // Pawn.SetFaction(Faction, Pawn): only a change to or from the player's faction is logged.
        private static void SetFaction_Pre(Pawn __instance, Faction newFaction)
        {
            inSetFaction++;
            try
            {
                LogFaction(__instance, newFaction, "SetFaction");
            }
            catch (Exception e) { VehicleLog.Warn("SetFaction", e); }
        }

        private static void SetFaction_Fin()
        {
            if (inSetFaction > 0)
            {
                inSetFaction--;
            }
        }

        // Thing.SetFactionDirect(Faction): the route that skips SetFaction.
        private static void SetFactionDirect_Pre(Thing __instance, Faction newFaction)
        {
            try
            {
                if (inSetFaction == 0 && __instance is Pawn)
                {
                    LogFaction((Pawn)__instance, newFaction, "SetFactionDirect");
                }
            }
            catch (Exception e) { VehicleLog.Warn("SetFactionDirect", e); }
        }

        private static void LogFaction(Pawn p, Faction newFaction, string via)
        {
            if (!VehicleLog.Enabled || !VehicleLog.IsVehicle(p))
            {
                return;
            }
            Faction old = p.Faction;
            Faction player = Faction.OfPlayer;
            if (old == newFaction || (old != player && newFaction != player))
            {
                return;
            }
            VehicleLog.Event("faction changed", p, (old != null ? old.Name : "none") + " to " + (newFaction != null ? newFaction.Name : "none") + " via " + via + "; caller " + VehicleLog.Caller());
        }

        // ---- 5 boarding ----

        // VehiclePawn.Notify_Boarded(Pawn, Map): returns true when the pawn boarded.
        private static void Boarded_Post(object __instance, object[] __args, bool __result)
        {
            try
            {
                if (__result && VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.Boarding((Pawn)__instance, __args[0] as Pawn, true);
                }
            }
            catch (Exception e) { VehicleLog.Warn("Boarded", e); }
        }

        // VehiclePawn.Notify_BoardedCaravan(Pawn, ThingOwner): returns void and refuses a
        // pawn that is not a world pawn, so that same test is made here first.
        private static void BoardedCaravan_Pre(object __instance, object[] __args)
        {
            try
            {
                Pawn who = __args[0] as Pawn;
                if (VehicleLog.Enabled && who != null && who.IsWorldPawn() && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.Boarding((Pawn)__instance, who, true);
                }
            }
            catch (Exception e) { VehicleLog.Warn("BoardedCaravan", e); }
        }

        // VehiclePawn.RemovePawn (reached by DisembarkPawn, DisembarkAll on a map, RemoveAllPawns
        // and banishing).
        private static void Disembark_Pre(object __instance, object[] __args)
        {
            try
            {
                Pawn who = __args[0] as Pawn;
                if (VehicleLog.Enabled && who != null && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.Boarding((Pawn)__instance, who, false);
                }
            }
            catch (Exception e) { VehicleLog.Warn("Disembark", e); }
        }

        // VehiclePawn.DisembarkAll(): in a caravan it moves pawns without RemovePawn, so it gets its own line
        // (on a map it calls DisembarkPawn per pawn, which RemovePawn already logs).
        private static void DisembarkAll_Pre(object __instance)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    Pawn v = (Pawn)__instance;
                    IList list = VehicleLog.PawnsAboard(__instance);
                    VehicleLog.Event("disembark all", v, (list != null ? list.Count.ToString() : "?") + " pawns aboard");
                }
            }
            catch (Exception e) { VehicleLog.Warn("DisembarkAll", e); }
        }

        // ---- 6 cargo ----

        // VehiclePawn.AddOrTransfer(Thing, int, Pawn): returns the count actually added.
        // With a holder pawn the thing goes to that pawn's carry tracker, not the vehicle's cargo.
        private static void CargoAdd_Post(object __instance, object[] __args, int __result)
        {
            try
            {
                if (VehicleLog.Enabled && __args[2] == null && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.AddCargo((Pawn)__instance, __args[0] as Thing, __result, true);
                }
            }
            catch (Exception e) { VehicleLog.Warn("CargoAdd", e); }
        }

        // VehiclePawn.TakeFromInventory(Thing): takes the whole stack.
        private static void CargoTake1_Pre(object __instance, object[] __args)
        {
            try
            {
                Thing t = __args[0] as Thing;
                if (VehicleLog.Enabled && t != null && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.AddCargo((Pawn)__instance, t, t.stackCount, false);
                }
            }
            catch (Exception e) { VehicleLog.Warn("CargoTake1", e); }
        }

        // VehiclePawn.TakeFromInventory(Thing, int).
        private static void CargoTake2_Pre(object __instance, object[] __args)
        {
            try
            {
                if (VehicleLog.Enabled && VehicleLog.IsPlayerVehicle(__instance))
                {
                    VehicleLog.AddCargo((Pawn)__instance, __args[0] as Thing, (int)__args[1], false);
                }
            }
            catch (Exception e) { VehicleLog.Warn("CargoTake2", e); }
        }

        // ---- 7 damage and repair: tallied, one line per flush ----

        // VehicleStatHandler.ApplyDamage(DamageInfo, IntVec2): every hit; tallied, never one line per hit.
        private static void Damage_Pre(object __instance, object[] __args)
        {
            try
            {
                if (!VehicleLog.Enabled)
                {
                    return;
                }
                Pawn v = HandlerVehicle(__instance);
                if (!VehicleLog.IsPlayerVehicle(v))
                {
                    return;
                }
                DamageInfo d = (DamageInfo)__args[0];
                VehicleLog.Tally t = VehicleLog.TallyFor(v);
                if (t.Hits == 0)
                {
                    t.DamageStartPct = VehicleLog.HealthPercent(v);
                }
                t.Hits++;
                t.DamageTotal += d.Amount;
                t.LastDamageDef = d.Def != null ? d.Def.defName : "?";
                t.LastInstigator = d.Instigator != null ? d.Instigator.LabelShort : "none";
            }
            catch (Exception e) { VehicleLog.Warn("Damage", e); }
        }

        // VehicleComponent.HealComponent(float): repair work; tallied.
        private static void Heal_Pre(object __instance, float __0)
        {
            try
            {
                if (!VehicleLog.Enabled)
                {
                    return;
                }
                if (componentVehicleField == null) { componentVehicleField = AccessTools.Field(__instance.GetType(), "vehicle"); }
                FieldInfo f = componentVehicleField;
                Pawn v = f != null ? f.GetValue(__instance) as Pawn : null;
                if (!VehicleLog.IsPlayerVehicle(v))
                {
                    return;
                }
                VehicleLog.Tally t = VehicleLog.TallyFor(v);
                if (t.Heals == 0)
                {
                    t.HealStartPct = VehicleLog.HealthPercent(v);
                }
                t.Heals++;
                t.HealTotal += __0;
            }
            catch (Exception e) { VehicleLog.Warn("Heal", e); }
        }

        // ---- helpers ----

        private static FieldInfo handlerVehicleField;
        private static FieldInfo componentVehicleField;

        private static Pawn HandlerVehicle(object handler)
        {
            if (handlerVehicleField == null)
            {
                handlerVehicleField = AccessTools.Field(handler.GetType(), "vehicle");
            }
            return handlerVehicleField != null ? handlerVehicleField.GetValue(handler) as Pawn : null;
        }

        private static Pawn AerialPawn(object aerial)
        {
            return VehicleLog.AerialVehicleField != null ? VehicleLog.AerialVehicleField.GetValue(aerial) as Pawn : null;
        }

        private static IEnumerable VehiclesOf(object caravan)
        {
            if (VehicleLog.CaravanVehicles == null)
            {
                return new object[0];
            }
            IEnumerable list = VehicleLog.CaravanVehicles.GetValue(caravan, null) as IEnumerable;
            return list ?? new object[0];
        }
    }
}
