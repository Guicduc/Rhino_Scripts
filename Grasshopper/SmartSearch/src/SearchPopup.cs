using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Grasshopper.Kernel;

namespace SmartSearch
{
    /// <summary>
    /// Compact search window: one header line (search box + list switcher), single-line result rows
    /// and a one-line footer. Height follows the number of results.
    /// </summary>
    internal sealed class SearchPopup : Form
    {
        public sealed class Row
        {
            /// <summary>Components sharing this row's name; the visible one is Variants[Variant].</summary>
            public List<SearchItem> Variants = new List<SearchItem>();
            public int Variant;
            public Guid SpecialId;
            public string InitCode;
            /// <summary>Object built by Grasshopper's own shortcut parser (// panel, 0<5<10 slider, + addition...).</summary>
            public IGH_DocumentObject Implied;
            public string SpecialTitle;
            public string SpecialSubtitle;

            public bool IsSpecial
            {
                get { return SpecialTitle != null; }
            }

            public SearchItem Item
            {
                get { return Variants.Count > 0 ? Variants[Variant] : null; }
            }

            public Guid ComponentId
            {
                get { return IsSpecial ? SpecialId : Item.Id; }
            }
        }

        /// <summary>screenBase: where the search was opened (screen pixels); sequence: how many were already inserted.</summary>
        public delegate bool InsertHandler(Row row, Point screenBase, int sequence, string query);

        public event InsertHandler InsertRequested;
        public event EventHandler NativeRequested;

        internal static readonly Color Border = Color.FromArgb(178, 178, 178);
        internal static readonly Color Back = Color.FromArgb(252, 252, 252);
        internal static readonly Color Ink = Color.FromArgb(28, 28, 28);
        internal static readonly Color Muted = Color.FromArgb(118, 118, 118);
        internal static readonly Color Faint = Color.FromArgb(170, 170, 170);
        internal static readonly Color Accent = Color.FromArgb(28, 100, 205);
        internal static readonly Color SelectBack = Color.FromArgb(224, 235, 251);
        internal static readonly Color HoverBack = Color.FromArgb(241, 244, 249);
        internal static readonly Color Gold = Color.FromArgb(226, 160, 12);
        internal static readonly Color Line = Color.FromArgb(232, 232, 232);

        private const int MaxVisibleRows = 10;

        private static readonly Regex NumberPattern = new Regex(@"^\s*-?(\d+([.,]\d*)?|[.,]\d+)\s*$");
        private static readonly Regex RangePattern = new Regex(@"^\s*-?[\d.,]+\s*<\s*-?[\d.,]+\s*<\s*-?[\d.,]+\s*$");

        private readonly SearchEngine _engine;
        private readonly UsageStore _store;
        private readonly float _scale;
        private readonly Panel _header;
        private readonly TextBox _box;
        private readonly ModeSwitch _modes;
        private readonly ResultView _view;
        private readonly Panel _footer;
        private readonly Font _nameFont;
        private readonly Font _smallFont;
        private readonly Font _starFont;
        private readonly Font _emptyFont;
        private readonly Dictionary<Guid, Bitmap> _icons = new Dictionary<Guid, Bitmap>();
        private readonly bool _dwmBorder;

        private readonly Point _screenBase;
        private int _sequence;
        private SearchMode _mode = SearchMode.All;
        private List<Row> _rows = new List<Row>();
        private string _lastQuery;
        private string _searchText = "";
        private bool _busy;
        private Point _anchor;
        private bool _placed;
        private List<string> _highlightTokens = new List<string>();
        private string _highlightCompact = "";

        public SearchPopup(SearchEngine engine, UsageStore store, Point screenBase)
        {
            _engine = engine;
            _store = store;
            _screenBase = screenBase;

            using (Graphics g = CreateGraphics())
            {
                _scale = Math.Max(1f, g.DpiX / 96f);
            }

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Text = "Smart Search";
            Font = new Font("Segoe UI", 9f);
            _nameFont = new Font("Segoe UI", 9.25f);
            _smallFont = new Font("Segoe UI", 8f);
            _starFont = new Font("Segoe UI Symbol", 10f);
            _emptyFont = new Font("Segoe UI", 8.75f);

            _dwmBorder = Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22000;
            BackColor = _dwmBorder ? Back : Border;
            Padding = _dwmBorder ? new Padding(0) : new Padding(1);
            Width = S(440);

            // ---- header: magnifier, text box, list switcher
            _header = new Panel();
            _header.Dock = DockStyle.Top;
            _header.Height = S(38);
            _header.BackColor = Back;

            _modes = new ModeSwitch(_scale);
            _modes.Dock = DockStyle.Right;
            _modes.Width = S(4 * 26 + 10);
            _modes.BackColor = Back;
            _modes.ModeChanged += delegate
            {
                _mode = (SearchMode)_modes.Selected;
                RefreshResults();
                _box.Focus();
            };

            Panel boxHost = new Panel();
            boxHost.Dock = DockStyle.Fill;
            boxHost.BackColor = Back;
            boxHost.Padding = new Padding(S(32), S(10), S(4), 0);

            _box = new TextBox();
            _box.Dock = DockStyle.Fill;
            _box.BorderStyle = BorderStyle.None;
            _box.Font = new Font("Segoe UI", 11f);
            _box.ForeColor = Ink;
            _box.BackColor = Back;
            _box.TextChanged += delegate { RefreshResults(); };
            _box.KeyDown += BoxKeyDown;
            boxHost.Controls.Add(_box);
            boxHost.Paint += PaintHeader;

            _header.Controls.Add(boxHost);
            _header.Controls.Add(_modes);

            Panel separator = new Panel();
            separator.Dock = DockStyle.Top;
            separator.Height = 1;
            separator.BackColor = Line;

            // ---- results
            _view = new ResultView(_scale);
            _view.Dock = DockStyle.Fill;
            _view.BackColor = Back;
            _view.ItemHeight = S(30);
            _view.DrawRow = DrawRow;
            _view.DrawEmpty = DrawEmpty;
            _view.SelectionChanged += delegate { _footer.Invalidate(); };
            _view.RowClicked += RowClicked;

            // ---- footer
            _footer = new Panel();
            _footer.Dock = DockStyle.Bottom;
            _footer.Height = S(24);
            _footer.BackColor = Color.FromArgb(245, 245, 245);
            _footer.Paint += PaintFooter;

            Controls.Add(_view);
            Controls.Add(_footer);
            Controls.Add(separator);
            Controls.Add(_header);

            Deactivate += delegate
            {
                if (!_busy && !IsDisposed && !StayOpenForTests)
                {
                    BeginInvoke((Action)Close);
                }
            };
        }

        private int S(float value)
        {
            return (int)Math.Round(value * _scale);
        }

        // ------------------------------------------------------------------ window chrome

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>Windows 11: rounded corners and a DWM-drawn border.</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_dwmBorder)
            {
                return;
            }
            try
            {
                int round = 3; // DWMWCP_ROUNDSMALL
                DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
                int color = Border.R | (Border.G << 8) | (Border.B << 16);
                DwmSetWindowAttribute(Handle, 34, ref color, sizeof(int));
            }
            catch
            {
            }
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            // Magnifier at the left of the text box.
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float r = S(5.5f);
            float cx = S(16), cy = S(18.5f);
            using (Pen p = new Pen(Faint, Math.Max(1.5f, 1.6f * _scale)))
            {
                g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx + r * 0.72f, cy + r * 0.72f, cx + r * 1.6f, cy + r * 1.6f);
            }
        }

        public void ShowAt(Point screen, IWin32Window owner)
        {
            _anchor = screen;
            _placed = true;
            RefreshResults();
            if (owner != null) Show(owner); else Show();
            Activate();
            _box.Focus();
            SendMessage(_box.Handle, 0x1501, (IntPtr)1, "Buscar componente…");
        }

        private int ChromeHeight
        {
            get { return _header.Height + 1 + _footer.Height + Padding.Vertical; }
        }

        private void FitHeight()
        {
            int rows = _rows.Count == 0 ? 3 : Math.Min(MaxVisibleRows, _rows.Count);
            int height = ChromeHeight + rows * _view.ItemHeight + S(4);
            int maxHeight = ChromeHeight + MaxVisibleRows * _view.ItemHeight + S(4);

            // Place once so that the tallest possible window still fits on screen; then only the height changes.
            Rectangle area = Screen.FromPoint(_anchor).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(_anchor.X - S(28), area.Right - Width));
            int y = Math.Max(area.Top, Math.Min(_anchor.Y - S(19), area.Bottom - maxHeight));
            Bounds = new Rectangle(x, y, Width, height);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // ------------------------------------------------------------------ results

        public string Query
        {
            get { return _box.Text; }
            set { _box.Text = value; }
        }

        public SearchMode Mode
        {
            get { return _mode; }
            set
            {
                _modes.Selected = (int)value;
                _mode = value;
                RefreshResults();
            }
        }

        public IList<Row> Rows
        {
            get { return _rows; }
        }

        public int SelectedIndex
        {
            get { return _view.SelectedIndex; }
        }

        internal IntPtr SearchBoxHandle
        {
            get { return _box.Handle; }
        }

        /// <summary>Self-test only: do not close when the window loses focus.</summary>
        internal bool StayOpenForTests;

        public void RefreshResults()
        {
            string query = _box.Text;
            Row current = SelectedRow;
            Guid keep = current != null ? current.ComponentId : Guid.Empty;
            bool queryChanged = !string.Equals(query, _lastQuery);
            _lastQuery = query;

            // Grasshopper's shortcuts first (same parser as the native search box).
            List<Row> rows = new List<Row>();
            AddSpecialRows(query, rows);

            // "name=value": search by name, pass value as the init code (native syntax, e.g. "slider=0<3<9").
            string searchText = query;
            string initCode = null;
            int eq = query.IndexOf('=');
            if (rows.Count == 0 && eq > 0)
            {
                searchText = query.Substring(0, eq);
                initCode = query.Substring(eq + 1).Trim();
            }
            _searchText = searchText;

            SearchEngine.ParsedQuery parsed = SearchEngine.Parse(searchText);
            _highlightTokens = parsed.Tokens.SelectMany(t => Translations.Expand(t)).Distinct().ToList();
            _highlightCompact = parsed.Compact;

            foreach (SearchResult r in _engine.Search(searchText, _mode, _store, _store.MaxResults))
            {
                Row row = new Row();
                row.InitCode = initCode;
                row.Variants.Add(r.Item);
                row.Variants.AddRange(r.Alternatives);
                rows.Add(row);
            }
            _rows = rows;

            int index = 0;
            if (!queryChanged && keep != Guid.Empty)
            {
                index = Math.Max(0, rows.FindIndex(x => x.Variants.Any(v => v.Id == keep)));
            }
            _view.SetRows(rows.Count, rows.Count > 0 ? Math.Min(index, rows.Count - 1) : -1);
            if (_placed)
            {
                FitHeight();
            }
            _modes.Invalidate();
            _footer.Invalidate();
        }

        private void AddSpecialRows(string query, List<Row> rows)
        {
            string q = query.Trim();
            if (q.Length == 0)
            {
                return;
            }
            IGH_DocumentObject implied = SmartSearchHost.CreateImpliedObject(q);
            if (implied != null)
            {
                Row r = new Row();
                r.Implied = implied;
                r.SpecialId = implied.ComponentGuid;
                r.InitCode = q;
                r.SpecialTitle = implied.Name + "  " + q;
                r.SpecialSubtitle = "Atalho do Grasshopper: cria " + implied.Name;
                rows.Add(r);
                return;
            }
            if (SmartSearchHost.HasNativeShortcuts)
            {
                return;
            }
            // Fallback when Grasshopper's parser is not reachable.
            if (NumberPattern.IsMatch(q) || RangePattern.IsMatch(q))
            {
                Row r = new Row();
                r.SpecialId = SmartSearchHost.SliderId;
                r.InitCode = q.Replace(',', '.');
                r.SpecialTitle = "Number Slider = " + q;
                r.SpecialSubtitle = RangePattern.IsMatch(q)
                    ? "Slider com mínimo < valor < máximo"
                    : "Slider com este valor · use 0<5<10 para o intervalo";
                rows.Add(r);
            }
            else if (q.StartsWith("\"", StringComparison.Ordinal) && q.Length > 1)
            {
                string text = q.Substring(1);
                if (text.EndsWith("\"", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1);
                Row r = new Row();
                r.SpecialId = SmartSearchHost.PanelId;
                r.InitCode = text;
                r.SpecialTitle = "Panel “" + text + "”";
                r.SpecialSubtitle = "Painel com este texto";
                rows.Add(r);
            }
        }

        private Row SelectedRow
        {
            get
            {
                int i = _view.SelectedIndex;
                return i >= 0 && i < _rows.Count ? _rows[i] : null;
            }
        }

        // ------------------------------------------------------------------ actions

        public bool Commit(bool keepOpen)
        {
            Row row = SelectedRow;
            if (row == null || InsertRequested == null)
            {
                return false;
            }
            _busy = true;
            bool ok;
            try
            {
                ok = InsertRequested(row, _screenBase, _sequence, _searchText);
            }
            finally
            {
                _busy = false;
            }
            if (!ok)
            {
                return false;
            }
            if (keepOpen)
            {
                _sequence++;
                RefreshResults();
                _box.SelectAll();
                Activate();
                _box.Focus();
            }
            else
            {
                Close();
            }
            return true;
        }

        private void ToggleFavorite()
        {
            Row row = SelectedRow;
            if (row == null || row.IsSpecial)
            {
                return;
            }
            _store.ToggleFavorite(row.ComponentId);
            _store.Save();
            RefreshResults();
        }

        private void MoveFavorite(int direction)
        {
            Row row = SelectedRow;
            if (row == null || row.IsSpecial || _mode != SearchMode.Favorites || !_store.IsFavorite(row.ComponentId))
            {
                return;
            }
            _store.MoveFavorite(row.ComponentId, direction);
            _store.Save();
            RefreshResults();
        }

        private void Forget()
        {
            Row row = SelectedRow;
            if (row == null || row.IsSpecial)
            {
                return;
            }
            _store.Forget(row.ComponentId);
            _store.Save();
            RefreshResults();
        }

        /// <summary>Cycles between components that share the selected row's name.</summary>
        private void CycleVariant(int direction)
        {
            Row row = SelectedRow;
            if (row == null || row.Variants.Count < 2)
            {
                return;
            }
            row.Variant = (row.Variant + direction + row.Variants.Count) % row.Variants.Count;
            _view.Invalidate();
            _footer.Invalidate();
        }

        private void SetMode(int mode)
        {
            _modes.Selected = (mode + 4) % 4;
            _mode = (SearchMode)_modes.Selected;
            RefreshResults();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Only runs when the host message loop does WinForms preprocessing (Rhino usually does not).
            if (HandleKey(keyData, true))
            {
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// Keys reach the text box as plain WM_KEYDOWN inside Rhino, so they are handled here. The action runs
        /// after the key message finishes, because Enter/Esc close (dispose) the window.
        /// </summary>
        private void BoxKeyDown(object sender, KeyEventArgs e)
        {
            Keys key = e.KeyData;
            if (!HandleKey(key, false))
            {
                return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            BeginInvoke((Action)delegate
            {
                if (!IsDisposed) HandleKey(key, true);
            });
        }

        private bool HandleKey(Keys keyData, bool execute)
        {
            switch (keyData)
            {
                case Keys.Escape: case Keys.Enter: case Keys.Shift | Keys.Enter: case Keys.Down: case Keys.Up:
                case Keys.PageDown: case Keys.PageUp: case Keys.Control | Keys.Home: case Keys.Control | Keys.End:
                case Keys.Tab: case Keys.Shift | Keys.Tab: case Keys.Control | Keys.D1: case Keys.Control | Keys.D2:
                case Keys.Control | Keys.D3: case Keys.Control | Keys.D4: case Keys.Control | Keys.D:
                case Keys.Alt | Keys.Right: case Keys.Alt | Keys.Left: case Keys.Alt | Keys.Up: case Keys.Alt | Keys.Down:
                case Keys.Control | Keys.Delete: case Keys.Control | Keys.N:
                    if (execute) ExecuteKey(keyData);
                    return true;
                default:
                    return false;
            }
        }

        private void ExecuteKey(Keys keyData)
        {
            int page = Math.Max(1, _view.VisibleRows - 1);
            switch (keyData)
            {
                case Keys.Escape: Close(); break;
                case Keys.Enter: Commit(false); break;
                case Keys.Shift | Keys.Enter: Commit(true); break;
                case Keys.Down: _view.MoveSelection(1, true); break;
                case Keys.Up: _view.MoveSelection(-1, true); break;
                case Keys.PageDown: _view.MoveSelection(page, false); break;
                case Keys.PageUp: _view.MoveSelection(-page, false); break;
                case Keys.Control | Keys.Home: _view.MoveSelection(-100000, false); break;
                case Keys.Control | Keys.End: _view.MoveSelection(100000, false); break;
                case Keys.Tab: SetMode(_modes.Selected + 1); break;
                case Keys.Shift | Keys.Tab: SetMode(_modes.Selected - 1); break;
                case Keys.Control | Keys.D1:
                case Keys.Control | Keys.D2:
                case Keys.Control | Keys.D3:
                case Keys.Control | Keys.D4:
                    SetMode((int)(keyData & Keys.KeyCode) - (int)Keys.D1);
                    break;
                case Keys.Control | Keys.D: ToggleFavorite(); break;
                case Keys.Alt | Keys.Right: CycleVariant(1); break;
                case Keys.Alt | Keys.Left: CycleVariant(-1); break;
                case Keys.Alt | Keys.Up: MoveFavorite(-1); break;
                case Keys.Alt | Keys.Down: MoveFavorite(1); break;
                case Keys.Control | Keys.Delete: Forget(); break;
                case Keys.Control | Keys.N:
                    Close();
                    if (NativeRequested != null) NativeRequested(this, EventArgs.Empty);
                    break;
            }
        }

        // ------------------------------------------------------------------ mouse

        private Rectangle StarRect(Rectangle row)
        {
            int size = S(22);
            return new Rectangle(row.Right - size - S(8), row.Top + (row.Height - size) / 2, size, size);
        }

        private Rectangle VariantRect(Graphics g, Rectangle row, Row r)
        {
            if (r.Variants.Count < 2)
            {
                return Rectangle.Empty;
            }
            string chip = (r.Variant + 1) + "/" + r.Variants.Count;
            Size size = TextRenderer.MeasureText(g, chip, _smallFont, Size.Empty, TextFormatFlags.NoPadding);
            Rectangle star = StarRect(row);
            int w = size.Width + S(10);
            int h = S(16);
            return new Rectangle(star.Left - w - S(4), row.Top + (row.Height - h) / 2, w, h);
        }

        private void RowClicked(int index, MouseEventArgs e)
        {
            Row row = _rows[index];
            Rectangle bounds = _view.RowBounds(index);
            if (e.Button == MouseButtons.Right)
            {
                if (!row.IsSpecial) ShowRowMenu(row, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            bool star = !row.IsSpecial && StarRect(bounds).Contains(e.Location);
            bool variant;
            using (Graphics g = _view.CreateGraphics())
            {
                variant = VariantRect(g, bounds, row).Contains(e.Location);
            }
            bool keep = (ModifierKeys & Keys.Shift) == Keys.Shift;
            BeginInvoke((Action)delegate
            {
                if (IsDisposed) return;
                if (star) ToggleFavorite();
                else if (variant) CycleVariant(1);
                else Commit(keep);
            });
        }

        private void ShowRowMenu(Row row, Point location)
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            bool fav = _store.IsFavorite(row.ComponentId);
            menu.Items.Add("Inserir", null, delegate { Commit(false); });
            menu.Items.Add("Inserir e continuar", null, delegate { Commit(true); });
            menu.Items.Add(fav ? "Remover dos favoritos" : "Adicionar aos favoritos", null, delegate { ToggleFavorite(); });
            if (fav && _mode == SearchMode.Favorites)
            {
                menu.Items.Add("Mover para cima (Alt+↑)", null, delegate { MoveFavorite(-1); });
                menu.Items.Add("Mover para baixo (Alt+↓)", null, delegate { MoveFavorite(1); });
            }
            if (row.Variants.Count > 1)
            {
                ToolStripMenuItem versions = new ToolStripMenuItem("Outras versões com este nome (Alt+→)");
                for (int i = 0; i < row.Variants.Count; i++)
                {
                    int v = i;
                    SearchItem item = row.Variants[i];
                    ToolStripMenuItem entry = new ToolStripMenuItem(
                        item.Name + "  —  " + Path(item) + (item.NickName.Length > 0 ? "  (" + item.NickName + ")" : ""),
                        null, delegate
                        {
                            row.Variant = v;
                            Commit(false);
                        });
                    entry.Checked = i == row.Variant;
                    versions.DropDownItems.Add(entry);
                }
                menu.Items.Add(versions);
            }
            if (_store.UseCount(row.ComponentId) > 0)
            {
                menu.Items.Add("Esquecer histórico deste item", null, delegate { Forget(); });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Copiar nome", null, delegate { Clipboard.SetText(row.Item.Name); });
            menu.Items.Add("Copiar GUID", null, delegate { Clipboard.SetText(row.ComponentId.ToString()); });
            _busy = true;
            menu.Closed += delegate { _busy = false; _box.Focus(); };
            menu.Show(_view, location);
        }

        // ------------------------------------------------------------------ drawing

        private static string Path(SearchItem item)
        {
            return item.Category + (item.SubCategory.Length > 0 ? " › " + item.SubCategory : "");
        }

        private Bitmap IconFor(Guid id)
        {
            Bitmap icon;
            if (_icons.TryGetValue(id, out icon))
            {
                return icon;
            }
            icon = null;
            try
            {
                SearchItem item = _engine.Find(id);
                IGH_ObjectProxy proxy = item != null ? item.Tag as IGH_ObjectProxy : null;
                if (proxy != null) icon = proxy.Icon;
            }
            catch
            {
                icon = null;
            }
            _icons[id] = icon;
            return icon;
        }

        private static readonly TextFormatFlags LineFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private void DrawRow(Graphics g, int index, Rectangle b, bool selected, bool hover)
        {
            Row row = _rows[index];
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            if (selected || hover)
            {
                Rectangle pill = new Rectangle(b.X + S(4), b.Y + 1, b.Width - S(8), b.Height - 2);
                using (GraphicsPath path = RoundRect(pill, S(5)))
                using (SolidBrush fill = new SolidBrush(selected ? SelectBack : HoverBack))
                {
                    g.FillPath(fill, path);
                }
            }

            int iconSize = S(20);
            Rectangle iconRect = new Rectangle(b.X + S(12), b.Y + (b.Height - iconSize) / 2, iconSize, iconSize);
            Bitmap icon = IconFor(row.ComponentId);
            if (icon != null)
            {
                g.DrawImage(icon, iconRect);
            }
            else
            {
                using (Pen p = new Pen(Faint))
                {
                    g.DrawRectangle(p, iconRect);
                }
            }

            int x = iconRect.Right + S(10);
            Rectangle star = StarRect(b);
            int right = star.Left - S(4);

            if (row.IsSpecial)
            {
                TextRenderer.DrawText(g, row.SpecialTitle, _nameFont, new Rectangle(x, b.Y, right - x, b.Height), Ink, LineFlags | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, "Enter ↵", _smallFont, new Rectangle(b.X, b.Y, star.Right - b.X, b.Height), Muted,
                    LineFlags | TextFormatFlags.Right);
                return;
            }

            SearchItem item = row.Item;
            bool fav = _store.IsFavorite(item.Id);
            if (fav || selected || hover)
            {
                TextRenderer.DrawText(g, fav ? "★" : "☆", _starFont, star, fav ? Gold : Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            Rectangle chip = VariantRect(g, b, row);
            if (!chip.IsEmpty)
            {
                using (GraphicsPath path = RoundRect(chip, chip.Height / 2))
                using (SolidBrush fill = new SolidBrush(selected ? Color.FromArgb(205, 220, 245) : Color.FromArgb(234, 234, 234)))
                {
                    g.FillPath(fill, path);
                }
                TextRenderer.DrawText(g, (row.Variant + 1) + "/" + row.Variants.Count, _smallFont, chip, Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                right = chip.Left - S(6);
            }

            // Category on the right, at most ~40% of the row.
            string path2 = Path(item) + (item.Obsolete ? " (obsoleto)" : "");
            int catMax = (int)((right - x) * 0.42);
            Size catSize = TextRenderer.MeasureText(g, path2, _smallFont, Size.Empty, TextFormatFlags.NoPadding);
            int catWidth = Math.Min(catMax, catSize.Width);
            Rectangle catRect = new Rectangle(right - catWidth, b.Y, catWidth, b.Height);
            TextRenderer.DrawText(g, path2, _smallFont, catRect, selected ? Muted : Faint, LineFlags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
            right = catRect.Left - S(10);

            // Name with matched parts highlighted, then nickname.
            int nameEnd = DrawHighlighted(g, item.Name, x, b, right);
            if (!string.IsNullOrEmpty(item.NickName) && !item.NickName.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
            {
                int nx = nameEnd + S(6);
                if (right - nx > S(24))
                {
                    TextRenderer.DrawText(g, item.NickName, _smallFont, new Rectangle(nx, b.Y + 1, right - nx, b.Height), Muted,
                        LineFlags | TextFormatFlags.EndEllipsis);
                }
            }
        }

        /// <summary>Draws the name, coloring the characters matched by the query. Returns the right edge.</summary>
        private int DrawHighlighted(Graphics g, string name, int x, Rectangle b, int right)
        {
            bool[] mask = MatchMask(name);
            Size full = TextRenderer.MeasureText(g, name, _nameFont, Size.Empty, TextFormatFlags.NoPadding);
            if (x + full.Width > right || !mask.Any(m => m))
            {
                Rectangle r = new Rectangle(x, b.Y, Math.Max(0, right - x), b.Height);
                TextRenderer.DrawText(g, name, _nameFont, r, Ink, LineFlags | TextFormatFlags.EndEllipsis);
                return Math.Min(right, x + full.Width);
            }
            int cx = x;
            int i = 0;
            while (i < name.Length)
            {
                int j = i;
                while (j < name.Length && mask[j] == mask[i]) j++;
                string run = name.Substring(i, j - i);
                Size s = TextRenderer.MeasureText(g, run, _nameFont, Size.Empty, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, run, _nameFont, new Rectangle(cx, b.Y, s.Width + 2, b.Height), mask[i] ? Accent : Ink, LineFlags);
                cx += s.Width;
                i = j;
            }
            return cx;
        }

        private bool[] MatchMask(string name)
        {
            bool[] mask = new bool[name.Length];
            if (_highlightTokens.Count == 0)
            {
                return mask;
            }
            string lower = SmartSearch.Text.RemoveDiacritics(name).ToLowerInvariant();
            if (lower.Length != name.Length)
            {
                return mask;
            }
            List<int> starts = new List<int>();
            for (int i = 0; i < name.Length; i++)
            {
                if (!char.IsLetterOrDigit(name[i])) continue;
                if (i == 0 || !char.IsLetterOrDigit(name[i - 1]) || (char.IsUpper(name[i]) && char.IsLower(name[i - 1])))
                {
                    starts.Add(i);
                }
            }
            foreach (string token in _highlightTokens)
            {
                bool found = false;
                foreach (int s in starts)
                {
                    if (s + token.Length <= lower.Length && string.CompareOrdinal(lower, s, token, 0, token.Length) == 0)
                    {
                        for (int k = 0; k < token.Length; k++) mask[s + k] = true;
                        found = true;
                    }
                }
                if (!found && token.Length >= 3)
                {
                    int at = lower.IndexOf(token, StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        for (int k = 0; k < token.Length; k++) mask[at + k] = true;
                    }
                }
            }
            if (!mask.Any(m => m) && _highlightCompact.Length >= 2 && _highlightCompact.Length <= starts.Count)
            {
                // Acronym: "dc" -> D(ivide) C(urve)
                string initials = new string(starts.Select(s => lower[s]).ToArray());
                if (initials.StartsWith(_highlightCompact, StringComparison.Ordinal))
                {
                    for (int k = 0; k < _highlightCompact.Length; k++) mask[starts[k]] = true;
                }
            }
            return mask;
        }

        private void DrawEmpty(Graphics g, Rectangle area)
        {
            string query = _box.Text.Trim();
            string text;
            if (query.Length > 0)
            {
                text = "Nada para “" + query + "”. Tente uma sigla (dc), outra palavra ou Tab.";
            }
            else
            {
                switch (_mode)
                {
                    case SearchMode.Favorites:
                        text = "Sem favoritos. Selecione um resultado e aperte Ctrl+D.";
                        break;
                    case SearchMode.Recent:
                    case SearchMode.MostUsed:
                        text = "Sem histórico ainda. O que você inserir aparece aqui.";
                        break;
                    default:
                        text = "Digite para buscar. Favoritos e mais usados aparecem aqui.";
                        break;
                }
            }
            TextRenderer.DrawText(g, text, _emptyFont, new Rectangle(area.X + S(16), area.Y, area.Width - S(32), area.Height), Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        private void PaintFooter(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(S(12), 0, _footer.Width - S(24), _footer.Height);
            Row row = SelectedRow;
            string right;
            string left;
            if (row == null)
            {
                left = "";
                right = "Tab listas · #categoria filtra · Ctrl+N busca nativa";
            }
            else if (row.IsSpecial)
            {
                left = row.SpecialSubtitle;
                right = "Shift+Enter insere vários";
            }
            else
            {
                SearchItem item = row.Item;
                left = item.Description.Replace("\r", " ").Replace("\n", " ");
                int count = _store.UseCount(item.Id);
                if (count > 0)
                {
                    right = count + "× · " + Ago(_store.LastUsed(item.Id));
                }
                else if (row.Variants.Count > 1)
                {
                    right = "Alt+→ outra versão";
                }
                else
                {
                    right = "Ctrl+D ★";
                }
            }
            Size rs = TextRenderer.MeasureText(g, right, _smallFont, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, right, _smallFont, new Rectangle(r.Right - rs.Width, r.Y, rs.Width, r.Height), Faint, LineFlags);
            TextRenderer.DrawText(g, left, _smallFont, new Rectangle(r.X, r.Y, Math.Max(0, r.Width - rs.Width - S(12)), r.Height), Muted,
                LineFlags | TextFormatFlags.EndEllipsis);
        }

        private static string Ago(DateTime utc)
        {
            TimeSpan span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 1) return "agora";
            if (span.TotalHours < 1) return "há " + (int)span.TotalMinutes + " min";
            if (span.TotalDays < 1) return "há " + (int)span.TotalHours + " h";
            if (span.TotalDays < 60) return "há " + (int)span.TotalDays + " d";
            return utc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
        }

        internal static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _nameFont.Dispose();
                _smallFont.Dispose();
                _starFont.Dispose();
                _emptyFont.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ result list

        /// <summary>Virtual list with smooth owner drawing and a thin scrollbar.</summary>
        private sealed class ResultView : Control
        {
            public delegate void RowPainter(Graphics g, int index, Rectangle bounds, bool selected, bool hover);
            public delegate void RowClick(int index, MouseEventArgs e);

            public RowPainter DrawRow;
            public Action<Graphics, Rectangle> DrawEmpty;
            public event EventHandler SelectionChanged;
            public event RowClick RowClicked;
            public int ItemHeight = 30;

            private readonly float _scale;
            private int _count;
            private int _selected = -1;
            private int _hover = -1;
            private int _top;
            private Point _lastMouse;

            public ResultView(float scale)
            {
                _scale = scale;
                // Not selectable: the text box keeps the keyboard focus while the mouse uses the list.
                SetStyle(ControlStyles.Selectable, false);
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public int SelectedIndex
            {
                get { return _selected; }
            }

            public int VisibleRows
            {
                get { return Math.Max(1, (ClientSize.Height - Pad * 2) / ItemHeight); }
            }

            private int Pad
            {
                get { return (int)Math.Round(2 * _scale); }
            }

            public void SetRows(int count, int selected)
            {
                _count = count;
                _top = 0;
                _hover = -1;
                _selected = selected;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }

            public Rectangle RowBounds(int index)
            {
                return new Rectangle(0, Pad + (index - _top) * ItemHeight, ClientSize.Width - ScrollWidth, ItemHeight);
            }

            private int ScrollWidth
            {
                get { return _count > VisibleRows ? (int)Math.Round(8 * _scale) : 0; }
            }

            public void MoveSelection(int delta, bool wrap)
            {
                if (_count == 0) return;
                int i = _selected < 0 ? 0 : _selected + delta;
                if (wrap)
                {
                    i = (i % _count + _count) % _count;
                }
                else
                {
                    i = Math.Max(0, Math.Min(_count - 1, i));
                }
                Select(i);
            }

            private void Select(int index)
            {
                if (index == _selected) return;
                _selected = index;
                EnsureVisible(index);
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }

            private void EnsureVisible(int index)
            {
                if (index < _top) _top = index;
                else if (index >= _top + VisibleRows) _top = index - VisibleRows + 1;
                ClampTop();
            }

            private void ClampTop()
            {
                _top = Math.Max(0, Math.Min(_top, Math.Max(0, _count - VisibleRows)));
            }

            private int IndexAt(Point p)
            {
                if (p.Y < Pad) return -1;
                int i = _top + (p.Y - Pad) / ItemHeight;
                return i >= 0 && i < _count && p.X < ClientSize.Width - ScrollWidth ? i : -1;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(BackColor);
                if (_count == 0)
                {
                    if (DrawEmpty != null) DrawEmpty(g, ClientRectangle);
                    return;
                }
                int last = Math.Min(_count, _top + VisibleRows + 1);
                for (int i = _top; i < last; i++)
                {
                    Rectangle b = RowBounds(i);
                    if (b.Top >= ClientSize.Height) break;
                    if (DrawRow != null) DrawRow(g, i, b, i == _selected, i == _hover);
                }
                if (ScrollWidth > 0)
                {
                    int track = ClientSize.Height - Pad * 2;
                    int thumb = Math.Max((int)(20 * _scale), track * VisibleRows / _count);
                    int y = Pad + (track - thumb) * _top / Math.Max(1, _count - VisibleRows);
                    Rectangle r = new Rectangle(ClientSize.Width - (int)(6 * _scale), y, (int)Math.Max(3, 3 * _scale), thumb);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = RoundRect(r, r.Width / 2))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 200, 200)))
                    {
                        g.FillPath(b, path);
                    }
                }
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                _top -= Math.Sign(e.Delta) * 3;
                ClampTop();
                _hover = IndexAt(e.Location);
                Invalidate();
                base.OnMouseWheel(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (e.Location != _lastMouse)
                {
                    _lastMouse = e.Location;
                    int h = IndexAt(e.Location);
                    if (h != _hover)
                    {
                        _hover = h;
                        Invalidate();
                    }
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _hover = -1;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                int i = IndexAt(e.Location);
                if (i < 0) return;
                Select(i);
                if (RowClicked != null) RowClicked(i, e);
            }
        }

        // ------------------------------------------------------------------ list switcher

        /// <summary>Four icon buttons: all, favorites, recent, most used.</summary>
        private sealed class ModeSwitch : Control
        {
            private static readonly string[] Tips =
            {
                "Todos (Ctrl+1)", "Favoritos (Ctrl+2)", "Recentes (Ctrl+3)", "Mais usados (Ctrl+4)"
            };

            private readonly float _scale;
            private readonly ToolTip _tip = new ToolTip();
            private int _selected;
            private int _hover = -1;
            public event EventHandler ModeChanged;

            public ModeSwitch(float scale)
            {
                _scale = scale;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Hand;
            }

            public int Selected
            {
                get { return _selected; }
                set { _selected = value; Invalidate(); }
            }

            private Rectangle Button(int i)
            {
                int w = (int)Math.Round(26 * _scale);
                int h = (int)Math.Round(24 * _scale);
                return new Rectangle(i * w + (int)(2 * _scale), (Height - h) / 2, w - (int)(2 * _scale), h);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(BackColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 4; i++)
                {
                    Rectangle r = Button(i);
                    bool sel = i == _selected;
                    if (sel || i == _hover)
                    {
                        using (GraphicsPath path = RoundRect(r, (int)(5 * _scale)))
                        using (SolidBrush b = new SolidBrush(sel ? SelectBack : HoverBack))
                        {
                            g.FillPath(b, path);
                        }
                    }
                    DrawGlyph(g, i, r, sel ? Accent : (i == _hover ? Ink : Muted));
                }
            }

            private void DrawGlyph(Graphics g, int kind, Rectangle r, Color color)
            {
                float s = _scale;
                float cx = r.X + r.Width / 2f;
                float cy = r.Y + r.Height / 2f;
                using (Pen pen = new Pen(color, 1.5f * s))
                using (SolidBrush brush = new SolidBrush(color))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    switch (kind)
                    {
                        case 0: // list
                            for (int k = -1; k <= 1; k++)
                            {
                                float y = cy + k * 4.5f * s;
                                g.FillEllipse(brush, cx - 6.5f * s, y - 1.2f * s, 2.4f * s, 2.4f * s);
                                g.DrawLine(pen, cx - 2.5f * s, y, cx + 6.5f * s, y);
                            }
                            break;
                        case 1: // star
                            PointF[] pts = new PointF[10];
                            for (int k = 0; k < 10; k++)
                            {
                                double a = -Math.PI / 2 + k * Math.PI / 5;
                                float rad = (k % 2 == 0 ? 7.5f : 3.2f) * s;
                                pts[k] = new PointF(cx + (float)Math.Cos(a) * rad, cy + 0.5f * s + (float)Math.Sin(a) * rad);
                            }
                            g.FillPolygon(brush, pts);
                            break;
                        case 2: // clock
                            float cr = 6.5f * s;
                            g.DrawEllipse(pen, cx - cr, cy - cr, 2 * cr, 2 * cr);
                            g.DrawLine(pen, cx, cy, cx, cy - 4f * s);
                            g.DrawLine(pen, cx, cy, cx + 3f * s, cy + 1.5f * s);
                            break;
                        default: // bars
                            float[] hs = { 5f, 9f, 13f };
                            for (int k = 0; k < 3; k++)
                            {
                                float bx = cx - 6f * s + k * 4.5f * s;
                                float bh = hs[k] * s;
                                g.FillRectangle(brush, bx, cy + 6.5f * s - bh, 3f * s, bh);
                            }
                            break;
                    }
                }
            }

            private int HitTest(Point p)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (Button(i).Contains(p)) return i;
                }
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = HitTest(e.Location);
                if (h != _hover)
                {
                    _hover = h;
                    Invalidate();
                    _tip.SetToolTip(this, h >= 0 ? Tips[h] : "");
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _hover = -1;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                int h = HitTest(e.Location);
                if (h >= 0)
                {
                    _selected = h;
                    Invalidate();
                    if (ModeChanged != null) ModeChanged(this, EventArgs.Empty);
                }
                base.OnMouseDown(e);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) _tip.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
