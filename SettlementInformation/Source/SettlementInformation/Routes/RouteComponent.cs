using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace SettlementInformation.Routes
{
    // Markers, routes and each caravan's progress, saved with the game, plus the
    // world map controls (si-architecture section 16). GameComponentOnGUI runs before the
    // world interface draws, so vanilla windows and icons draw over ours; it also gets
    // events first, so a click or key we use never reaches the game underneath.
    public class RouteComponent : GameComponent
    {
        private enum Mode { None, Route, Markers }

        public static RouteComponent Instance;

        private List<WorldMarker> markers = new List<WorldMarker>();
        private List<WorldRoute> routes = new List<WorldRoute>();
        private List<RouteRun> runs = new List<RouteRun>();
        private int nextMarkerId = 1;
        private int nextRouteId = 1;

        // not saved: the modal state
        private Mode mode = Mode.None;
        private readonly List<int> editPoints = new List<int>();
        private readonly List<int> createdMarkerIds = new List<int>();
        private int markersPlacedThisMode;
        private readonly Dictionary<int, string> pointNumbers = new Dictionary<int, string>();
        private string hoverLabel = "";
        private string panelLabel = "";

        private static Texture2D markerTex;
        private static Texture2D routeTex;
        private const float PinSize = 20f;
        private const int CheckInterval = 250;
        private const string BusyReason = "Finish the current world map targeting first (Escape).";

        public RouteComponent(Game game)
        {
            Instance = this;
        }

        public static Texture2D MarkerTex
        {
            get { if (markerTex == null) markerTex = ContentFinder<Texture2D>.Get("UI/SettlementInformation/Marker", true); return markerTex; }
        }

        public static Texture2D RouteTex
        {
            get { if (routeTex == null) routeTex = ContentFinder<Texture2D>.Get("UI/SettlementInformation/Route", true); return routeTex; }
        }

        public List<WorldRoute> Routes { get { return routes; } }

        // ---------------------------------------------------------------- saving

        public override void ExposeData()
        {
            Scribe_Values.Look(ref nextMarkerId, "nextMarkerId", 1);
            Scribe_Values.Look(ref nextRouteId, "nextRouteId", 1);
            Scribe_Collections.Look(ref markers, "markers", LookMode.Deep);
            Scribe_Collections.Look(ref routes, "routes", LookMode.Deep);
            Scribe_Collections.Look(ref runs, "runs", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                // an older save has none of these nodes
                if (markers == null) markers = new List<WorldMarker>();
                if (routes == null) routes = new List<WorldRoute>();
                if (runs == null) runs = new List<RouteRun>();
                markers.RemoveAll(m => m == null);
                routes.RemoveAll(r => r == null);
                runs.RemoveAll(r => r == null);
                for (int i = 0; i < markers.Count; i++)
                {
                    if (markers[i].Id >= nextMarkerId) nextMarkerId = markers[i].Id + 1;
                }
                for (int i = 0; i < routes.Count; i++)
                {
                    if (routes[i].Id >= nextRouteId) nextRouteId = routes[i].Id + 1;
                }
            }
        }

        // ---------------------------------------------------------------- lookups

        public WorldMarker FindMarker(int id)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].Id == id) return markers[i];
            }
            return null;
        }

        private WorldMarker FindMarkerAt(int tile)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].Tile == tile) return markers[i];
            }
            return null;
        }

        public RouteRun FindRun(int caravanId)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].CaravanId == caravanId) return runs[i];
            }
            return null;
        }

        private static Caravan FindCaravan(int id)
        {
            List<Caravan> all = Find.WorldObjects.Caravans;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].ID == id) return all[i];
            }
            return null;
        }

        private static string MarkerName(WorldMarker m)
        {
            return m == null ? "(deleted marker)" : m.Name;
        }

        private static string ModeText(bool stop)
        {
            return stop ? "stops at each point" : "carries on at each point";
        }

        // ---------------------------------------------------------------- markers

        private WorldMarker CreateMarker(int tile)
        {
            var m = new WorldMarker { Id = nextMarkerId++, Tile = tile };
            m.Name = "Marker " + m.Id;
            markers.Add(m);
            Log.Message("[SettlementInformation] Marker placed: " + m.Name + " at tile " + tile);
            return m;
        }

        private void RenameMarker(WorldMarker m, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name == m.Name) return;
            Log.Message("[SettlementInformation] Marker renamed: " + m.Name + " -> " + name);
            m.SetName(name);
        }

        private int RoutesUsingCount(WorldMarker m)
        {
            int n = 0;
            for (int i = 0; i < routes.Count; i++)
            {
                if (routes[i].MarkerIds.Contains(m.Id)) n++;
            }
            return n;
        }

        private int RunsUsingMarker(WorldMarker m)
        {
            int n = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].MarkerIds.Contains(m.Id)) n++;
            }
            return n;
        }

        private void RequestDeleteMarker(WorldMarker m)
        {
            int used = RoutesUsingCount(m);
            if (used == 0)
            {
                DeleteMarker(m);
                return;
            }
            int active = RunsUsingMarker(m);
            string text = m.Name + " is a point on " + used + " route(s)" + (active > 0 ? " and " + active + " caravan(s) are following one" : "")
                + ". Deleting it removes it from those routes" + (active > 0 ? " and ends those caravans' routes (they finish the leg they are on)" : "") + ".";
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () => DeleteMarker(m), true));
        }

        private void DeleteMarker(WorldMarker m)
        {
            markers.Remove(m);
            Log.Message("[SettlementInformation] Marker deleted: " + m.Name);
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                if (runs[i].MarkerIds.Contains(m.Id))
                {
                    EndRun(runs[i], "marker " + m.Name + " was deleted", true, true);
                }
            }
            for (int i = routes.Count - 1; i >= 0; i--)
            {
                WorldRoute r = routes[i];
                if (r.MarkerIds.RemoveAll(id => id == m.Id) > 0 && r.MarkerIds.Count == 0)
                {
                    Log.Message("[SettlementInformation] Route " + r.Name + " has no points left and is removed.");
                    routes.RemoveAt(i);
                }
            }
        }

        // ---------------------------------------------------------------- routes

        private void RequestDeleteRoute(WorldRoute r)
        {
            int active = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].RouteId == r.Id) active++;
            }
            if (active == 0)
            {
                DeleteRoute(r);
                return;
            }
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(active + " caravan(s) are following " + r.Name + ". Deleting it ends their routes (they finish the leg they are on).", () => DeleteRoute(r), true));
        }

        private void DeleteRoute(WorldRoute r)
        {
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                if (runs[i].RouteId == r.Id) EndRun(runs[i], "route " + r.Name + " was deleted", true, true);
            }
            routes.Remove(r);
            Log.Message("[SettlementInformation] Route deleted: " + r.Name);
        }

        private void RenameRoute(WorldRoute r, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name == r.Name) return;
            Log.Message("[SettlementInformation] Route renamed: " + r.Name + " -> " + name);
            r.Name = name;
        }

        // ---------------------------------------------------------------- following

        public void StartRun(Caravan caravan, WorldRoute route)
        {
            string unavailable = CaravanPath.Unavailable(caravan);
            if (unavailable != null)
            {
                Messages.Message(unavailable, MessageTypeDefOf.RejectInput, false);
                return;
            }
            RouteRun old = FindRun(caravan.ID);
            if (old != null)
            {
                EndRun(old, "a new route was started", false, false);
            }
            var run = new RouteRun
            {
                CaravanId = caravan.ID,
                RouteId = route.Id,
                RouteName = route.Name,
                StopAtPoints = route.StopAtPoints
            };
            int last = caravan.Tile;
            for (int i = 0; i < route.MarkerIds.Count; i++)
            {
                WorldMarker m = FindMarker(route.MarkerIds[i]);
                if (m == null || m.Tile == last) continue;
                run.MarkerIds.Add(m.Id);
                run.Tiles.Add(m.Tile);
                last = m.Tile;
            }
            if (run.Tiles.Count == 0)
            {
                Messages.Message("Route " + route.Name + " has no point to go to from where " + caravan.LabelCap + " is.", MessageTypeDefOf.RejectInput, false);
                return;
            }
            runs.Add(run);
            Log.Message("[SettlementInformation] Route started: caravan " + caravan.LabelCap + " (id " + caravan.ID + ") follows " + route.Name + ", "
                + run.Tiles.Count + " points, " + ModeText(run.StopAtPoints));
            StartLeg(caravan, run);
        }

        private void StartLeg(Caravan caravan, RouteRun run)
        {
            int tile = run.Tiles[run.Next];
            var action = new RouteArrivalAction(caravan.ID, run.RouteName, run.Next + 1, run.Tiles.Count);
            if (!CaravanPath.StartPath(caravan, tile, action))
            {
                EndRun(run, "point " + (run.Next + 1) + " of " + run.Tiles.Count + " (" + MarkerName(FindMarker(run.MarkerIds[run.Next])) + ") cannot be reached or started", false, true);
            }
        }

        // Called by RouteArrivalAction after the path follower has stopped at a point.
        public void OnArrived(Caravan caravan, RouteArrivalAction action)
        {
            RouteRun run = FindRun(caravan.ID);
            if (run == null || run.Next >= run.Tiles.Count)
            {
                Log.Message("[SettlementInformation] Route arrival ignored: caravan " + caravan.LabelCap + " has no saved route progress.");
                return;
            }
            WorldMarker m = FindMarker(run.MarkerIds[run.Next]);
            Log.Message("[SettlementInformation] Route point reached: caravan " + caravan.LabelCap + ", " + run.RouteName + ", point "
                + (run.Next + 1) + " of " + run.Tiles.Count + " (" + MarkerName(m) + ")");
            run.Next++;
            if (run.Next >= run.Tiles.Count)
            {
                EndRun(run, "completed", false, false);
                Messages.Message(caravan.LabelCap + " reached the end of route " + run.RouteName + ".", caravan, MessageTypeDefOf.TaskCompletion, false);
                return;
            }
            if (run.StopAtPoints)
            {
                run.Waiting = true;
                Log.Message("[SettlementInformation] Route paused: caravan " + caravan.LabelCap + " waits at point " + run.Next + " of " + run.Tiles.Count + " for Continue route.");
                Messages.Message(caravan.LabelCap + " waits at point " + run.Next + " of route " + run.RouteName + ". Select it and press the route button to continue.", caravan, MessageTypeDefOf.TaskCompletion, false);
                return;
            }
            StartLeg(caravan, run);
        }

        public void ContinueRun(Caravan caravan)
        {
            RouteRun run = FindRun(caravan.ID);
            if (run == null || !run.Waiting) return;
            run.Waiting = false;
            Log.Message("[SettlementInformation] Route continued: caravan " + caravan.LabelCap + ", " + run.RouteName + ", leaving for point " + (run.Next + 1));
            StartLeg(caravan, run);
        }

        // detach: also remove the route's arrival action from a caravan still travelling, so it finishes
        // its current leg and stops there like a normal order. notify: tell the player.
        public void EndRun(RouteRun run, string reason, bool detach, bool notify)
        {
            runs.Remove(run);
            Caravan c = FindCaravan(run.CaravanId);
            if (detach && c != null && CaravanPath.Moving(c) && CaravanPath.Action(c) is RouteArrivalAction)
            {
                CaravanPath.StartPath(c, CaravanPath.Destination(c), null, false);
            }
            string who = c != null ? c.LabelCap : "caravan id " + run.CaravanId;
            Log.Message("[SettlementInformation] Route ended: " + who + ", " + run.RouteName + ", reason: " + reason + " (points reached " + run.Next + " of " + run.Tiles.Count + ")");
            if (notify && c != null)
            {
                Messages.Message("Route " + run.RouteName + " ended for " + who + ": " + reason + ".", c, MessageTypeDefOf.NegativeEvent, false);
            }
        }

        // Every 250 game ticks (never per frame): end a run whose caravan is gone, was stopped,
        // or was given another order. The route never fights the player's own order.
        public override void GameComponentTick()
        {
            if (runs.Count == 0 || Find.TickManager.TicksGame % CheckInterval != 0) return;
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                RouteRun run = runs[i];
                Caravan c = FindCaravan(run.CaravanId);
                if (c == null)
                {
                    EndRun(run, "the caravan no longer exists (it entered a map, merged, was destroyed or was attacked)", false, false);
                    continue;
                }
                bool moving = CaravanPath.Moving(c);
                if (run.Waiting)
                {
                    if (moving) EndRun(run, "you gave the waiting caravan another destination", true, false);
                    continue;
                }
                if (!moving)
                {
                    EndRun(run, "the caravan stopped (an order, an event or a forced stop)", false, false);
                }
                else
                {
                    var a = CaravanPath.Action(c) as RouteArrivalAction;
                    if (a == null || a.CaravanId != c.ID)
                    {
                        EndRun(run, "you gave the caravan another destination", false, false);
                    }
                }
            }
        }

        private static List<Caravan> SelectedCaravans()
        {
            var list = new List<Caravan>();
            List<WorldObject> sel = Find.WorldSelector.SelectedObjects;
            for (int i = 0; i < sel.Count; i++)
            {
                var c = sel[i] as Caravan;
                if (c != null && c.IsPlayerControlled) list.Add(c);
            }
            return list;
        }

        private static string SelectionProblem(List<Caravan> sel)
        {
            if (sel.Count == 0) return "select a caravan first";
            for (int i = 0; i < sel.Count; i++)
            {
                string r = CaravanPath.Unavailable(sel[i]);
                if (r != null) return r;
            }
            return null;
        }

        // ---------------------------------------------------------------- the gizmo's menu

        public void OpenFollowMenu(Caravan caravan)
        {
            RouteRun run = FindRun(caravan.ID);
            var opts = new List<FloatMenuOption>();
            if (run != null)
            {
                if (run.Waiting)
                {
                    opts.Add(new FloatMenuOption("Continue route " + run.RouteName + " (to point " + (run.Next + 1) + " of " + run.Tiles.Count + ")", () => ContinueRun(caravan)));
                }
                opts.Add(new FloatMenuOption("End route " + run.RouteName + (run.Waiting ? "" : " (finishes the current leg)"), () => EndRun(run, "you ended it", true, false)));
            }
            else
            {
                for (int i = 0; i < routes.Count; i++)
                {
                    WorldRoute r = routes[i];
                    opts.Add(new FloatMenuOption(r.Name + " (" + r.MarkerIds.Count + " points, " + ModeText(r.StopAtPoints) + ")", () => StartRun(caravan, r)));
                }
            }
            if (opts.Count == 0)
            {
                opts.Add(new FloatMenuOption("No routes saved. Open the world map, press Routes, then New route.", null));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // ---------------------------------------------------------------- toolbar and modal mode

        public override void GameComponentOnGUI()
        {
            if (Current.ProgramState != ProgramState.Playing || !WorldRendererUtility.WorldRenderedNow || Find.World == null || Find.WorldCamera == null)
            {
                if (mode != Mode.None) EndMode(false, "the world map was closed");
                return;
            }
            Event ev = Event.current;
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            bool oldWrap = Text.WordWrap;
            Color oldColor = GUI.color;
            try
            {
                if (mode == Mode.Route) DoRoutePanel(ev);
                else if (mode == Mode.Markers) DoMarkerPanel(ev);
                else
                {
                    DoToolbar();
                    DoMarkerClick(ev);
                }
                if (mode != Mode.None && !Find.WorldTargeter.IsTargeting)
                {
                    // Escape or a right click ended the targeting
                    EndMode(false, "cancelled with Escape or right click");
                }
                if (ev.type == EventType.Repaint)
                {
                    DrawMarkers();
                }
            }
            finally
            {
                Text.Font = oldFont;
                Text.Anchor = oldAnchor;
                Text.WordWrap = oldWrap;
                GUI.color = oldColor;
            }
        }

        // the route being edited, as lines between its points
        public override void GameComponentUpdate()
        {
            if (mode != Mode.Route || editPoints.Count < 2 || !WorldRendererUtility.WorldRenderedNow) return;
            for (int i = 1; i < editPoints.Count; i++)
            {
                WorldMarker a = FindMarker(editPoints[i - 1]);
                WorldMarker b = FindMarker(editPoints[i]);
                if (a == null || b == null) continue;
                GenDraw.DrawWorldLineBetween(Center(a), Center(b));
            }
        }

        private static Vector3 Center(WorldMarker m)
        {
            if (!m.CenterValid)
            {
                m.Center = Find.WorldGrid.GetTileCenter(m.Tile);
                m.CenterValid = true;
            }
            return m.Center;
        }

        private void DoToolbar()
        {
            float top = TopY();
            var markersBtn = new Rect(UI.screenWidth / 2f - 130f, top, 125f, 26f);
            var routesBtn = new Rect(markersBtn.xMax + 5f, top, 125f, 26f);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.WordWrap = false;
            bool targeting = Find.WorldTargeter.IsTargeting;
            if (Widgets.ButtonText(markersBtn, "Markers"))
            {
                OpenMarkersMenu(targeting);
            }
            if (Widgets.ButtonText(routesBtn, "Routes"))
            {
                OpenRoutesMenu(targeting);
            }
            TooltipHandler.TipRegion(markersBtn, "Named places on the world map. Right-click a marker for its menu.");
            TooltipHandler.TipRegion(routesBtn, "Ordered lists of markers that a caravan can follow.");
        }

        private void OpenMarkersMenu(bool targeting)
        {
            var opts = new List<FloatMenuOption>();
            if (targeting)
            {
                opts.Add(new FloatMenuOption("Place markers (" + BusyReason + ")", null));
            }
            else
            {
                opts.Add(new FloatMenuOption("Place markers (click tiles; Escape finishes)", BeginMarkerMode));
            }
            for (int i = 0; i < markers.Count; i++)
            {
                WorldMarker m = markers[i];
                opts.Add(new FloatMenuOption("Jump to " + m.Name, () => CameraJumper.TryJump(m.Tile)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenRoutesMenu(bool targeting)
        {
            var opts = new List<FloatMenuOption>();
            if (targeting)
            {
                opts.Add(new FloatMenuOption("New route (" + BusyReason + ")", null));
            }
            else
            {
                opts.Add(new FloatMenuOption("New route (click tiles in order)", BeginRouteMode));
            }
            for (int i = 0; i < routes.Count; i++)
            {
                WorldRoute r = routes[i];
                opts.Add(new FloatMenuOption(r.Name + " (" + r.MarkerIds.Count + " points, " + ModeText(r.StopAtPoints) + ")", () => OpenRouteMenu(r)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenRouteMenu(WorldRoute r)
        {
            var opts = new List<FloatMenuOption>();
            List<Caravan> sel = SelectedCaravans();
            string reason = SelectionProblem(sel);
            if (reason != null)
            {
                opts.Add(new FloatMenuOption("Follow with the selected caravan (" + reason + ")", null));
            }
            else
            {
                opts.Add(new FloatMenuOption("Follow with the selected caravan", () =>
                {
                    for (int i = 0; i < sel.Count; i++) StartRun(sel[i], r);
                }));
            }
            opts.Add(new FloatMenuOption("Jump to first point", () =>
            {
                WorldMarker m = r.MarkerIds.Count > 0 ? FindMarker(r.MarkerIds[0]) : null;
                if (m != null) CameraJumper.TryJump(m.Tile);
            }));
            opts.Add(new FloatMenuOption("Rename", () => Find.WindowStack.Add(new Dialog_RenameSimple("Rename route", r.Name, n => RenameRoute(r, n)))));
            opts.Add(new FloatMenuOption(r.StopAtPoints ? "Change to: carry on at each point" : "Change to: stop at each point", () =>
            {
                r.StopAtPoints = !r.StopAtPoints;
                Log.Message("[SettlementInformation] Route " + r.Name + " now " + ModeText(r.StopAtPoints) + " (caravans already on it keep their setting).");
            }));
            opts.Add(new FloatMenuOption("Delete route", () => RequestDeleteRoute(r)));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // Right click on a marker pin opens its menu. Only when no window covers it and nothing is being targeted.
        private void DoMarkerClick(Event ev)
        {
            if (ev.type != EventType.MouseDown || ev.button != 1 || markers.Count == 0) return;
            if (Find.WorldTargeter.IsTargeting || Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted) != null) return;
            for (int i = markers.Count - 1; i >= 0; i--)
            {
                WorldMarker m = markers[i];
                Vector3 c = Center(m);
                if (WorldRendererUtility.HiddenBehindTerrainNow(c)) continue;
                Vector2 p = GenWorldUI.WorldToUIPosition(c);
                var pin = new Rect(p.x - PinSize / 2f, p.y - PinSize, PinSize, PinSize);
                if (pin.Contains(ev.mousePosition))
                {
                    ev.Use();
                    OpenMarkerMenu(m);
                    return;
                }
            }
        }

        private void OpenMarkerMenu(WorldMarker m)
        {
            var opts = new List<FloatMenuOption>();
            opts.Add(new FloatMenuOption("Jump to " + m.Name, () => CameraJumper.TryJump(m.Tile)));
            opts.Add(new FloatMenuOption("Rename", () => Find.WindowStack.Add(new Dialog_RenameSimple("Rename marker", m.Name, n => RenameMarker(m, n)))));
            List<Caravan> sel = SelectedCaravans();
            string reason = SelectionProblem(sel);
            if (reason != null)
            {
                opts.Add(new FloatMenuOption("Send the selected caravan here (" + reason + ")", null));
            }
            else
            {
                opts.Add(new FloatMenuOption("Send the selected caravan here", () => SendHere(sel, m)));
            }
            opts.Add(new FloatMenuOption("Delete", () => RequestDeleteMarker(m)));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void SendHere(List<Caravan> sel, WorldMarker m)
        {
            for (int i = 0; i < sel.Count; i++)
            {
                RouteRun run = FindRun(sel[i].ID);
                if (run != null) EndRun(run, "you sent the caravan to " + m.Name, false, false);
                bool ok = CaravanPath.StartPath(sel[i], m.Tile, null);
                Log.Message("[SettlementInformation] Caravan " + sel[i].LabelCap + " sent to " + m.Name + (ok ? "." : ": cannot be reached."));
                if (!ok) Messages.Message(sel[i].LabelCap + " cannot reach " + m.Name + ".", sel[i], MessageTypeDefOf.RejectInput, false);
            }
        }

        // ---------------------------------------------------------------- modes

        // an impassable tile (sea, deep mountain) is refused and the cursor shows no target
        private static bool CanPlace(GlobalTargetInfo t)
        {
            int tile = t.Tile;
            return tile >= 0 && !Find.World.Impassable(tile);
        }

        private string HoverLabel(GlobalTargetInfo t)
        {
            return hoverLabel;
        }

        private void BeginMarkerMode()
        {
            mode = Mode.Markers;
            markersPlacedThisMode = 0;
            hoverLabel = "Place a marker here";
            Find.WorldTargeter.BeginTargeting(OnMarkerPick, true, MarkerTex, false, null, HoverLabel, CanPlace);
        }

        private bool OnMarkerPick(GlobalTargetInfo t)
        {
            int tile = t.Tile;
            WorldMarker existing = FindMarkerAt(tile);
            if (existing != null)
            {
                Messages.Message("There is already a marker here: " + existing.Name + ".", MessageTypeDefOf.RejectInput, false);
                return false;
            }
            CreateMarker(tile);
            markersPlacedThisMode++;
            return false;
        }

        private void BeginRouteMode()
        {
            mode = Mode.Route;
            editPoints.Clear();
            createdMarkerIds.Clear();
            RebuildPointLabels();
            Log.Message("[SettlementInformation] Route mode started.");
            Find.WorldTargeter.BeginTargeting(OnRoutePick, true, MarkerTex, false, null, HoverLabel, CanPlace);
        }

        private bool OnRoutePick(GlobalTargetInfo t)
        {
            int tile = t.Tile;
            WorldMarker m = FindMarkerAt(tile);
            if (m == null)
            {
                m = CreateMarker(tile);
                createdMarkerIds.Add(m.Id);
            }
            if (editPoints.Count > 0 && editPoints[editPoints.Count - 1] == m.Id)
            {
                Messages.Message(m.Name + " is already the last point.", MessageTypeDefOf.RejectInput, false);
                return false;
            }
            editPoints.Add(m.Id);
            RebuildPointLabels();
            return false;
        }

        private void RebuildPointLabels()
        {
            pointNumbers.Clear();
            for (int i = 0; i < editPoints.Count; i++)
            {
                string old;
                pointNumbers[editPoints[i]] = pointNumbers.TryGetValue(editPoints[i], out old) ? old + "," + (i + 1) : (i + 1).ToString();
            }
            hoverLabel = "Add point " + (editPoints.Count + 1);
            panelLabel = "Route mode: " + editPoints.Count + " point(s). Click tiles in order.";
        }

        private void UndoPoint()
        {
            if (editPoints.Count == 0) return;
            int id = editPoints[editPoints.Count - 1];
            editPoints.RemoveAt(editPoints.Count - 1);
            if (createdMarkerIds.Contains(id) && !editPoints.Contains(id))
            {
                DiscardCreated(id, true);
            }
            RebuildPointLabels();
        }

        private void EraseAll()
        {
            editPoints.Clear();
            for (int i = 0; i < createdMarkerIds.Count; i++) DiscardCreated(createdMarkerIds[i], false);
            createdMarkerIds.Clear();
            RebuildPointLabels();
        }

        // a marker made during this route mode and no longer used by it
        private void DiscardCreated(int id, bool removeFromList)
        {
            WorldMarker m = FindMarker(id);
            if (m != null)
            {
                markers.Remove(m);
                Log.Message("[SettlementInformation] Marker removed (made during route mode, undone): " + m.Name);
            }
            if (removeFromList) createdMarkerIds.Remove(id);
        }

        private void FinishRoute()
        {
            if (editPoints.Count == 0) return;
            var r = new WorldRoute
            {
                Id = nextRouteId++,
                MarkerIds = new List<int>(editPoints),
                StopAtPoints = Core.SettlementInformationMod.Settings.NewRoutesStopAtPoints
            };
            r.Name = "Route " + r.Id;
            routes.Add(r);
            Log.Message("[SettlementInformation] Route saved: " + r.Name + ", " + r.MarkerIds.Count + " points, " + ModeText(r.StopAtPoints));
            EndMode(true, "done");
        }

        // saved: Done pressed. Otherwise a route mode throws away the markers it made.
        private void EndMode(bool saved, string why)
        {
            Mode was = mode;
            mode = Mode.None;
            if (Find.WorldTargeter != null && Find.WorldTargeter.IsTargeting) Find.WorldTargeter.StopTargeting();
            if (was == Mode.Route)
            {
                if (!saved)
                {
                    for (int i = 0; i < createdMarkerIds.Count; i++) DiscardCreated(createdMarkerIds[i], false);
                    Log.Message("[SettlementInformation] Route mode cancelled (" + why + "): " + editPoints.Count + " point(s) discarded.");
                }
                editPoints.Clear();
                createdMarkerIds.Clear();
                pointNumbers.Clear();
            }
            else if (was == Mode.Markers)
            {
                Log.Message("[SettlementInformation] Marker placing ended (" + why + "): " + markersPlacedThisMode + " placed.");
            }
        }

        // Top edge for our controls: just under the colonist bar, whatever its height (many colonists
        // wrap it onto more rows, and Interface Improvements changes it). Bottom of the lowest portrait
        // plus room for the name under it; 6 when the bar draws nothing.
        private static float TopY()
        {
            ColonistBar bar = Find.ColonistBar;
            if (bar == null) return 6f;
            List<Vector2> locs = bar.DrawLocs;
            if (locs == null || locs.Count == 0) return 6f;
            float maxY = 0f;
            for (int i = 0; i < locs.Count; i++)
            {
                if (locs[i].y > maxY) maxY = locs[i].y;
            }
            return Mathf.Max(6f, maxY + bar.Size.y + 22f);
        }

        private static Rect PanelRect()
        {
            return new Rect(UI.screenWidth / 2f - 240f, TopY(), 480f, 62f);
        }

        private static void DrawPanelBack(Rect panel)
        {
            Widgets.DrawBoxSolid(panel, new Color(0f, 0f, 0f, 0.7f));
            Widgets.DrawBox(panel);
        }

        private void DoRoutePanel(Event ev)
        {
            // Backspace: undo the last point; used here so nothing underneath sees the key
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Backspace && GUIUtility.keyboardControl == 0)
            {
                UndoPoint();
                ev.Use();
            }
            // Escape: vanilla would also close the world map, so take the key here
            if (KeyBindingDefOf.Cancel.KeyDownEvent)
            {
                ev.Use();
                EndMode(false, "Escape pressed");
                return;
            }
            Rect panel = PanelRect();
            DrawPanelBack(panel);
            Text.Font = GameFont.Small;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(panel.x, panel.y + 2f, panel.width, 24f), panelLabel);
            float w = 110f;
            float y = panel.y + 28f;
            float x = panel.x + 10f;
            bool none = editPoints.Count == 0;
            var undo = new Rect(x, y, w, 28f);
            var erase = new Rect(x + (w + 10f), y, w, 28f);
            var done = new Rect(x + (w + 10f) * 2f, y, w, 28f);
            var cancel = new Rect(x + (w + 10f) * 3f, y, w, 28f);
            if (Widgets.ButtonText(undo, "Undo (Back)", true, true, !none)) UndoPoint();
            if (Widgets.ButtonText(erase, "Erase all", true, true, !none)) EraseAll();
            if (Widgets.ButtonText(done, "Done", true, true, !none)) { FinishRoute(); return; }
            if (Widgets.ButtonText(cancel, "Cancel (Esc)")) { EndMode(false, "Cancel pressed"); return; }
            if (none)
            {
                TooltipHandler.TipRegion(undo, "No points to undo.");
                TooltipHandler.TipRegion(erase, "No points to erase.");
                TooltipHandler.TipRegion(done, "Click at least one tile first.");
            }
            // a click on the panel must not also place a tile underneath
            if (ev.type == EventType.MouseDown && panel.Contains(ev.mousePosition)) ev.Use();
        }

        private void DoMarkerPanel(Event ev)
        {
            if (KeyBindingDefOf.Cancel.KeyDownEvent)
            {
                ev.Use();
                EndMode(true, "Escape pressed");
                return;
            }
            Rect panel = PanelRect();
            DrawPanelBack(panel);
            Text.Font = GameFont.Small;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(panel.x, panel.y + 2f, panel.width, 24f), "Placing markers: click tiles. " + markersPlacedThisMode + " placed.");
            if (Widgets.ButtonText(new Rect(panel.center.x - 55f, panel.y + 28f, 110f, 28f), "Done (Esc)"))
            {
                EndMode(true, "Done pressed");
                return;
            }
            if (ev.type == EventType.MouseDown && panel.Contains(ev.mousePosition)) ev.Use();
        }

        // ---------------------------------------------------------------- drawing the markers

        // Repaint only. Nothing is searched here: tile centres and name sizes are cached on the
        // marker, and point numbers come from a dictionary built when the points change.
        private void DrawMarkers()
        {
            if (markers.Count == 0) return;
            Text.Font = GameFont.Tiny;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.UpperCenter;
            for (int i = 0; i < markers.Count; i++)
            {
                WorldMarker m = markers[i];
                Vector3 c = Center(m);
                if (WorldRendererUtility.HiddenBehindTerrainNow(c)) continue;
                Vector2 p = GenWorldUI.WorldToUIPosition(c);
                if (p.x < -50f || p.x > UI.screenWidth + 50f || p.y < -50f || p.y > UI.screenHeight + 50f) continue;
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(p.x - PinSize / 2f, p.y - PinSize, PinSize, PinSize), MarkerTex);
                if (!m.NameSizeValid)
                {
                    m.NameSize = Text.CalcSize(m.Name);
                    m.NameSizeValid = true;
                }
                var box = new Rect(p.x - m.NameSize.x / 2f - 3f, p.y - PinSize - m.NameSize.y - 3f, m.NameSize.x + 6f, m.NameSize.y + 2f);
                Widgets.DrawBoxSolid(box, new Color(0f, 0f, 0f, 0.5f));
                var textRect = new Rect(box.x, box.y + 1f, box.width, m.NameSize.y);
                GUI.color = Color.black;
                Widgets.Label(new Rect(textRect.x + 1f, textRect.y + 1f, textRect.width, textRect.height), m.Name);
                GUI.color = Color.white;
                Widgets.Label(textRect, m.Name);
                string num;
                if (mode == Mode.Route && pointNumbers.TryGetValue(m.Id, out num))
                {
                    GUI.color = new Color(1f, 0.8f, 0.2f);
                    Text.Anchor = TextAnchor.UpperLeft;
                    Widgets.Label(new Rect(p.x + PinSize / 2f + 2f, p.y - PinSize, 60f, 20f), num);
                    Text.Anchor = TextAnchor.UpperCenter;
                }
            }
        }
    }
}
