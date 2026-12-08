using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;

namespace SmartSearch
{
    public class SmartSearchInfo : GH_AssemblyInfo
    {
        public override string Name { get { return "Smart Search"; } }
        public override string Version { get { return SmartSearchHost.Version; } }
        public override string AuthorName { get { return "Guicduc"; } }
        public override string Description
        {
            get { return "Busca de componentes com favoritos, historico, aprendizado e busca em portugues. Substitui a busca do duplo clique."; }
        }
        public override Guid Id { get { return new Guid("5B0C3E1A-7D2F-4C8B-9E61-2A4F8D3C7B10"); } }
        public override Bitmap Icon { get { return null; } }
    }

    /// <summary>Runs when Grasshopper loads the library, before any canvas exists.</summary>
    public class SmartSearchPriority : GH_AssemblyPriority
    {
        public override GH_LoadingInstruction PriorityLoad()
        {
            try
            {
                SmartSearchHost.Initialize();
            }
            catch (Exception ex)
            {
                SmartSearchHost.Log("falha ao iniciar: " + ex);
            }
            return GH_LoadingInstruction.Proceed;
        }
    }

    /// <summary>
    /// Intercepts Grasshopper's own search box. Grasshopper asks every canvas validator before it shows
    /// the native popup (double click on empty canvas, Edit menu); we veto it and open ours instead.
    /// </summary>
    internal sealed class SmartSearchValidator : IGH_CanvasValidator
    {
        public void AddedToCanvas(GH_Canvas canvas) { }
        public void RemovedFromCanvas(GH_Canvas canvas) { }
        public bool AppliesToDocument(Guid documentId) { return true; }
        public bool CanAcceptObject(Guid componentId) { return true; }
        public bool CanCreateObject(Guid componentId, PointF pivot) { return true; }
        public bool CanCreateWire(IGH_Param source, IGH_Param target) { return true; }
        public bool CanDeleteWire(IGH_Param source, IGH_Param target) { return true; }
        public bool CanDeleteObject(IGH_DocumentObject obj) { return true; }
        public bool CanDragObject(IGH_DocumentObject obj, PointF point) { return true; }
        public bool CanShowCanvasMenu(PointF point) { return true; }
        public bool CanShowObjectMenu(IGH_DocumentObject obj) { return true; }
        public bool CanNavigateCanvas() { return true; }

        public bool CanShowComponentSearchBox(PointF canvasPoint)
        {
            return SmartSearchHost.InterceptNativeSearch(canvasPoint);
        }
    }

    public static class SmartSearchHost
    {
        public const string Version = "1.0.0";

        public static UsageStore Store;
        private static SearchEngine _engine;
        private static int _indexedProxyCount = -1;
        private static GH_Canvas _canvas;
        private static SearchPopup _popup;
        private static bool _allowNative;
        private static bool _pendingOpen;
        private static bool _inserting;
        private static Keys _hotkey = Keys.None;
        private static ToolStripMenuItem _menu;
        private static Timer _menuTimer;
        private static Timer _saveTimer;
        private static bool _initialized;
        internal static int PopupsOpened;
        internal static bool KeepPopupsOpen;

        internal static SearchPopup CurrentPopup
        {
            get { return _popup; }
        }

        private static Guid _sliderId = new Guid("57da07bd-ecab-415d-9d86-af36d7073abc");
        private static Guid _panelId = new Guid("59e0b89a-e487-49f8-bab8-b5bab16be14c");

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
            UsageStore.Logger = Log;
            string folder = Environment.GetEnvironmentVariable("SMARTSEARCH_DATA_DIR");
            Store = new UsageStore(string.IsNullOrEmpty(folder) ? UsageStore.DefaultFolder() : folder);
            Store.Load();
            Store.SaveSettings();
            ApplyHotkey();

            Trace("initialize, data em " + Store.Folder);
            Instances.CanvasCreated += OnCanvasCreated;
            if (Instances.ActiveCanvas != null)
            {
                Attach(Instances.ActiveCanvas);
            }
        }

        internal static void Trace(string message)
        {
            string log = Environment.GetEnvironmentVariable("SMARTSEARCH_SELFTEST_LOG");
            if (string.IsNullOrEmpty(log))
            {
                return;
            }
            try
            {
                System.IO.File.AppendAllText(log + ".trace", DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        public static void Log(string message)
        {
            Trace(message);
            try
            {
                Rhino.RhinoApp.WriteLine("Smart Search: " + message);
            }
            catch
            {
                Debug.WriteLine("Smart Search: " + message);
            }
        }

        // ------------------------------------------------------------------ canvas wiring

        private static void OnCanvasCreated(GH_Canvas canvas)
        {
            Attach(canvas);
        }

        private static void Attach(GH_Canvas canvas)
        {
            if (canvas == null || canvas == _canvas)
            {
                return;
            }
            _canvas = canvas;
            Trace("canvas criado");
            canvas.AddValidator(new SmartSearchValidator());
            canvas.KeyDown += OnCanvasKeyDown;
            canvas.Document_ObjectsAdded += OnObjectsAdded;

            _menuTimer = new Timer();
            _menuTimer.Interval = 400;
            _menuTimer.Tick += delegate
            {
                if (TryInstallMenu())
                {
                    Trace("menu instalado");
                    _menuTimer.Stop();
                    _menuTimer.Dispose();
                    _menuTimer = null;
                    SelfTest.MaybeRun(canvas);
                }
            };
            _menuTimer.Start();
        }

        internal static GH_Canvas Canvas
        {
            get { return _canvas ?? Instances.ActiveCanvas; }
        }

        /// <summary>
        /// Called by Grasshopper before it shows its search box. The point is in canvas coordinates when it comes
        /// from a double click, but in screen coordinates when it comes from ShowComponentSearchBox (menu/shortcut),
        /// so it is not used: the mouse position is, exactly like the native box does at insertion time.
        /// </summary>
        internal static bool InterceptNativeSearch(PointF ignoredPoint)
        {
            if (_allowNative || Store == null || !Store.ReplaceDoubleClick)
            {
                return true;
            }
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift)
            {
                // Shift + double click keeps the original Grasshopper search.
                return true;
            }
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return true;
            }
            if (!_pendingOpen)
            {
                _pendingOpen = true;
                Point screen = Cursor.Position;
                canvas.BeginInvoke((Action)delegate
                {
                    _pendingOpen = false;
                    ShowPopup(screen);
                });
            }
            return false;
        }

        private static void OnCanvasKeyDown(object sender, KeyEventArgs e)
        {
            if (_hotkey == Keys.None || e.KeyData != _hotkey)
            {
                return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            ShowPopupAtCursor();
        }

        private static void OnObjectsAdded(GH_Document document, GH_DocObjectEventArgs e)
        {
            if (_inserting || Store == null || !Store.TrackAllInsertions || e == null)
            {
                return;
            }
            // Single drops from the ribbon / copy-paste of a few objects count; file merges and big pastes do not.
            if (e.ObjectCount == 0 || e.ObjectCount > 3)
            {
                return;
            }
            SearchEngine engine = Engine;
            bool changed = false;
            foreach (IGH_DocumentObject obj in e.Objects)
            {
                if (obj != null && engine.Find(obj.ComponentGuid) != null)
                {
                    Store.RecordUse(obj.ComponentGuid, null);
                    changed = true;
                }
            }
            if (changed)
            {
                ScheduleSave();
            }
        }

        // ------------------------------------------------------------------ index

        internal static SearchEngine Engine
        {
            get
            {
                int count = Instances.ComponentServer.ObjectProxies.Count;
                if (_engine == null || count != _indexedProxyCount)
                {
                    RebuildIndex();
                }
                return _engine;
            }
        }

        internal static void RebuildIndex()
        {
            SearchEngine engine = new SearchEngine();
            engine.IncludeObsolete = Store.IncludeObsolete;
            IList<IGH_ObjectProxy> proxies = Instances.ComponentServer.ObjectProxies;
            foreach (IGH_ObjectProxy proxy in proxies)
            {
                try
                {
                    IGH_InstanceDescription d = proxy.Desc;
                    if (d == null || string.IsNullOrEmpty(d.Name))
                    {
                        continue;
                    }
                    SearchItem item = new SearchItem();
                    item.Id = proxy.Guid;
                    item.Name = d.Name;
                    item.NickName = d.NickName ?? "";
                    item.Category = d.Category ?? "";
                    item.SubCategory = d.SubCategory ?? "";
                    item.Description = d.Description ?? "";
                    try
                    {
                        IEnumerable<string> kw = d.Keywords;
                        item.Keywords = kw == null ? new string[0] : kw.Where(k => k != null).ToArray();
                    }
                    catch
                    {
                        item.Keywords = new string[0];
                    }
                    item.Obsolete = proxy.Obsolete;
                    item.Hidden = proxy.Exposure == GH_Exposure.hidden;
                    item.Tag = proxy;
                    item.Core = IsCore(proxy);
                    item.Popularity = item.Core ? Popularity.Of(item.Name) : 0;
                    engine.Add(item);

                    if (proxy.Type != null)
                    {
                        if (proxy.Type.FullName == "Grasshopper.Kernel.Special.GH_NumberSlider") _sliderId = proxy.Guid;
                        if (proxy.Type.FullName == "Grasshopper.Kernel.Special.GH_Panel") _panelId = proxy.Guid;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Smart Search: proxy ignorado: " + ex.Message);
                }
            }

            foreach (KeyValuePair<string, string> alias in Store.LoadAliases())
            {
                List<SearchItem> targets = engine.Resolve(alias.Value);
                if (targets.Count == 0)
                {
                    Log("apelido '" + alias.Key + "' aponta para '" + alias.Value + "', que nao foi encontrado.");
                }
                foreach (SearchItem t in targets)
                {
                    t.AddAlias(alias.Key);
                }
            }

            _engine = engine;
            _indexedProxyCount = proxies.Count;
        }

        private static bool IsCore(IGH_ObjectProxy proxy)
        {
            try
            {
                string location = proxy.Location;
                if (string.IsNullOrEmpty(location))
                {
                    return false;
                }
                // Grasshopper.dll and the .gha files shipped in the Rhino install folder.
                return location.IndexOf(@"\Plug-ins\Grasshopper\", StringComparison.OrdinalIgnoreCase) >= 0 &&
                       !location.EndsWith("SmartSearch.gha", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        internal static Guid SliderId { get { return _sliderId; } }
        internal static Guid PanelId { get { return _panelId; } }

        // ------------------------------------------------------------------ popup

        internal static void ShowPopupAtCursor()
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return;
            }
            ShowPopup(Cursor.Position);
        }

        /// <summary>Opens the search anchored at a screen point (falls back to the canvas center when outside it).</summary>
        internal static SearchPopup ShowPopup(Point screen)
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return null;
            }
            if (!canvas.ClientRectangle.Contains(canvas.PointToClient(screen)))
            {
                Rectangle r = canvas.ClientRectangle;
                screen = canvas.PointToScreen(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
            }
            if (_popup != null && !_popup.IsDisposed)
            {
                _popup.Close();
            }
            SearchEngine engine = Engine;
            PopupsOpened++;
            _popup = new SearchPopup(engine, Store, screen);
            _popup.StayOpenForTests = KeepPopupsOpen;
            _popup.InsertRequested += OnInsertRequested;
            _popup.NativeRequested += delegate { ShowNativeSearch(); };
            _popup.FormClosed += delegate
            {
                ScheduleSave();
                try
                {
                    canvas.Focus();
                }
                catch
                {
                }
            };
            Form owner = canvas.FindForm();
            _popup.ShowAt(screen, owner);
            return _popup;
        }

        internal static void ShowNativeSearch()
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return;
            }
            _allowNative = true;
            try
            {
                canvas.ShowComponentSearchBox();
            }
            finally
            {
                _allowNative = false;
            }
        }

        /// <summary>
        /// Converts the screen point to canvas coordinates now (not when the popup opened), so panning or zooming
        /// while the popup is open still drops the component under the popup. Same as the native search box.
        /// </summary>
        internal static PointF PivotFromScreen(Point screen, int sequence)
        {
            GH_Canvas canvas = Canvas;
            Point client = canvas.PointToClient(screen);
            Rectangle r = canvas.ClientRectangle;
            if (!r.Contains(client))
            {
                client = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            }
            PointF pivot = canvas.Viewport.UnprojectPoint(new PointF(client.X, client.Y));
            // Shift+Enter inserts a column of components, one below the other.
            return new PointF(pivot.X, pivot.Y + 70 * sequence);
        }

        private static bool OnInsertRequested(SearchPopup.Row row, Point screenBase, int sequence, string query)
        {
            if (Canvas == null)
            {
                return false;
            }
            PointF pivot = PivotFromScreen(screenBase, sequence);
            if (row.Implied != null)
            {
                // Like the native box: the object is already configured, so no init code is passed.
                return InsertImplied(row.Implied, null, pivot);
            }
            return Insert(row.ComponentId, row.InitCode, pivot, row.IsSpecial ? null : query);
        }

        // ------------------------------------------------------------------ native shortcuts

        private static object _nativeDialog;
        private static System.Reflection.MethodInfo _impliedMethod;
        private static bool _nativeLookupDone;

        /// <summary>True when Grasshopper's own shortcut parser could be reached.</summary>
        internal static bool HasNativeShortcuts
        {
            get
            {
                EnsureNativeParser();
                return _impliedMethod != null;
            }
        }

        private static void EnsureNativeParser()
        {
            if (_nativeLookupDone)
            {
                return;
            }
            _nativeLookupDone = true;
            try
            {
                Type type = typeof(GH_Canvas).Assembly.GetType("Grasshopper.GUI.Canvas.GH_PopupSearchDialog");
                System.Reflection.MethodInfo method = type == null ? null : type.GetMethod("CreateImpliedObject",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                    null, new[] { typeof(string) }, null);
                if (method == null)
                {
                    Log("atalhos nativos indisponiveis nesta versao do Grasshopper.");
                    return;
                }
                // A never-shown instance of the native search box, used only for its shortcut parser.
                object dialog = Activator.CreateInstance(type, true);
                System.Reflection.PropertyInfo canvasProp = type.GetProperty("Canvas",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (canvasProp != null && canvasProp.CanWrite && Canvas != null)
                {
                    canvasProp.SetValue(dialog, Canvas, null);
                }
                _nativeDialog = dialog;
                _impliedMethod = method;
            }
            catch (Exception ex)
            {
                Log("atalhos nativos indisponiveis: " + ex.Message);
            }
        }

        /// <summary>
        /// Grasshopper's own interpretation of special search text: "//text" or "\"text\"" panel, "0<5<10" slider,
        /// "1,2,3" point, "+ - * / < > =" operators, "~" scribble, times... Null when the text is a plain search.
        /// </summary>
        internal static IGH_DocumentObject CreateImpliedObject(string text)
        {
            EnsureNativeParser();
            if (_impliedMethod == null || string.IsNullOrEmpty(text))
            {
                return null;
            }
            try
            {
                return _impliedMethod.Invoke(_nativeDialog, new object[] { text }) as IGH_DocumentObject;
            }
            catch
            {
                return null;
            }
        }

        internal static bool InsertImplied(IGH_DocumentObject obj, string initCode, PointF pivot)
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return false;
            }
            if (canvas.Document == null)
            {
                canvas.Document = Instances.DocumentServer.AddNewDocument();
            }
            bool ok;
            _inserting = true;
            try
            {
                // Same (non public) call the native search box makes for its shortcuts.
                System.Reflection.MethodInfo m = typeof(GH_Canvas).GetMethod("InstantiateNewObject",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                    null, new[] { typeof(IGH_DocumentObject), typeof(string), typeof(PointF), typeof(bool) }, null);
                if (m != null)
                {
                    ok = (bool)m.Invoke(canvas, new object[] { obj, initCode, pivot, true });
                }
                else
                {
                    ok = canvas.InstantiateNewObject(obj.ComponentGuid, initCode, pivot, true);
                }
            }
            catch (Exception ex)
            {
                Log("nao foi possivel inserir: " + ex.Message);
                ok = false;
            }
            finally
            {
                _inserting = false;
            }
            if (ok && Engine.Find(obj.ComponentGuid) != null)
            {
                Store.RecordUse(obj.ComponentGuid, null);
                ScheduleSave();
            }
            return ok;
        }

        internal static bool Insert(Guid componentId, string initCode, PointF pivot, string query)
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null)
            {
                return false;
            }
            if (canvas.Document == null)
            {
                canvas.Document = Instances.DocumentServer.AddNewDocument();
            }
            bool ok;
            _inserting = true;
            try
            {
                ok = initCode != null
                    ? canvas.InstantiateNewObject(componentId, initCode, pivot, true)
                    : canvas.InstantiateNewObject(componentId, pivot, true);
            }
            catch (Exception ex)
            {
                Log("nao foi possivel inserir: " + ex.Message);
                ok = false;
            }
            finally
            {
                _inserting = false;
            }
            if (ok)
            {
                Store.RecordUse(componentId, query);
                ScheduleSave();
            }
            return ok;
        }

        private static void ScheduleSave()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new Timer();
                _saveTimer.Interval = 1500;
                _saveTimer.Tick += delegate
                {
                    _saveTimer.Stop();
                    Store.Save();
                };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        // ------------------------------------------------------------------ hotkey + menu

        private static readonly string[] HotkeyChoices = { "Ctrl+Space", "Ctrl+Shift+F", "F3", "F4", "None" };

        private static void ApplyHotkey()
        {
            _hotkey = ParseHotkey(Store.Hotkey);
        }

        internal static Keys ParseHotkey(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return Keys.None;
            }
            try
            {
                object k = new KeysConverter().ConvertFromInvariantString(text.Trim());
                return k is Keys ? (Keys)k : Keys.None;
            }
            catch
            {
                Log("atalho invalido em settings.ini: " + text);
                return Keys.None;
            }
        }

        private static bool TryInstallMenu()
        {
            MenuStrip mainMenu = FindMainMenu();
            if (mainMenu == null)
            {
                return false;
            }
            if (_menu != null)
            {
                return true;
            }
            _menu = new ToolStripMenuItem("Smart Search");
            _menu.DropDownOpening += delegate { RebuildMenu(); };
            RebuildMenu();
            mainMenu.Items.Add(_menu);
            return true;
        }

        internal static MenuStrip FindMainMenu()
        {
            Form editor = Instances.DocumentEditor;
            if (editor == null)
            {
                return null;
            }
            if (editor.MainMenuStrip != null)
            {
                return editor.MainMenuStrip;
            }
            return FindMenuStrip(editor);
        }

        private static MenuStrip FindMenuStrip(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                MenuStrip m = c as MenuStrip;
                if (m != null)
                {
                    return m;
                }
                MenuStrip inner = FindMenuStrip(c);
                if (inner != null)
                {
                    return inner;
                }
            }
            return null;
        }

        private static void RebuildMenu()
        {
            ToolStripItemCollection items = _menu.DropDownItems;
            items.Clear();

            ToolStripMenuItem open = new ToolStripMenuItem("Abrir busca", null, delegate { ShowPopupAtCursor(); });
            open.ShortcutKeyDisplayString = _hotkey == Keys.None ? "duplo clique" : Store.Hotkey;
            items.Add(open);
            items.Add(new ToolStripMenuItem("Busca nativa do Grasshopper (Shift + duplo clique)", null, delegate { ShowNativeSearch(); }));
            items.Add(new ToolStripSeparator());

            items.Add(Toggle("Substituir a busca do duplo clique", Store.ReplaceDoubleClick, delegate { Store.ReplaceDoubleClick = !Store.ReplaceDoubleClick; }));
            items.Add(Toggle("Contar componentes arrastados do painel", Store.TrackAllInsertions, delegate { Store.TrackAllInsertions = !Store.TrackAllInsertions; }));
            items.Add(Toggle("Mostrar componentes obsoletos", Store.IncludeObsolete, delegate
            {
                Store.IncludeObsolete = !Store.IncludeObsolete;
                _engine = null;
            }));

            ToolStripMenuItem hotkeys = new ToolStripMenuItem("Atalho de teclado");
            foreach (string choice in HotkeyChoices)
            {
                string c = choice;
                ToolStripMenuItem hk = new ToolStripMenuItem(c == "None" ? "Nenhum" : c, null, delegate
                {
                    Store.Hotkey = c;
                    ApplyHotkey();
                    Store.SaveSettings();
                });
                hk.Checked = string.Equals(Store.Hotkey, c, StringComparison.OrdinalIgnoreCase);
                hotkeys.DropDownItems.Add(hk);
            }
            items.Add(hotkeys);
            items.Add(new ToolStripSeparator());

            items.Add(new ToolStripMenuItem("Favoritar componentes selecionados", null, delegate { FavoriteSelection(true); }));
            items.Add(new ToolStripMenuItem("Desfavoritar componentes selecionados", null, delegate { FavoriteSelection(false); }));
            items.Add(new ToolStripMenuItem("Editar apelidos (aliases.txt)", null, delegate
            {
                Store.LoadAliases();
                StartProcess("notepad.exe", "\"" + Store.AliasesPath + "\"");
            }));
            items.Add(new ToolStripMenuItem("Recarregar indice e apelidos", null, delegate
            {
                RebuildIndex();
                Log(_engine.Items.Count + " componentes indexados.");
            }));
            items.Add(new ToolStripMenuItem("Abrir pasta de dados", null, delegate
            {
                System.IO.Directory.CreateDirectory(Store.Folder);
                StartProcess("explorer.exe", "\"" + Store.Folder + "\"");
            }));
            items.Add(new ToolStripMenuItem("Limpar historico de uso...", null, delegate
            {
                if (MessageBox.Show("Apagar contagens, recentes e buscas aprendidas? Os favoritos sao mantidos.",
                        "Smart Search", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                {
                    Store.ClearHistory();
                    Store.Save();
                }
            }));
            items.Add(new ToolStripSeparator());
            ToolStripMenuItem about = new ToolStripMenuItem("Smart Search " + Version);
            about.Enabled = false;
            items.Add(about);
        }

        private static ToolStripMenuItem Toggle(string text, bool value, Action change)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text, null, delegate
            {
                change();
                Store.SaveSettings();
            });
            item.Checked = value;
            return item;
        }

        private static void FavoriteSelection(bool favorite)
        {
            GH_Canvas canvas = Canvas;
            if (canvas == null || canvas.Document == null)
            {
                return;
            }
            SearchEngine engine = Engine;
            int n = 0;
            foreach (IGH_DocumentObject obj in canvas.Document.SelectedObjects())
            {
                if (engine.Find(obj.ComponentGuid) != null)
                {
                    Store.SetFavorite(obj.ComponentGuid, favorite);
                    n++;
                }
            }
            Store.Save();
            Log(n + (favorite ? " componente(s) favoritado(s)." : " componente(s) removido(s) dos favoritos."));
        }

        private static void StartProcess(string file, string args)
        {
            try
            {
                Process.Start(file, args);
            }
            catch (Exception ex)
            {
                Log(ex.Message);
            }
        }
    }
}
