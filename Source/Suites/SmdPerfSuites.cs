#if JB_TESTS
// Timings for a library full of entries of mods that are not loaded (Steam report: the more missing recipes, the more lag).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;
using BetterWorkbenchDefaults.Lib;
using JBFramework;
using JBFramework.Testing;
using RimWorld;
using Verse;

namespace BetterWorkbenchDefaults.Suites
{
    /// <summary>smd.perfmissing (explicit): a bench preset with 600 unknown recipes and benches (40) of a missing mod with 20 unknown
    /// recipes each. Logs the time of the paths that touch them and checks that the family matching still gives the same answers.</summary>
    sealed class PerfMissingSuite : KitTestSuite
    {
        public override string Name => "smd.perfmissing";
        public override string Section => SmdSections.Buildings;
        public override bool ExplicitOnly => true;
        public override int MaxTicks => 60000;
        const int Recipes = 600, Benches = 40;

        static double Ms(Action a)
        {
            var sw = Stopwatch.StartNew();
            a();
            return sw.Elapsed.TotalMilliseconds;
        }

        static XElement Bill(XElement template, string recipe)
        {
            var c = new XElement(template);
            c.Element("recipe").Value = recipe;
            return c;
        }

        /// <summary>The score of a key of a missing bench, computed the plain way (as before the cache).</summary>
        static float Reference(ThingDef def, string key)
        {
            var names = DefaultBillsDatabase.GetStored(key).DefaultPreset.config.Element("bills").Elements("li")
                .Select(li => (string)li.Element("recipe")).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            if (names.Count == 0 || def.AllRecipes == null || def.AllRecipes.Count == 0) return 0f;
            var mine = new HashSet<string>(def.AllRecipes.Select(r => r.defName));
            return (float)names.Count(mine.Contains) / names.Count;
        }

        public override IEnumerable<int> Run(TestContext t)
        {
            var backup = U.Backup();
            var st = new T.Settings(t.Mod).Set("smd.benchFamilies", true).Section(SmdSections.Library, true);
            Building b = null;
            Window win = null;
            try
            {
                SmdLibraryStore.Mutate(lib => { lib.content = new SmdContent(); lib.profiles.Clear(); return true; });
                t.Check(U.BenchPreset(t, "TableButcher", "perf", "ButcherCorpseFlesh"), "base preset");
                SmdLibraryStore.Mutate(lib =>
                {
                    var p = lib.content.Buildings("TableButcher").Get("perf");
                    var bills = p.config.Element("bills");
                    var li = bills.Elements("li").First();
                    for (int i = 0; i < Recipes; i++) bills.Add(Bill(li, "SMDPerf_Recipe" + i));
                    // benches of a mod that is off; the first one's recipes are the real butcher recipe only (a family of the butcher table)
                    for (int k = 0; k < Benches; k++)
                    {
                        var copy = p.Clone();
                        var cb = copy.config.Element("bills");
                        cb.RemoveNodes();
                        for (int i = 0; i < 20; i++) cb.Add(Bill(li, "SMDPerf_Bench" + k + "_" + i));
                        lib.content.GetOrAddBuildings("SMDPerf_Bench" + k).AddOrReplace(copy, true);
                    }
                    var rel = p.Clone();
                    rel.config.Element("bills").ReplaceNodes(Bill(li, "ButcherCorpseFlesh"));
                    lib.content.GetOrAddBuildings("SMDPerf_ButcherLike").AddOrReplace(rel, true);
                    return true;
                });

                var spot = T.Def("ButcherSpot");
                // a relative of a missing mod with a partly known, partly doubled recipe list (the score must not change)
                SmdLibraryStore.Mutate(lib =>
                {
                    var p = lib.content.Buildings("TableButcher").Get("perf").Clone();
                    var cb = p.config.Element("bills");
                    var li = cb.Elements("li").First();
                    cb.ReplaceNodes(new[] { "ButcherCorpseFlesh", "ButcherCorpseFlesh", "SMDPerf_X", "CookMealSimple", "CookMealFine" }.Select(r => Bill(li, r)).ToArray());
                    lib.content.GetOrAddBuildings("SMDPerf_Mixed").AddOrReplace(p, true);
                    return true;
                });
                var shelf = T.Def("Shelf");
                double reload = Ms(() => SmdLibraryStore.Reload());
                double missCold = Ms(() => SmdLibraryApi.MissingInLibrary());
                double missWarm = Ms(() => SmdLibraryApi.MissingInLibrary());
                double convert = Ms(() => DefaultBillsDatabase.GetPresets("TableButcher"));
                var benches = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.category == ThingCategory.Building && !d.IsBlueprint && !d.IsFrame).ToList();
                double fallbackAll = Ms(() => { foreach (var d in benches) BenchFamilies.FallbackKeyFor(d); });
                List<string> related = null;
                double relatedMs = Ms(() => related = BenchFamilies.RelatedSavedKeys(spot));
                double members = Ms(() => { for (int k = 0; k < Benches; k++) BenchFamilies.Members("SMDPerf_Bench" + k); });
                t.Check(related.Contains("SMDPerf_ButcherLike") && !related.Any(x => x.StartsWith("SMDPerf_Bench")), "related keys of the butcher spot: " + string.Join(",", related));
                t.Check(BenchFamilies.Score(spot, "SMDPerf_ButcherLike") == 1f && BenchFamilies.Score(shelf, "SMDPerf_ButcherLike") == 0f, "scores of a missing relative");
                t.Check(BenchFamilies.Members("SMDPerf_ButcherLike").Contains(spot), "the butcher spot is a member of the missing relative");

                int differ = 0, nonZero = 0;
                foreach (var key in new[] { "SMDPerf_ButcherLike", "SMDPerf_Mixed", "SMDPerf_Bench0" })
                    foreach (var d in benches)
                    {
                        float want = Reference(d, key), got = BenchFamilies.Score(d, key);
                        if (Math.Abs(want - got) > 0.0001f) differ++;
                        if (want > 0f) nonZero++;
                    }
                t.Check(differ == 0 && nonZero > 0, "scores equal the plain reading of the stored XML (" + differ + " differ, " + nonZero + " above zero)");

                double spawn = Ms(() => b = T.Spawn(t, "TableButcher"));
                yield return 1;
                t.Check(b != null && T.Bills(b) == 1, "only the known bill applied (" + T.Bills(b) + ")");

                t.Log("PERF reload " + reload.ToString("0.0") + " ms; missing cold " + missCold.ToString("0.0") + " / warm " + missWarm.ToString("0.000")
                    + " ms; convert presets " + convert.ToString("0.0") + " ms; fallback for " + benches.Count + " building defs " + fallbackAll.ToString("0.0")
                    + " ms; related keys " + relatedMs.ToString("0.0") + " ms; members of " + Benches + " missing keys " + members.ToString("0.0") + " ms; spawn " + spawn.ToString("0.0") + " ms");

                Messages.Clear();
                SmdLibraryStore.Reload(); // new revision: the window starts with cold caches
                SmdUi.DrawMs.Remove(SmdLibraryUi.PageLibrary);
                win = U.NoPause(new Dialog_SmdLibrary(SmdLibraryUi.PageLibrary));
                Find.WindowStack.Add(win);
                foreach (var y in t.Frames(30)) yield return y;
                SmdUi.DrawMs.TryGetValue(SmdLibraryUi.PageLibrary, out var ms);
                t.Check(ms != null && ms.Count > 4 && !SmdUi.Errors.ContainsKey(SmdLibraryUi.PageLibrary), "library page drawn");
                if (ms != null)
                    t.Log("PERF library page: first draw " + ms[0].ToString("0.0") + " ms, median of the rest " + ms.Skip(1).OrderBy(x => x).ElementAt((ms.Count - 1) / 2).ToString("0.00") + " ms (" + ms.Count + " draws)");
                t.Shot("smd_perfmissing_library");
                foreach (var y in t.Frames(3)) yield return y;
            }
            finally
            {
                if (win != null && win.IsOpen) win.Close(false);
                T.Kill(b);
                U.Restore(backup);
                st.Restore();
            }
        }
    }
}
#endif
