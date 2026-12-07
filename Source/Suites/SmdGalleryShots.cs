#if JB_TESTS
// smd.gallery: Workshop gallery pictures (v3 round, 07.12.2026). Test-only, explicit.
//   JB_UI_SHOTS=1 JBFramework/tools/jbmod BetterWorkbenchDefaults test smd.gallery <label>
// Scenes: a kitchen with a freshly built stove that got its default bills, the Defaults menu, a freshly built shelf with its default
// filter, the library window and two settings pages. The UI is pushed up by 110 px (Harmony postfix on UI.ApplyUIScale) so that the
// bottom bar sits above the caption strip of frame_shot.py. Nothing here ships.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using BetterWorkbenchDefaults.Lib;
using JBFramework;
using JBFramework.Testing;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace BetterWorkbenchDefaults.Suites
{
    static class GalPatch
    {
        public static int UiShift;
        static Harmony harmony;
        public static void On(int shift)
        {
            UiShift = shift;
            if (harmony != null) return;
            harmony = new Harmony("jb.smd.gallery");
            harmony.Patch(AccessTools.Method(typeof(UI), "ApplyUIScale"), postfix: new HarmonyMethod(typeof(GalPatch), nameof(Post)));
            var rr = AccessTools.Method(typeof(ResourceReadout), "ResourceReadoutOnGUI");
            if (rr != null) harmony.Patch(rr, prefix: new HarmonyMethod(typeof(GalPatch), nameof(PreRes)));
        }
        public static void Off() { UiShift = 0; harmony?.UnpatchAll("jb.smd.gallery"); harmony = null; }
        static bool PreRes() => UiShift == 0;      // the resource list of the test map is not part of the picture
        static void Post() { if (UiShift > 0) UI.screenHeight -= UiShift; }
    }

    sealed class SmdGalleryShots : KitTestSuite
    {
        public override string Name => "smd.gallery";
        public override bool ExplicitOnly => true;
        public override bool DrivenByFrames => true;
        public override int MaxFrames => 60000;

        string dir;

        static bool Want(string what)
        {
            string v = Environment.GetEnvironmentVariable("SMD_GAL");
            return string.IsNullOrEmpty(v) || v.Split(',').Contains(what);
        }

        public override IEnumerable<int> Run(TestContext t)
        {
            dir = Environment.GetEnvironmentVariable("JB_UI_SHOTS");
            t.Check(!string.IsNullOrEmpty(dir) && dir != "0", "JB_UI_SHOTS is set (" + dir + ")");
            if (string.IsNullOrEmpty(dir) || dir == "0") yield break;
            Directory.CreateDirectory(dir);
            var map = t.Map; var tm = Find.TickManager; tm.CurTimeSpeed = TimeSpeed.Paused;
            Prefs.DevMode = false;
            int mark = t.Mark();
            var backup = U.Backup();
            var ps = Find.PlaySettings;
            var before = (ps.autoRebuild, ps.defaultCareForColonist);
            var st = new T.Settings(t.Mod).Section(SmdSections.Buildings, true).Section(SmdSections.Zones, true).Section(SmdSections.Pawns, true).Section(SmdSections.Library, true).Section(SmdSections.Colony, true).Section(SmdSections.Policies, true).Set("smd.storageAutoApplyOnBuild", true);
            var made = new List<Thing>(); var open = new List<Window>();
            IDisposable scr = t.ScreenHeight(1080);
            var undo = new List<(IntVec3, TerrainDef)>();
            try
            {
                Daylight(map);
                foreach (var y in t.Frames(4)) yield return y;
                { var card0 = t.OpenWelcomeCard(); card0?.Close(); }      // the card is marked done in this save and stays away
                foreach (var y in t.Frames(3)) yield return y;
                var colonists = map.mapPawns.FreeColonists.ToList();

                // ---- a library that looks lived in
                var a = TestCells.Anchor(map);
                var field = new CellRect(a.x - 14, a.z - 9, 28, 18).ClipInsideMap(map);
                foreach (var c in field)
                {
                    foreach (var th in c.GetThingList(map).ToList()) if (!(th is Pawn) && !th.Destroyed && th.def.destroyable) th.Destroy(DestroyMode.Vanish);
                    map.roofGrid.SetRoof(c, null); map.snowGrid.SetDepth(c, 0f);
                    if (map.fogGrid.IsFogged(c)) map.fogGrid.Unfog(c);
                    var ter = map.terrainGrid.TerrainAt(c);
                    if (ter.IsWater || ter.passability != Traversability.Standable || ter.pathCost > 8) { undo.Add((c, ter)); map.terrainGrid.SetTerrain(c, TerrainDefOf.Soil); }
                }
                foreach (var p in map.mapPawns.AllPawnsSpawned.ToList()) if (field.Contains(p.Position) && p.Faction != Faction.OfPlayer) p.DeSpawn();
                var room = new CellRect(a.x - 7, a.z - 4, 14, 8);
                var tile = DefDatabase<TerrainDef>.GetNamedSilentFail("TileSandstone") ?? DefDatabase<TerrainDef>.GetNamedSilentFail("WoodPlankFloor") ?? TerrainDefOf.Soil;
                foreach (var c in room) { undo.Add((c, map.terrainGrid.TerrainAt(c))); map.terrainGrid.SetTerrain(c, tile); }
                foreach (var c in room.ExpandedBy(1).Cells.Where(c => !room.Contains(c)))
                {
                    var w = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.BlocksGranite); w.SetFaction(Faction.OfPlayer);
                    made.Add(GenSpawn.Spawn(w, c, map));
                }
                foreach (var c in room.ExpandedBy(1)) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                var doorCell = new IntVec3(room.minX + 3, 0, room.minZ - 1);
                foreach (var th in doorCell.GetThingList(map).ToList()) if (th.def == ThingDefOf.Wall) th.Destroy(DestroyMode.Vanish);
                var door = ThingMaker.MakeThing(ThingDefOf.Door, ThingDefOf.BlocksGranite); door.SetFaction(Faction.OfPlayer); made.Add(GenSpawn.Spawn(door, doorCell, map));
                foreach (var p in colonists) { p.Position = new IntVec3(room.minX + 3 + p.thingIDNumber % 3, 0, room.minZ - 3 - p.thingIDNumber % 3); p.Notify_Teleported(); p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.Wait, 99999), JobCondition.InterruptForced); }

                Building Make(string def, int dx, int dz, Rot4 rot, bool defaultsOnSpawn = false)
                {
                    var d = T.Def(def); if (d == null) return null;
                    var th = ThingMaker.MakeThing(d, d.MadeFromStuff ? GenStuff.DefaultStuffFor(d) : null);
                    th.SetFactionDirect(Faction.OfPlayer);
                    var b = GenSpawn.Spawn(th, new IntVec3(room.minX + dx, 0, room.minZ + dz), map, rot) as Building;
                    made.Add(b); return b;
                }
                // presets from throwaway benches (they are removed again)
                Bill_Production Bill(Building b, string recipe, int count)
                {
                    var bill = T.AddBill(b, recipe);
                    if (bill != null && count > 0) { bill.repeatMode = BillRepeatModeDefOf.TargetCount; bill.targetCount = count; }
                    return bill;
                }
                var tmpStove = T.Spawn(t, "ElectricStove");
                Bill(tmpStove, "CookMealSimple", 30); Bill(tmpStove, "CookMealFine", 20); Bill(tmpStove, "CookMealLavish", 5);
                DefaultBillsController.SaveAsPreset(tmpStove, "Everyday kitchen"); T.Kill(tmpStove);
                var tmpStove2 = T.Spawn(t, "ElectricStove");
                Bill(tmpStove2, "CookMealLavish", 10);
                DefaultBillsController.SaveAsPreset(tmpStove2, "Feast for the guests"); T.Kill(tmpStove2);
                var tmpButcher = T.Spawn(t, "TableButcher"); Bill(tmpButcher, "ButcherCorpseFlesh", 0);
                DefaultBillsController.SaveAsPreset(tmpButcher, "Butcher everything"); T.Kill(tmpButcher);
                var tmpShelf = T.Spawn(t, "Shelf");
                var sf = (tmpShelf as IStoreSettingsParent)?.GetStoreSettings()?.filter;
                if (sf != null) { sf.SetDisallowAll(); sf.SetAllow(ThingCategoryDefOf.Foods, true); }
                DefaultBillsController.SaveAsPreset(tmpShelf, "Pantry shelf"); T.Kill(tmpShelf);
                var stockpile = BillTemplateSuite.MakeStockpile(map, "Food stockpile");
                if (stockpile != null) { stockpile.settings.filter.SetDisallowAll(); stockpile.settings.filter.SetAllow(ThingCategoryDefOf.Foods, true); DefaultBillsController.SaveZonePreset(stockpile, DefaultBillsDatabase.ZoneStockpile, "Food only"); stockpile.Delete(); }
                var model = colonists.FirstOrDefault();
                if (model != null) { PawnDefaultsController.SaveAsPreset(model, "Everyday colonist"); PawnDefaultsController.SaveAsPreset(model, "Night owl (sleeps during the day)"); PawnDefaultsStore.SetDefaultPreset("Everyday colonist"); }
                ColonySettingsStore.SaveCurrentGame(); PolicyDefaultsStore.SaveCurrentColony();
                SmdLibraryApi.SaveProfile("Tribal start", ProfileParts.All, "Neolithic gear, herbal medicine, everyone hunts.", false, true);
                SmdLibraryApi.SaveProfile("Mechanitor run", ProfileParts.Buildings | ProfileParts.Pawns, null, false, true);
                t.Check(DefaultBillsDatabase.GetStored("ElectricStove")?.DefaultPreset?.name == "Everyday kitchen", "the stove default is the kitchen preset");

                // ---- the kitchen: a new stove gets its bills by itself
                Make("TableButcher", 8, 6, Rot4.North);
                Make("Table2x2c", 3, 5, Rot4.North); Make("Stool", 2, 5, Rot4.North);
                var stove = Make("ElectricStove", 6, 6, Rot4.North);
                t.Check(stove != null && T.Bills(stove) == 3, "the new stove carries its 3 default bills (" + T.Bills(stove) + ")");
                Make("Shelf", 11, 6, Rot4.North);
                Make("Stool", 9, 3, Rot4.North);
                var power = ThingMaker.MakeThing(T.Def("SolarGenerator") ?? ThingDefOf.WoodLog); if (power.def.category == ThingCategory.Building) { power.SetFactionDirect(Faction.OfPlayer); made.Add(GenSpawn.Spawn(power, new IntVec3(room.minX + 12, 0, room.minZ + 1), map)); }
                foreach (var p in colonists.Take(1)) { p.Position = new IntVec3(room.minX + 6, 0, room.minZ + 4); p.Notify_Teleported(); }

                GalPatch.On(110);
                Hide(false); Quiet();
                var cam = Find.CameraDriver;
                cam.SetRootPosAndSize(new Vector3(room.CenterVector3.x, 0, room.CenterVector3.z + 0.5f), 7.4f);
                foreach (var y in t.Frames(6)) yield return y;
                Quiet();
                foreach (var y in t.Frames(3)) yield return y;
                Quiet();

                if (Want("bills") && stove != null)
                {
                    Find.Selector.ClearSelection(); Find.Selector.Select(stove);
                    Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Inspect, false);
                    foreach (var y in t.Frames(4)) yield return y;
                    InspectPaneUtility.OpenTab(typeof(ITab_Bills));
                    foreach (var y in t.Frames(10)) yield return y;
                    foreach (var y in Snap(t, "bills")) yield return y;

                    // the Defaults menu
                    DefaultBillsController.OpenDefaultsMenu(stove);
                    // the menu vanishes as soon as the (virtual) mouse is far from it: pin it in the same frame, below the Defaults button of the Bills tab
                    var fm = Find.WindowStack.Windows.OfType<FloatMenu>().LastOrDefault();
                    t.Check(fm != null, "the Defaults menu is open");
                    if (fm != null)
                    {
                        fm.vanishIfMouseDistant = false;
                        fm.windowRect.x = 168f; fm.windowRect.y = 300f;
                        t.Note("float menu " + fm.windowRect);
                    }
                    foreach (var y in t.Frames(6)) yield return y;
                    foreach (var y in Snap(t, "menu")) yield return y;
                    foreach (var f in Find.WindowStack.Windows.OfType<FloatMenu>().ToList()) f.Close(false);
                    Find.Selector.ClearSelection();
                    Find.MainTabsRoot.EscapeCurrentTab(false);
                }

                if (Want("shelf"))
                {
                    // a shelf BUILT the way a colonist builds it (frame -> CompleteConstruction): the default filter arrives with it
                    var shelfDef = T.Def("Shelf");
                    var cell = new IntVec3(room.minX + 7, 0, room.minZ + 1);
                    var worker = colonists.FirstOrDefault();
                    var bp = GenConstruct.PlaceBlueprintForBuild(shelfDef, cell, map, Rot4.North, Faction.OfPlayer, ThingDefOf.WoodLog);
                    made.Add(bp);
                    t.Note("blocking: " + GenConstruct.FirstBlockingThing((Blueprint)bp, worker) + " things at cell: " + string.Join(",", cell.GetThingList(map).Select(x => x.def.defName)) + " worker " + worker);
                    bool framed = ((Blueprint)bp).TryReplaceWithSolidThing(worker, out Thing frameThing, out _);
                    t.Note("blueprint at " + bp.Position + " -> frame " + framed + " " + frameThing);
                    if (framed && frameThing is Frame frame)
                    {
                        made.Add(frame);
                        frame.CompleteConstruction(worker);
                    }
                    foreach (var y in t.Frames(4)) yield return y;
                    var shelf = cell.GetThingList(map).OfType<Building_Storage>().FirstOrDefault();
                    t.Check(shelf != null, "the shelf was built");
                    if (shelf != null)
                    {
                        made.Add(shelf);
                        t.Check(((IStoreSettingsParent)shelf).GetStoreSettings().filter.Allows(ThingDefOf.MealSimple) && !((IStoreSettingsParent)shelf).GetStoreSettings().filter.Allows(ThingDefOf.MedicineHerbal), "the new shelf keeps only food");
                        Find.Selector.ClearSelection(); Find.Selector.Select(shelf);
                        Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Inspect, false);
                        foreach (var y in t.Frames(4)) yield return y;
                        InspectPaneUtility.OpenTab(typeof(ITab_Storage));
                        foreach (var y in t.Frames(10)) yield return y;
                        foreach (var y in Snap(t, "shelf")) yield return y;
                        Find.Selector.ClearSelection();
                        Find.MainTabsRoot.EscapeCurrentTab(false);
                    }
                }

                // ---- library and settings
                Quiet();
                var k = t.Mod;
                if (Want("library"))
                {
                    SmdLibraryUi.Expanded.Add("b:ElectricStove|Everyday kitchen");
                    var win = U.NoPause(new Dialog_SmdLibrary(SmdLibraryUi.PageLibrary));
                    Find.WindowStack.Add(win); open.Add(win);
                    foreach (var y in t.Frames(10)) yield return y;
                    t.Note("library window " + win.windowRect);
                    foreach (var y in Snap(t, "library")) yield return y;
                    win.Tab = SmdLibraryUi.PageProfiles;
                    foreach (var y in t.Frames(8)) yield return y;
                    foreach (var y in Snap(t, "profiles")) yield return y;
                    win.Close(false);
                    foreach (var y in t.Frames(2)) yield return y;
                }
                if (Want("settings"))
                {
                    foreach (var page in new[] { "overview", "section:buildings", "section:pawns", "page:policies" })
                    {
                        k.OpenSettings(page);
                        var dlg = Find.WindowStack.WindowOfType<Dialog_ModSettings>();
                        if (dlg != null) { U.NoPause(dlg); open.Add(dlg); }
                        foreach (var y in t.Frames(10)) yield return y;
                        t.Note("settings " + page + (dlg != null ? " " + dlg.windowRect : " (no window)"));
                        foreach (var y in Snap(t, "settings_" + page.Replace("section:", "").Replace("page:", ""))) yield return y;
                        dlg?.Close(false);
                        foreach (var y in t.Frames(2)) yield return y;
                    }
                }
            }
            finally
            {
                GalPatch.Off();
                Hide(false);
                foreach (var w in Find.WindowStack.Windows.ToList()) if (!(w is ImmediateWindow)) w.Close(false);
                SmdLibraryUi.Expanded.Clear();
                Find.Selector.ClearSelection();
                foreach (var th in made) if (th != null && !th.Destroyed) th.Destroy(DestroyMode.Vanish);
                foreach (var (c, tr) in Enumerable.Reverse(undo)) if (tr != null) map.terrainGrid.SetTerrain(c, tr);
                U.Restore(backup);
                ps.autoRebuild = before.autoRebuild; ps.defaultCareForColonist = before.defaultCareForColonist;
                st.Restore();
                scr.Dispose();
                tm.CurTimeSpeed = TimeSpeed.Ultrafast;
            }
            t.CheckNoRedErrors(mark, "no red errors while the gallery was photographed");
        }

        IEnumerable<int> Snap(TestContext t, string name)
        {
            string file = Path.Combine(dir, name + ".png");
            try { if (File.Exists(file)) File.Delete(file); } catch { }
            try { Messages.Clear(); } catch { }
            yield return 2;
            ScreenCapture.CaptureScreenshot(file);
            for (int k = 0; k < 120 && !File.Exists(file); k++) yield return 1;
            t.Check(File.Exists(file), name + ".png written");
            yield return 2;
        }

        static void Daylight(Map map)
        {
            int hour = GenLocalDate.HourOfDay(map);
            if (hour < 10 || hour > 13) Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + ((35 - hour) % 24) * 2500);
            try { var wm = map.weatherManager; wm.curWeather = WeatherDefOf.Clear; wm.lastWeather = WeatherDefOf.Clear; wm.curWeatherAge = 10000; }
            catch (Exception e) { Log.Message("[JBTEST] weather: " + e.Message); }
        }

        static void Quiet()
        {
            try { foreach (var l in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(l); } catch { }
            try { Messages.Clear(); } catch { }
            foreach (var w in Find.WindowStack.Windows.ToList()) if (!(w is ImmediateWindow)) w.Close(false);
        }

        static void Hide(bool on)
        {
            try
            {
                var root = Find.UIRoot;
                var f = AccessTools.Field(root.GetType(), "screenshotMode");
                var hnd = f?.GetValue(root);
                if (hnd != null) AccessTools.Field(hnd.GetType(), "active")?.SetValue(hnd, on);
            }
            catch (Exception e) { Log.Message("[JBTEST] screenshot mode: " + e.Message); }
        }
    }
}
#endif
