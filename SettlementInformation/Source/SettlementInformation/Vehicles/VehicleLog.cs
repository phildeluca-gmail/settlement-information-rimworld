using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace SettlementInformation.Vehicles
{
    // Vehicle state log, si-architecture section 11, ordered built 2026-12-05 (Q138).
    // Line writer, location helper and the running tallies for damage, repair,
    // cargo and boarding. Only the player's vehicles are logged. Every line goes
    // to SettlementInformation.log only. Vehicle Framework is read
    // by reflection only; no VF type is named at compile time.
    public static class VehicleLog
    {
        private const string Tag = "[SettlementInformation] Vehicle log: ";
        public const int FlushInterval = 300;   // game ticks; 5 s at normal speed (Q138.5)
        private const int BoardLinesPerTick = 6;

        public class Tally
        {
            public Pawn Vehicle;
            public int Hits;
            public float DamageTotal;
            public string LastInstigator;
            public string LastDamageDef;
            public float DamageStartPct = -1f;
            public int Heals;
            public float HealTotal;
            public float HealStartPct = -1f;
            public Dictionary<ThingDef, int> Added = new Dictionary<ThingDef, int>();
            public Dictionary<ThingDef, int> Removed = new Dictionary<ThingDef, int>();
            public int BoardTick = -1;
            public bool BoardDirectionIn;
            public int BoardCount;
            public int BoardOverflow;
        }

        private static readonly Dictionary<Pawn, Tally> tallies = new Dictionary<Pawn, Tally>();
        private static readonly List<Pawn> scratch = new List<Pawn>();
        private static readonly HashSet<string> warned = new HashSet<string>();

        // reflection members, resolved once by VehicleLogPatches
        public static Type VehicleType;
        public static Type AerialType;
        public static FieldInfo StatHandlerField;     // VehiclePawn.statHandler
        public static PropertyInfo HealthPercentProp; // VehicleStatHandler.HealthPercent
        public static FieldInfo AerialVehicleField;   // AerialVehicleInFlight.vehicle
        public static PropertyInfo CaravanVehicles;   // VehicleCaravan.VehiclesListForReading
        public static PropertyInfo AllPawnsAboardProp; // VehiclePawn.AllPawnsAboard (List<Pawn>)

        public static System.Collections.IList PawnsAboard(object vehicle)
        {
            return AllPawnsAboardProp != null ? AllPawnsAboardProp.GetValue(vehicle, null) as System.Collections.IList : null;
        }

        public static bool Enabled
        {
            get
            {
                // not while a save loads: vehicles spawning then are the baseline's job
                return VehicleType != null && Current.ProgramState == ProgramState.Playing
                    && Scribe.mode == LoadSaveMode.Inactive && Find.TickManager != null;
            }
        }

        public static bool IsVehicle(object o)
        {
            return o != null && VehicleType != null && VehicleType.IsInstanceOfType(o);
        }

        public static bool IsPlayerVehicle(object o)
        {
            Pawn p = o as Pawn;
            return p != null && IsVehicle(p) && p.Faction != null && p.Faction == Faction.OfPlayer;
        }

        public static void Clear()
        {
            tallies.Clear();
        }

        public static int Tick
        {
            get { return Find.TickManager != null ? Find.TickManager.TicksGame : 0; }
        }

        // One event line to Player.log and the file. 'details' may be null.
        public static void Event(string eventName, Pawn v, string details)
        {
            Write(Describe(eventName, v, details));
        }

        public static string Describe(string eventName, Pawn v, string details)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(eventName).Append(" '").Append(v != null ? v.LabelShort : "(none)").Append("' (id ")
              .Append(v != null ? v.ThingID : "-").Append(") tick ").Append(Tick).Append(", ").Append(Where(v));
            if (!string.IsNullOrEmpty(details))
            {
                sb.Append("; ").Append(details);
            }
            sb.Append('.');
            return sb.ToString();
        }

        public static void Write(string text)
        {
            // Routine lines go to SettlementInformation.log only (order 161.1b, 2026-12-06).
            FileMessage(text);
        }

        // Once per key, so a broken patch cannot flood the log.
        public static void Warn(string key, Exception e)
        {
            if (warned.Add(key))
            {
                Log.Warning("[SettlementInformation] Vehicle log patch '" + key + "' failed once, further failures are silent: " + e);
            }
        }

        public static string Where(Pawn v)
        {
            try
            {
                if (v == null)
                {
                    return "nowhere";
                }
                if (v.Spawned)
                {
                    return "on map " + v.Map.uniqueID + " (tile " + v.Map.Tile + ") at " + v.Position;
                }
                Caravan c = CaravanUtility.GetCaravan(v);
                if (c != null)
                {
                    return "in caravan '" + c.LabelCap + "' (tile " + c.Tile + ")";
                }
                WorldObject aerial = AerialOf(v);
                if (aerial != null)
                {
                    return "aerial in flight (tile " + aerial.Tile + ")";
                }
                if (Find.WorldPawns != null && Find.WorldPawns.Contains(v))
                {
                    return "in worldPawns " + (v.Dead || v.Destroyed ? "dead" : "alive");
                }
                return "nowhere known" + (v.Destroyed ? " (destroyed)" : "");
            }
            catch (Exception e)
            {
                Warn("Where", e);
                return "location unknown";
            }
        }

        private static WorldObject AerialOf(Pawn v)
        {
            if (AerialType == null || AerialVehicleField == null || Find.WorldObjects == null)
            {
                return null;
            }
            List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
            for (int i = 0; i < all.Count; i++)
            {
                if (AerialType.IsInstanceOfType(all[i]) && AerialVehicleField.GetValue(all[i]) == v)
                {
                    return all[i];
                }
            }
            return null;
        }

        public static float HealthPercent(Pawn v)
        {
            try
            {
                object handler = StatHandlerField != null ? StatHandlerField.GetValue(v) : null;
                if (handler != null && HealthPercentProp != null)
                {
                    return (float)HealthPercentProp.GetValue(handler, null);
                }
            }
            catch (Exception e)
            {
                Warn("HealthPercent", e);
            }
            return -1f;
        }

        // First few frames above the Harmony wrapper, so a kill or destroy names its caller (Q138.2).
        public static string Caller()
        {
            try
            {
                StackFrame[] frames = new StackTrace(false).GetFrames();
                StringBuilder sb = new StringBuilder();
                int n = 0;
                for (int i = 0; frames != null && i < frames.Length && n < 5; i++)
                {
                    MethodBase m = frames[i].GetMethod();
                    Type t = m != null ? m.DeclaringType : null;
                    string tn = t != null ? t.FullName : "";
                    if (m == null || tn.StartsWith("SettlementInformation") || tn.StartsWith("HarmonyLib")
                        || tn.StartsWith("System.Diagnostics") || m.Name.StartsWith("DMD") || tn.StartsWith("MonoMod"))
                    {
                        continue;
                    }
                    if (n > 0)
                    {
                        sb.Append(" < ");
                    }
                    sb.Append(t != null ? t.Name : "?").Append('.').Append(m.Name);
                    n++;
                }
                return sb.ToString();
            }
            catch (Exception)
            {
                return "caller unknown";
            }
        }

        // ---- tallies ----

        public static Tally TallyFor(Pawn v)
        {
            Tally t;
            if (!tallies.TryGetValue(v, out t))
            {
                t = new Tally { Vehicle = v };
                tallies[v] = t;
            }
            return t;
        }

        public static void AddCargo(Pawn v, Thing thing, int count, bool added)
        {
            if (thing == null || count <= 0)
            {
                return;
            }
            Dictionary<ThingDef, int> d = added ? TallyFor(v).Added : TallyFor(v).Removed;
            int cur;
            d.TryGetValue(thing.def, out cur);
            d[thing.def] = cur + count;
        }

        // Boarding: up to six pawns per vehicle per tick get their own line, the rest are counted into the next flush.
        public static void Boarding(Pawn v, Pawn who, bool boarding)
        {
            Tally t = TallyFor(v);
            int now = Tick;
            if (t.BoardTick != now || t.BoardDirectionIn != boarding)
            {
                FlushVehicle(v);
                t = TallyFor(v);
                t.BoardTick = now;
                t.BoardDirectionIn = boarding;
                t.BoardCount = 0;
            }
            t.BoardCount++;
            if (t.BoardCount <= BoardLinesPerTick)
            {
                Event(boarding ? "boarded" : "disembarked", v, (boarding ? "pawn '" : "pawn '") + (who != null ? who.LabelShort : "?") + "'");
            }
            else
            {
                t.BoardOverflow++;
            }
        }

        public static void FlushAll()
        {
            if (tallies.Count == 0)
            {
                return;
            }
            scratch.Clear();
            scratch.AddRange(tallies.Keys);
            for (int i = 0; i < scratch.Count; i++)
            {
                FlushVehicle(scratch[i]);
            }
            scratch.Clear();
        }

        public static void FlushVehicle(Pawn v)
        {
            Tally t;
            if (v == null || !tallies.TryGetValue(v, out t))
            {
                return;
            }
            tallies.Remove(v);
            try
            {
                if (t.Hits > 0)
                {
                    float now = HealthPercent(v);
                    Event("damaged", v, t.Hits + " hits, " + t.DamageTotal.ToString("F1") + " damage, health " + Pct(t.DamageStartPct)
                        + " to " + Pct(now) + ", last '" + t.LastDamageDef + "' from " + t.LastInstigator);
                }
                if (t.Heals > 0)
                {
                    Event("repaired", v, t.Heals + " heals, " + t.HealTotal.ToString("F1") + " restored, health " + Pct(t.HealStartPct)
                        + " to " + Pct(HealthPercent(v)));
                }
                if (t.Added.Count > 0 || t.Removed.Count > 0)
                {
                    string net = v.inventory != null && v.inventory.innerContainer != null ? "; " + v.inventory.innerContainer.Count + " stacks now" : "";
                    Event("cargo changed", v, "+ " + List(t.Added) + " / - " + List(t.Removed) + net);
                }
                if (t.BoardOverflow > 0)
                {
                    Event(t.BoardDirectionIn ? "boarded" : "disembarked", v, t.BoardOverflow + " more pawns on tick " + t.BoardTick + " (" + t.BoardCount + " in all)");
                }
            }
            catch (Exception e)
            {
                Warn("Flush", e);
            }
        }

        private static string Pct(float f)
        {
            return f < 0f ? "?" : (f * 100f).ToString("F0") + "%";
        }

        private static string List(Dictionary<ThingDef, int> d)
        {
            if (d.Count == 0)
            {
                return "none";
            }
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<ThingDef, int> kv in d)
            {
                if (sb.Length > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(kv.Value).Append(' ').Append(kv.Key.defName);
            }
            return sb.ToString();
        }

        // ---- SettlementInformation.log, same pattern as BotBuddies.log ----
        // Previous session kept as SettlementInformation-prev.log, flushed per line, never throws;
        // if the file cannot open the line is dropped.
        private static readonly object fileLock = new object();
        private static StreamWriter writer;
        private static bool tried;

        private static void FileMessage(string text)
        {
            lock (fileLock)
            {
                try
                {
                    if (!tried)
                    {
                        tried = true;
                        string folder = GenFilePaths.SaveDataFolderPath;
                        string path = Path.Combine(folder, "SettlementInformation.log");
                        string prev = Path.Combine(folder, "SettlementInformation-prev.log");
                        try
                        {
                            if (File.Exists(path))
                            {
                                if (File.Exists(prev))
                                {
                                    File.Delete(prev);
                                }
                                File.Move(path, prev);
                            }
                        }
                        catch (Exception e)
                        {
                            Log.Warning("[SettlementInformation] could not keep SettlementInformation-prev.log, overwriting: " + e.Message);
                        }
                        // ReadWrite|Delete sharing so the log watcher's short opens never collide with this held handle.
                        FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                        writer.WriteLine("=== Settlement Information - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
                    }
                    if (writer != null)
                    {
                        writer.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + text);
                    }
                }
                catch (Exception e)
                {
                    try
                    {
                        if (writer != null)
                        {
                            writer.Dispose();
                        }
                    }
                    catch (Exception)
                    {
                    }
                    writer = null;
                    Log.Warning("[SettlementInformation] could not write SettlementInformation.log, file lines are dropped: " + e.Message);
                }
            }
        }
    }
}
