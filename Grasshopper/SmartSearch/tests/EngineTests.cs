using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SmartSearch;

namespace SmartSearch.Tests
{
    public static class EngineTests
    {
        private static int _failures;
        private static int _passes;

        public static int Main()
        {
            SearchEngine engine = BuildEngine();

            // Plain names and prefixes
            ExpectTop(engine, null, "divide curve", "Divide Curve");
            ExpectTop(engine, null, "divide cu", "Divide Curve");
            ExpectTop(engine, null, "extrude", "Extrude");
            ExpectTop(engine, null, "slider", "Number Slider");
            ExpectTop(engine, null, "panel", "Panel");
            ExpectTop(engine, null, "pt", "Point");
            ExpectTop(engine, null, "list item", "List Item");
            ExpectTop(engine, null, "series", "Series");

            // Acronyms and nicknames
            ExpectTop(engine, null, "dc", "Divide Curve");
            ExpectTop(engine, null, "cp", "Closest Point");
            ExpectTop(engine, null, "crv cp", "Curve Closest Point");
            ExpectTop(engine, null, "SrfSplit", "Surface Split");
            ExpectTop(engine, null, "ccx", "Curve | Curve");

            // Typos
            ExpectTop(engine, null, "extrdue", "Extrude");
            ExpectTop(engine, null, "flaten", "Flatten Tree");
            ExpectTop(engine, null, "constuct point", "Construct Point");

            // Portuguese
            ExpectTop(engine, null, "dividir curva", "Divide Curve");
            ExpectTop(engine, null, "achatar", "Flatten Tree");
            ExpectTop(engine, null, "deslocar curva", "Offset Curve");
            ExpectTop(engine, null, "girar", "Rotate");
            ExpectTop(engine, null, "extrud", "Extrude");
            ExpectInTop(engine, null, "ponto mais proximo", "Curve Closest Point", 3);

            // Subsequence
            ExpectTop(engine, null, "dvcrv", "Divide Curve");

            // Category filter
            Check(engine.Search("#vector rotate", SearchMode.All, null, 5)[0].Item.Category == "Vector", "\"#vector rotate\" -> Rotate de Vector");
            ExpectTop(engine, null, "#transform rotate", "Rotate");
            ExpectAbsent(engine, null, "#mesh divide", "Divide Curve");

            // Same name -> one row, the rest as alternatives
            {
                List<SearchResult> rot = engine.Search("rotate", SearchMode.All, null, 10);
                Check(rot.Count(x => x.Item.Name == "Rotate") == 1, "Rotate aparece uma vez so");
                SearchResult top = rot.First(x => x.Item.Name == "Rotate");
                Check(top.Item.Category == "Transform" && top.Alternatives.Count == 1 && top.Alternatives[0].Category == "Vector",
                    "Rotate de Transform na frente, o de Vector como alternativa");
                List<SearchResult> line = engine.Search("line", SearchMode.All, null, 10);
                Check(line.Count(x => x.Item.Name == "Line") == 1 && line[0].Item.Category == "Curve", "Line componente antes do parametro");
            }

            // Obsolete hidden by default
            ExpectAbsent(engine, null, "old divide", "Old Divide");

            // Personalization: learned query picks and usage
            string tmp = Path.Combine(Path.GetTempPath(), "SmartSearchTests-" + Guid.NewGuid().ToString("N"));
            UsageStore store = new UsageStore(tmp);
            SearchItem dl = engine.Items.First(i => i.Name == "Divide Length");
            ExpectTop(engine, store, "div", "Divide Domain");
            store.RecordUse(dl.Id, "div");
            ExpectTop(engine, store, "div", "Divide Length");
            ExpectTop(engine, store, "divi", "Divide Length");
            store.RecordUse(dl.Id, "div");
            // Usage never beats a clearly better text match
            ExpectTop(engine, store, "divide curve", "Divide Curve");

            // Favorites mode + order
            SearchItem pt = engine.Items.First(i => i.Name == "Point");
            SearchItem ext = engine.Items.First(i => i.Name == "Extrude");
            store.ToggleFavorite(pt.Id);
            store.ToggleFavorite(ext.Id);
            List<SearchResult> favs = engine.Search("", SearchMode.Favorites, store, 50);
            Check(favs.Count == 2 && favs[0].Item == pt && favs[1].Item == ext, "favorites listed in order");
            store.MoveFavorite(ext.Id, -1);
            favs = engine.Search("", SearchMode.Favorites, store, 50);
            Check(favs[0].Item == ext, "favorite moved up");
            List<SearchResult> home = engine.Search("", SearchMode.All, store, 50);
            Check(home.Count == 3 && home[0].Item == ext && home[1].Item == pt && home[2].Item == dl, "empty query shows favorites first, then history");

            // Persistence round trip
            store.Save();
            UsageStore reloaded = new UsageStore(tmp);
            reloaded.Load();
            Check(reloaded.IsFavorite(pt.Id) && reloaded.IsFavorite(ext.Id), "favorites persisted");
            Check(reloaded.UseCount(dl.Id) == 2, "use count persisted");
            Check(reloaded.PickCount("div", dl.Id) == 2, "query picks persisted");
            Check(reloaded.FavoriteOrder(ext.Id) < reloaded.FavoriteOrder(pt.Id), "favorite order persisted");
            reloaded.Forget(dl.Id);
            Check(reloaded.UseCount(dl.Id) == 0 && reloaded.PickCount("div", dl.Id) == 0, "forget clears history");

            // Aliases
            SearchItem slider = engine.Items.First(i => i.Name == "Number Slider");
            slider.AddAlias("sl");
            ExpectTop(engine, null, "sl", "Number Slider");
            Check(engine.Resolve("Divide Curve").Count == 1, "resolve by name");
            Check(engine.Resolve("SrfSplit").Count == 1, "resolve by nickname");

            // Word splitting
            Check(string.Join(",", Text.Words("SrfSplit")) == "srf,split", "camel split");
            Check(string.Join(",", Text.Words("Curve | Curve")) == "curve,curve", "symbol split");
            Check(Text.Normalize("Superfície") == "superficie", "accents removed");

            // Speed: 6000 items, typical query under a few ms
            SearchEngine big = new SearchEngine();
            Random rnd = new Random(1);
            string[] vocab = engine.Items.SelectMany(i => i.Name.Split(' ')).Distinct().ToArray();
            for (int i = 0; i < 6000; i++)
            {
                big.Add(Make(vocab[rnd.Next(vocab.Length)] + " " + vocab[rnd.Next(vocab.Length)] + " " + i, "N" + i, "Cat" + (i % 20), "Sub", "random description text"));
            }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (string q in new[] { "d", "di", "div", "divi", "divid", "divide", "divide c", "divide cu", "dvcrv", "extrdue" })
            {
                big.Search(q, SearchMode.All, store, 80);
            }
            sw.Stop();
            Console.WriteLine("  10 queries over 6000 items: " + sw.ElapsedMilliseconds + " ms");
            Check(sw.ElapsedMilliseconds < 1500, "search speed");

            try { Directory.Delete(tmp, true); } catch { }

            Console.WriteLine();
            Console.WriteLine(_passes + " passed, " + _failures + " failed");
            return _failures == 0 ? 0 : 1;
        }

        private static SearchEngine BuildEngine()
        {
            SearchEngine e = new SearchEngine();
            e.Add(Make("Divide Curve", "Divide", "Curve", "Division", "Divide a curve into equal length segments"));
            e.Add(Make("Divide Length", "DivLength", "Curve", "Division", "Divide a curve into segments with a preset length"));
            e.Add(Make("Divide Distance", "DivDist", "Curve", "Division", "Divide a curve with a preset distance between points"));
            e.Add(Make("Divide Surface", "SDivide", "Surface", "Util", "Generate a grid of {uv} points on a surface"));
            e.Add(Make("Division", "A/B", "Maths", "Operators", "Mathematical division"));
            e.Add(Make("Divide Domain", "Div", "Maths", "Domain", "Divide a domain into equal segments"));
            e.Add(Make("Extrude", "Extr", "Surface", "Freeform", "Extrude curves and surfaces along a vector"));
            e.Add(Make("Extrude Point", "Extr", "Surface", "Freeform", "Extrude curves and surfaces to a point"));
            e.Add(Make("Number Slider", "Slider", "Params", "Input", "Numeric slider for single values"));
            e.Add(Make("Panel", "Panel", "Params", "Input", "A panel for custom notes and text values"));
            e.Add(Make("Point", "Pt", "Params", "Geometry", "Contains a collection of three-dimensional points"));
            e.Add(Make("Construct Point", "Pt", "Vector", "Point", "Construct a point from {xyz} coordinates"));
            e.Add(Make("Deconstruct Point", "pDecon", "Vector", "Point", "Deconstruct a point into its component parts"));
            e.Add(Make("Curve Closest Point", "Crv CP", "Curve", "Analysis", "Find the closest point on a curve"));
            e.Add(Make("Closest Point", "CP", "Vector", "Point", "Find closest point in a point collection"));
            e.Add(Make("Surface Split", "SrfSplit", "Surface", "Util", "Split a surface with a bunch of curves"));
            e.Add(Make("Curve | Curve", "CCX", "Intersect", "Physical", "Solve intersection events for two curves"));
            e.Add(Make("Flatten Tree", "Flatten", "Sets", "Tree", "Flatten a data tree by removing all branching information"));
            e.Add(Make("Graft Tree", "Graft", "Sets", "Tree", "Graft a data tree by adding an extra branch for every item"));
            e.Add(Make("List Item", "Item", "Sets", "List", "Retrieve a specific item from a list"));
            e.Add(Make("List Length", "Lng", "Sets", "List", "Measure the length of a list"));
            e.Add(Make("Series", "Series", "Sets", "Sequence", "Create a series of numbers"));
            e.Add(Make("Offset Curve", "Offset", "Curve", "Util", "Offset a curve with a specified distance"));
            e.Add(Make("Rotate", "Rot", "Transform", "Euclidean", "Rotate an object in a plane"));
            e.Add(Make("Rotate Vector", "VRot", "Vector", "Vector", "Rotate a vector around an axis"));
            e.Add(Make("Move", "Move", "Transform", "Euclidean", "Translate (move) an object along a vector"));
            e.Add(Make("Line", "Ln", "Curve", "Primitive", "Create a line between two points"));
            e.Add(Make("Line", "Line", "Params", "Geometry", "Contains a collection of line segments"));
            e.Add(Make("Rotate", "VRot", "Vector", "Vector", "Rotate a vector around an axis"));
            e.Add(Make("Circle", "Cir", "Curve", "Primitive", "Create a circle defined by base plane and radius"));
            // Real-world ties seen in a full install (core + plugins).
            e.Add(Make("Delete Consecutive", "DCon", "Sets", "Sequence", "Delete consecutive similar members in a set"));
            e.Add(Make("MD Slider", "MD Slider", "Params", "Input", "A multidimensional slider"));
            SearchItem old = Make("Old Divide", "OldDiv", "Curve", "Division", "Obsolete divide");
            old.Obsolete = true;
            e.Add(old);
            return e;
        }

        private static SearchItem Make(string name, string nick, string cat, string sub, string desc)
        {
            SearchItem i = new SearchItem();
            i.Id = Guid.NewGuid();
            i.Name = name;
            i.NickName = nick;
            i.Category = cat;
            i.SubCategory = sub;
            i.Description = desc;
            i.Core = true;
            i.Popularity = Popularity.Of(name);
            return i;
        }

        private static void ExpectTop(SearchEngine e, IUsageSource usage, string query, string expected)
        {
            List<SearchResult> r = e.Search(query, SearchMode.All, usage, 10);
            string got = r.Count > 0 ? r[0].Item.Name : "(nada)";
            Check(got == expected, "\"" + query + "\" -> " + expected + (got == expected ? "" : "   [obtido: " + Describe(r) + "]"));
        }

        private static void ExpectInTop(SearchEngine e, IUsageSource usage, string query, string expected, int n)
        {
            List<SearchResult> r = e.Search(query, SearchMode.All, usage, n);
            bool ok = r.Any(x => x.Item.Name == expected);
            Check(ok, "\"" + query + "\" -> " + expected + " no top " + n + (ok ? "" : "   [obtido: " + Describe(r) + "]"));
        }

        private static void ExpectAbsent(SearchEngine e, IUsageSource usage, string query, string name)
        {
            List<SearchResult> r = e.Search(query, SearchMode.All, usage, 50);
            bool ok = r.All(x => x.Item.Name != name);
            Check(ok, "\"" + query + "\" nao lista " + name + (ok ? "" : "   [obtido: " + Describe(r) + "]"));
        }

        private static string Describe(List<SearchResult> r)
        {
            return string.Join(", ", r.Take(5).Select(x => x.Item.Name + "=" + x.Score.ToString("0")));
        }

        private static void Check(bool ok, string label)
        {
            if (ok)
            {
                _passes++;
                Console.WriteLine("  ok   " + label);
            }
            else
            {
                _failures++;
                Console.WriteLine("  FAIL " + label);
            }
        }
    }
}
