using System.Collections;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace SettlementInformation.Vehicles
{
    // Drives the vehicle state log, si-architecture section 11. Every 300 game ticks
    // it flushes the damage, repair, cargo and boarding tallies (one integer test per
    // tick, nothing allocated when the tally is empty), and once per game load it
    // writes one baseline line per player vehicle.
    public class VehicleLogComponent : GameComponent
    {
        public VehicleLogComponent(Game game)
        {
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % VehicleLog.FlushInterval == 0)
            {
                VehicleLog.FlushAll();
            }
        }

        // flush before a save is written so no tally is lost to a quit
        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                VehicleLog.FlushAll();
            }
        }

        // Runs after a save loads or a new game starts: all maps, caravans and the world-pawn list exist.
        public override void FinalizeInit()
        {
            VehicleLog.Clear();
            if (VehicleLog.VehicleType == null)
            {
                return;
            }
            try
            {
                Baseline();
            }
            catch (System.Exception e)
            {
                VehicleLog.Warn("Baseline", e);
            }
        }

        private static void Baseline()
        {
            HashSet<Pawn> seen = new HashSet<Pawn>();
            int count = 0;
            foreach (Map map in Find.Maps)
            {
                List<Pawn> pawns = map.mapPawns.AllPawns;
                for (int i = 0; i < pawns.Count; i++)
                {
                    count += Emit(pawns[i], seen);
                }
            }
            foreach (Caravan c in Find.WorldObjects.Caravans)
            {
                List<Pawn> pawns = c.PawnsListForReading;
                for (int i = 0; i < pawns.Count; i++)
                {
                    count += Emit(pawns[i], seen);
                }
            }
            if (VehicleLog.AerialType != null && VehicleLog.AerialVehicleField != null)
            {
                List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
                for (int i = 0; i < all.Count; i++)
                {
                    if (VehicleLog.AerialType.IsInstanceOfType(all[i]))
                    {
                        count += Emit(VehicleLog.AerialVehicleField.GetValue(all[i]) as Pawn, seen);
                    }
                }
            }
            foreach (Pawn p in Find.WorldPawns.AllPawnsAliveOrDead)
            {
                count += Emit(p, seen);
            }
            VehicleLog.Write("baseline at load: " + count + " player vehicles, tick " + VehicleLog.Tick + ".");
        }

        private static int Emit(Pawn p, HashSet<Pawn> seen)
        {
            if (p == null || !VehicleLog.IsPlayerVehicle(p) || !seen.Add(p))
            {
                return 0;
            }
            float pct = VehicleLog.HealthPercent(p);
            VehicleLog.Write(VehicleLog.Describe("baseline", p, "health " + (pct < 0f ? "?" : (pct * 100f).ToString("F0") + "%")
                + ", " + (p.inventory != null && p.inventory.innerContainer != null ? p.inventory.innerContainer.Count : 0) + " cargo stacks"
                + ", dead " + p.Dead + ", destroyed " + p.Destroyed));
            return 1;
        }
    }
}
