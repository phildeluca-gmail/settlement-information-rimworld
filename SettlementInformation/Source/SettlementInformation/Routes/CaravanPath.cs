using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace SettlementInformation.Routes
{
    // One way to start, read and stop a caravan's travel, for vanilla caravans and
    // Vehicle Framework vehicle caravans (si-architecture 16.2).
    // A vehicle caravan moves with its own follower in the field "vehiclePather"; the
    // base class's "pather" is never ticked for it. Vehicle Framework is reached by
    // reflection only, nothing here names a VF type at compile time. Members were read
    // from Vehicles.dll 1.5 (Workshop 3014915404) on 2026-12-21.
    internal static class CaravanPath
    {
        private class Accessor
        {
            public bool Vanilla;
            public FieldInfo PatherField;
            public MethodInfo Start;
            public PropertyInfo Moving;
            public PropertyInfo Destination;
            public PropertyInfo Action;
            public PropertyInfo Aerial;
            public bool Supported;
        }

        private static readonly Dictionary<Type, Accessor> cache = new Dictionary<Type, Accessor>();

        private static Accessor For(Caravan c)
        {
            Type t = c.GetType();
            Accessor a;
            if (cache.TryGetValue(t, out a))
            {
                return a;
            }
            a = new Accessor();
            FieldInfo f = t == typeof(Caravan) ? null : AccessTools.Field(t, "vehiclePather");
            if (f == null)
            {
                a.Vanilla = true;
                a.Supported = true;
            }
            else
            {
                a.PatherField = f;
                Type pt = f.FieldType;
                a.Start = AccessTools.Method(pt, "StartPath", new[] { typeof(int), typeof(CaravanArrivalAction), typeof(bool), typeof(bool) });
                a.Moving = AccessTools.Property(pt, "Moving");
                a.Destination = AccessTools.Property(pt, "Destination");
                a.Action = AccessTools.Property(pt, "ArrivalAction");
                a.Aerial = AccessTools.Property(t, "AerialVehicle");
                a.Supported = a.Start != null && a.Moving != null && a.Destination != null && a.Action != null;
                if (!a.Supported)
                {
                    Log.Warning("[SettlementInformation] Routes: the vehicle caravan type " + t.FullName + " has no recognised path follower; routes are unavailable for it.");
                }
            }
            cache[t] = a;
            return a;
        }

        // Why routes cannot be used with this caravan, or null when they can.
        public static string Unavailable(Caravan c)
        {
            if (!c.IsPlayerControlled)
            {
                return "Not a caravan you control.";
            }
            Accessor a = For(c);
            if (!a.Supported)
            {
                return "This vehicle caravan type is not recognised.";
            }
            if (a.Aerial != null)
            {
                object v = a.Aerial.GetValue(c, null);
                if (v is bool && (bool)v)
                {
                    return "Aircraft are not supported.";
                }
            }
            return null;
        }

        public static bool Moving(Caravan c)
        {
            Accessor a = For(c);
            if (a.Vanilla)
            {
                return c.pather.Moving;
            }
            return (bool)a.Moving.GetValue(a.PatherField.GetValue(c), null);
        }

        public static int Destination(Caravan c)
        {
            Accessor a = For(c);
            if (a.Vanilla)
            {
                return c.pather.Destination;
            }
            return (int)a.Destination.GetValue(a.PatherField.GetValue(c), null);
        }

        public static CaravanArrivalAction Action(Caravan c)
        {
            Accessor a = For(c);
            if (a.Vanilla)
            {
                return c.pather.ArrivalAction;
            }
            return a.Action.GetValue(a.PatherField.GetValue(c), null) as CaravanArrivalAction;
        }

        // false: the follower refused (unreachable, impassable); it has already stopped the caravan.
        public static bool StartPath(Caravan c, int tile, CaravanArrivalAction action, bool resetPause = true)
        {
            Accessor a = For(c);
            if (a.Vanilla)
            {
                return c.pather.StartPath(tile, action, false, resetPause);
            }
            return (bool)a.Start.Invoke(a.PatherField.GetValue(c), new object[] { tile, action, false, resetPause });
        }
    }
}
