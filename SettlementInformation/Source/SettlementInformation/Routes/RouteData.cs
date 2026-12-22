using System.Collections.Generic;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace SettlementInformation.Routes
{
    // Saved data for world map markers and routes (si-architecture section 16).
    // Plain IExposable classes held by RouteComponent; no WorldObject, no def,
    // so removing the mod leaves one unknown GameComponent class in the save and nothing else.

    // A named tile on the world map.
    public class WorldMarker : IExposable
    {
        public int Id;
        public int Tile;
        public string Name;

        // Not saved. Cached so drawing never searches the world grid or measures text per frame.
        public Vector3 Center;
        public bool CenterValid;
        public Vector2 NameSize;
        public bool NameSizeValid;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Id, "id", 0);
            Scribe_Values.Look(ref Tile, "tile", -1);
            Scribe_Values.Look(ref Name, "name");
        }

        public void SetName(string name)
        {
            Name = name;
            NameSizeValid = false;
        }
    }

    // A named, ordered list of marker ids. Any caravan can follow it.
    public class WorldRoute : IExposable
    {
        public int Id;
        public string Name;
        public List<int> MarkerIds = new List<int>();
        // true: a caravan stops at each point and waits for "Continue route"; false: carries on at once
        public bool StopAtPoints;

        public void ExposeData()
        {
            Scribe_Values.Look(ref Id, "id", 0);
            Scribe_Values.Look(ref Name, "name");
            Scribe_Values.Look(ref StopAtPoints, "stopAtPoints", false);
            Scribe_Collections.Look(ref MarkerIds, "markerIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && MarkerIds == null)
            {
                MarkerIds = new List<int>();
            }
        }
    }

    // One caravan's progress along a route. A copy of the route's points is taken at the start,
    // so editing a route never moves a caravan already on it.
    public class RouteRun : IExposable
    {
        public int CaravanId;
        public int RouteId;
        public string RouteName;
        public List<int> MarkerIds = new List<int>();
        public List<int> Tiles = new List<int>();
        // index in Tiles of the point the caravan is heading to (or waiting to leave for)
        public int Next;
        public bool StopAtPoints;
        // stopped at a point, waiting for the player's "Continue route"
        public bool Waiting;

        public void ExposeData()
        {
            Scribe_Values.Look(ref CaravanId, "caravanId", -1);
            Scribe_Values.Look(ref RouteId, "routeId", 0);
            Scribe_Values.Look(ref RouteName, "routeName");
            Scribe_Values.Look(ref Next, "next", 0);
            Scribe_Values.Look(ref StopAtPoints, "stopAtPoints", false);
            Scribe_Values.Look(ref Waiting, "waiting", false);
            Scribe_Collections.Look(ref MarkerIds, "markerIds", LookMode.Value);
            Scribe_Collections.Look(ref Tiles, "tiles", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (MarkerIds == null) MarkerIds = new List<int>();
                if (Tiles == null) Tiles = new List<int>();
            }
        }
    }

    // Held by the caravan's path follower while it travels one leg. On arrival the game
    // calls Arrived after the follower has stopped, so starting the next leg here needs no patch.
    // Saved by the path follower (Scribe_Deep): parameterless constructor required.
    public class RouteArrivalAction : CaravanArrivalAction
    {
        private int caravanId = -1;
        private string routeName;
        private int pointNumber;
        private int total;

        public RouteArrivalAction()
        {
        }

        public RouteArrivalAction(int caravanId, string routeName, int pointNumber, int total)
        {
            this.caravanId = caravanId;
            this.routeName = routeName;
            this.pointNumber = pointNumber;
            this.total = total;
        }

        public int CaravanId { get { return caravanId; } }

        public override string Label { get { return "Follow route " + routeName; } }

        public override string ReportString
        {
            get { return "following route " + routeName + ", to point " + pointNumber + " of " + total; }
        }

        public override void Arrived(Caravan caravan)
        {
            RouteComponent comp = RouteComponent.Instance;
            if (comp != null)
            {
                comp.OnArrived(caravan, this);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref caravanId, "caravanId", -1);
            Scribe_Values.Look(ref routeName, "routeName");
            Scribe_Values.Look(ref pointNumber, "pointNumber", 0);
            Scribe_Values.Look(ref total, "total", 0);
        }
    }
}
