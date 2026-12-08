using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace SmartSearch
{
    /// <summary>
    /// Integration test run inside a real Rhino/Grasshopper session when SMARTSEARCH_SELFTEST_LOG is set
    /// (see integration-test.ps1). Never runs in normal use.
    /// </summary>
    internal static class SelfTest
    {
        private static readonly List<string> Lines = new List<string>();
        private static bool _failed;
        private static int _opened;

        public static string LogPath
        {
            get { return Environment.GetEnvironmentVariable("SMARTSEARCH_SELFTEST_LOG"); }
        }

        public static void MaybeRun(GH_Canvas canvas)
        {
            if (string.IsNullOrEmpty(LogPath))
            {
                return;
            }
            // The test Rhino may not be the foreground window; popups must not close on focus loss.
            SmartSearchHost.KeepPopupsOpen = true;
            Timer t = new Timer();
            t.Interval = 1500;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                try
                {
                    Run(canvas);
                }
                catch (Exception ex)
                {
                    Check(false, "excecao: " + ex);
                    Finish();
                }
            };
            t.Start();
        }

        private static void Check(bool ok, string label)
        {
            if (!ok) _failed = true;
            Lines.Add((ok ? "ok   " : "FAIL ") + label);
        }

        private static void Run(GH_Canvas canvas)
        {
            SearchEngine engine = SmartSearchHost.Engine;
            Check(engine.Items.Count > 300, "indice com " + engine.Items.Count + " componentes");
            Check(SmartSearchHost.FindMainMenu().Items.Cast<ToolStripItem>().Any(i => i.Text == "Smart Search"), "menu instalado");

            string[,] cases =
            {
                { "divide curve", "Divide Curve" },
                { "dc", "Divide Curve" },
                { "dividir curva", "Divide Curve" },
                { "extrdue", "Extrude" },
                { "slider", "Number Slider" },
                { "panel", "Panel" },
                { "flatten", "Flatten Tree" },
                { "#vector cross", "Cross Product" },
                { "list item", "List Item" },
                { "srf split", "Surface Split" },
                { "achatar", "Flatten Tree" },
                { "girar", "Rotate" },
                { "crv cp", "Curve Closest Point" },
                { "construct point", "Construct Point" },
            };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                List<SearchResult> r = engine.Search(cases[i, 0], SearchMode.All, null, 5);
                string top = r.Count > 0 ? r[0].Item.Name : "(nada)";
                Check(top == cases[i, 1], "\"" + cases[i, 0] + "\" -> " + top + "   [top5: " + string.Join(", ", r.Select(x => x.Item.Name)) + "]");
            }

            foreach (string q in new[] { "rotate", "line", "circle", "rectangle", "cylinder", "offset curve", "clean tree" })
            {
                List<SearchResult> r = engine.Search(q, SearchMode.All, null, 80);
                List<string> dups = r.GroupBy(x => x.Item.Name.ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                Check(dups.Count == 0, "\"" + q + "\" sem nomes repetidos" + (dups.Count > 0 ? " [" + string.Join(", ", dups) + "]" : "") +
                    " (1o: " + r[0].Item.Name + " em " + r[0].Item.Category + ", +" + r[0].Alternatives.Count + " versoes)");
            }

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (string q in new[] { "d", "di", "div", "divi", "divid", "divide", "divide c", "divide cu", "divide cur", "divide curv" })
            {
                engine.Search(q, SearchMode.All, SmartSearchHost.Store, 80);
            }
            sw.Stop();
            Check(sw.ElapsedMilliseconds < 400, "10 buscas digitando em " + sw.ElapsedMilliseconds + " ms");

            GH_Document doc = Instances.DocumentServer.AddNewDocument();
            canvas.Document = doc;

            // The native search entry point must now open our popup.
            _opened = SmartSearchHost.PopupsOpened;
            canvas.ShowComponentSearchBox(canvas.PointToScreen(new System.Drawing.Point(300, 300)));
            Timer t = new Timer();
            t.Interval = 800;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                Step(delegate { Continue(canvas, doc, engine); });
            };
            t.Start();
        }

        /// <summary>Runs a test step; on exception records it and ends the test.</summary>
        private static void Step(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Check(false, "excecao: " + ex);
                Finish();
            }
        }

        private static void After(int milliseconds, Action action)
        {
            Timer t = new Timer();
            t.Interval = milliseconds;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                Step(action);
            };
            t.Start();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// Simulates a real key press: the message goes through Rhino's own message loop, exactly like the keyboard
        /// (calling methods directly would skip the WinForms key preprocessing that Rhino does not run).
        /// </summary>
        private static void PostKey(IntPtr hwnd, Keys key)
        {
            PostMessage(hwnd, 0x0100, (IntPtr)(int)key, (IntPtr)1);
            PostMessage(hwnd, 0x0101, (IntPtr)(int)key, unchecked((IntPtr)(int)0xC0000001));
        }

        private static SearchPopup Open()
        {
            SearchPopup p = SmartSearchHost.ShowPopup(Cursor.Position);
            p.StayOpenForTests = true;
            return p;
        }

        private static void Continue(GH_Canvas canvas, GH_Document doc, SearchEngine engine)
        {
            // (The popup may already have closed itself if this test Rhino is not the foreground window.)
            Check(SmartSearchHost.PopupsOpened == _opened + 1, "busca nativa substituida pelo popup");
            SearchPopup first = Open();
            first.Query = "divide curve";
            Check(first.Rows.Count > 0 && first.Rows[0].Item != null && first.Rows[0].Item.Name == "Divide Curve", "popup lista Divide Curve primeiro");
            Guid divide = first.Rows[0].ComponentId;
            int before = SmartSearchHost.Store.UseCount(divide);
            PostKey(first.SearchBoxHandle, Keys.Enter);
            After(700, delegate
            {
                Check(doc.ObjectCount == 1 && doc.Objects[0].ComponentGuid == divide, "tecla Enter real insere o componente (" + doc.ObjectCount + " objetos)");
                Check(first.IsDisposed || !first.Visible, "popup fecha depois do Enter");
                Check(SmartSearchHost.Store.UseCount(divide) == before + 1, "uso registrado uma vez");
                Check(SmartSearchHost.Store.PickCount("divide curve", divide) >= 1, "busca aprendida");

                SearchPopup arrows = Open();
                arrows.Query = "divide";
                PostKey(arrows.SearchBoxHandle, Keys.Down);
                PostKey(arrows.SearchBoxHandle, Keys.Down);
                After(500, delegate
                {
                    Check(arrows.SelectedIndex == 2, "setas reais movem a selecao (indice " + arrows.SelectedIndex + ")");
                    PostKey(arrows.SearchBoxHandle, Keys.Escape);
                    After(400, delegate
                    {
                        Check(arrows.IsDisposed || !arrows.Visible, "Esc real fecha o popup");
                        Placement(canvas, doc, engine);
                    });
                });
            });
        }

        private static void Placement(GH_Canvas canvas, GH_Document doc, SearchEngine engine)
        {
            System.Drawing.Point client = new System.Drawing.Point(Math.Min(300, canvas.ClientSize.Width / 2), Math.Min(250, canvas.ClientSize.Height / 2));
            System.Drawing.Point screen = canvas.PointToScreen(client);
            SearchPopup p = SmartSearchHost.ShowPopup(screen);
            p.Query = "divide curve";

            // Zoom the canvas while the popup is open (e.g. mouse wheel over the canvas).
            float zoom = canvas.Viewport.Zoom;
            canvas.Viewport.Zoom = zoom * 0.5f;
            canvas.Viewport.ComputeProjection();
            int count = doc.ObjectCount;
            p.Commit(false);
            System.Drawing.PointF expected = canvas.Viewport.UnprojectPoint(new System.Drawing.PointF(client.X, client.Y));
            System.Drawing.RectangleF bounds = doc.Objects[count].Attributes.Bounds;
            bounds.Inflate(10, 10);
            Check(bounds.Contains(expected), "com zoom durante a busca, o componente fica sob o popup (componente " +
                bounds.X.ToString("0") + "," + bounds.Y.ToString("0") + "; esperado " + expected.X.ToString("0") + "," + expected.Y.ToString("0") + ")");
            canvas.Viewport.Zoom = zoom;
            canvas.Viewport.ComputeProjection();

            // Menu / shortcut path: Grasshopper hands the validator screen coordinates here.
            int before = doc.ObjectCount;
            canvas.ShowComponentSearchBox(screen);
            After(500, delegate
            {
                SearchPopup q = SmartSearchHost.CurrentPopup;
                q.Query = "divide curve";
                q.Commit(false);
                System.Drawing.RectangleF visible = canvas.Viewport.UnprojectRectangle(canvas.ClientRectangle);
                System.Drawing.RectangleF placed = doc.Objects[before].Attributes.Bounds;
                Check(doc.ObjectCount == before + 1 && visible.IntersectsWith(placed), "busca aberta pelo menu insere dentro da area visivel (" +
                    placed.X.ToString("0") + "," + placed.Y.ToString("0") + " em " + visible.ToString() + ")");
                Shortcuts(canvas, doc, engine);
            });
        }

        private static void Shortcuts(GH_Canvas canvas, GH_Document doc, SearchEngine engine)
        {
            SearchPopup popup = Open();
            popup.Query = "0<7<20";
            Check(popup.Rows.Count > 0 && popup.Rows[0].IsSpecial, "numero vira linha de slider");
            popup.Commit(true);
            GH_NumberSlider slider = doc.Objects.OfType<GH_NumberSlider>().FirstOrDefault();
            Check(slider != null && Math.Abs((double)slider.CurrentValue - 7) < 1e-9 && Math.Abs((double)slider.Slider.Maximum - 20) < 1e-9,
                "slider criado com 0<7<20" + (slider != null ? " (valor " + slider.CurrentValue + ", max " + slider.Slider.Maximum + ")" : ""));

            popup.Query = "//ola mundo";
            popup.Commit(true);
            GH_Panel panel = doc.Objects.OfType<GH_Panel>().LastOrDefault();
            Check(panel != null && panel.UserText == "ola mundo", "//texto cria painel" + (panel != null ? " (" + panel.UserText + ")" : ""));

            popup.Query = "\"ola\"";
            popup.Commit(true);
            panel = doc.Objects.OfType<GH_Panel>().LastOrDefault();
            Check(panel != null && panel.UserText == "ola", "\"texto\" cria painel" + (panel != null ? " (" + panel.UserText + ")" : ""));

            int count = doc.ObjectCount;
            popup.Query = "+";
            popup.Commit(true);
            Check(doc.ObjectCount == count + 1 && doc.Objects[count].ComponentGuid == new Guid("A0D62394-A118-422D-ABB3-6AF115C75B25"),
                "+ cria Addition" + (doc.ObjectCount > count ? " (" + doc.Objects[count].Name + ")" : ""));

            popup.Query = "1,2,3";
            popup.Commit(true);
            Check(doc.ObjectCount == count + 2 && doc.Objects[count + 1] is Grasshopper.Kernel.Parameters.Param_Point, "1,2,3 cria ponto");

            popup.Query = "number slider=0<3<9";
            Check(popup.Rows.Count > 0 && popup.Rows[0].Item != null && popup.Rows[0].Item.Name == "Number Slider", "nome=valor busca pelo nome");
            popup.Commit(false);
            GH_NumberSlider s3 = doc.Objects.OfType<GH_NumberSlider>().LastOrDefault();
            Check(s3 != null && Math.Abs((double)s3.CurrentValue - 3) < 1e-9 && Math.Abs((double)s3.Slider.Maximum - 9) < 1e-9,
                "nome=valor passa o valor (" + (s3 != null ? s3.CurrentValue + "/" + s3.Slider.Maximum : "-") + ")");

            // Drag-from-ribbon style insertion is tracked too.
            SearchItem extrude = engine.Search("extrude", SearchMode.All, null, 1).FirstOrDefault().Item;
            int ext = SmartSearchHost.Store.UseCount(extrude.Id);
            IGH_DocumentObject obj = Instances.ComponentServer.EmitObject(extrude.Id);
            obj.CreateAttributes();
            obj.Attributes.Pivot = new System.Drawing.PointF(400, 400);
            doc.AddObject(obj, false);
            Check(SmartSearchHost.Store.UseCount(extrude.Id) == ext + 1, "insercao fora do popup contabilizada");

            SmartSearchHost.Store.ToggleFavorite(extrude.Id);
            SearchPopup p2 = Open();
            p2.Mode = SearchMode.Favorites;
            Check(p2.Rows.Count == 1 && p2.Rows[0].ComponentId == extrude.Id, "aba favoritos");
            p2.Mode = SearchMode.All;
            Check(p2.Rows.Count >= 3 && p2.Rows[0].ComponentId == extrude.Id, "busca vazia mostra favoritos e historico");
            Capture(p2, LogPath + ".empty.png");
            p2.Query = "div";
            Capture(p2, LogPath + ".div.png");
            p2.Query = "rotate";
            Capture(p2, LogPath + ".rotate.png");
            p2.Close();

            SmartSearchHost.Store.Save();
            Check(File.Exists(Path.Combine(SmartSearchHost.Store.Folder, "usage.tsv")), "dados salvos em " + SmartSearchHost.Store.Folder);
            Finish();
        }

        private static void Capture(Form form, string path)
        {
            try
            {
                form.Activate();
                for (int i = 0; i < 6; i++)
                {
                    form.Refresh();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(80);
                }
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(form.Width, form.Height))
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(form.Location, System.Drawing.Point.Empty, form.Size);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch
            {
            }
        }

        private static bool _finished;

        private static void Finish()
        {
            if (_finished) return;
            _finished = true;
            Lines.Insert(0, _failed ? "FAIL" : "PASS");
            File.WriteAllLines(LogPath, Lines.ToArray());
        }
    }
}
