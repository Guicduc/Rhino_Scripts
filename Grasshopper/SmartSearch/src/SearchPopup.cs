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
    /// <summary>The search window: text box, list tabs, owner drawn result list and a details footer.</summary>
    internal sealed class SearchPopup : Form
    {
        public sealed class Row
        {
            public SearchItem Item;
            public Guid ComponentId;
            public string InitCode;
            public string SpecialTitle;
            public string SpecialSubtitle;

            public bool IsSpecial
            {
                get { return SpecialTitle != null; }
            }
        }

        public delegate bool InsertHandler(Row row, PointF pivot, string query);

        public event InsertHandler InsertRequested;
        public event EventHandler NativeRequested;

        private static readonly string[] ModeNames = { "Todos", "★ Favoritos", "Recentes", "Mais usados" };

        private static readonly Color Border = Color.FromArgb(150, 150, 150);
        private static readonly Color Back = Color.White;
        private static readonly Color Ink = Color.FromArgb(30, 30, 30);
        private static readonly Color Muted = Color.FromArgb(120, 120, 120);
        private static readonly Color Accent = Color.FromArgb(38, 110, 210);
        private static readonly Color SelectBack = Color.FromArgb(222, 234, 252);
        private static readonly Color HoverBack = Color.FromArgb(242, 246, 252);
        private static readonly Color Gold = Color.FromArgb(232, 168, 20);
        private static readonly Color FooterBack = Color.FromArgb(246, 246, 246);

        private static readonly Regex NumberPattern = new Regex(@"^\s*-?(\d+([.,]\d*)?|[.,]\d+)\s*$");
        private static readonly Regex RangePattern = new Regex(@"^\s*-?[\d.,]+\s*<\s*-?[\d.,]+\s*<\s*-?[\d.,]+\s*$");

        private readonly SearchEngine _engine;
        private readonly UsageStore _store;
        private readonly float _scale;
        private readonly TextBox _box;
        private readonly ModeStrip _modes;
        private readonly ResultList _list;
        private readonly Label _empty;
        private readonly Label _details;
        private readonly Label _hints;
        private readonly Font _nameFont;
        private readonly Font _smallFont;
        private readonly Font _starFont;
        private readonly Dictionary<Guid, Bitmap> _icons = new Dictionary<Guid, Bitmap>();

        private PointF _pivot;
        private SearchMode _mode = SearchMode.All;
        private List<Row> _rows = new List<Row>();
        private int _hover = -1;
        private Point _lastMouse;
        private bool _busy;

        public SearchPopup(SearchEngine engine, UsageStore store, PointF canvasPivot)
        {
            _engine = engine;
            _store = store;
            _pivot = canvasPivot;

            using (Graphics g = CreateGraphics())
            {
                _scale = Math.Max(1f, g.DpiX / 96f);
            }

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            BackColor = Border;
            Padding = new Padding(1);
            Size = new Size(S(560), S(470));
            Text = "Smart Search";

            Font baseFont = new Font("Segoe UI", 9f);
            Font = baseFont;
            _nameFont = new Font("Segoe UI Semibold", 9.75f);
            _smallFont = new Font("Segoe UI", 8.25f);
            _starFont = new Font("Segoe UI Symbol", 11f);

            // Result list (fills)
            _list = new ResultList();
            _list.Dock = DockStyle.Fill;
            _list.BorderStyle = BorderStyle.None;
            _list.BackColor = Back;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = S(40);
            _list.IntegralHeight = false;
            _list.DrawItem += DrawRow;
            _list.MouseMove += ListMouseMove;
            _list.MouseLeave += delegate { SetHover(-1); };
            _list.MouseDown += ListMouseDown;
            _list.SelectedIndexChanged += delegate { UpdateDetails(); };

            _empty = new Label();
            _empty.Dock = DockStyle.Fill;
            _empty.BackColor = Back;
            _empty.ForeColor = Muted;
            _empty.TextAlign = ContentAlignment.MiddleCenter;
            _empty.Padding = new Padding(S(30));
            _empty.Visible = false;

            // Footer
            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = S(62);
            footer.BackColor = FooterBack;
            footer.Padding = new Padding(S(10), S(6), S(10), S(4));

            _details = new Label();
            _details.Dock = DockStyle.Fill;
            _details.ForeColor = Ink;
            _details.AutoEllipsis = true;

            _hints = new Label();
            _hints.Dock = DockStyle.Bottom;
            _hints.Height = S(18);
            _hints.ForeColor = Muted;
            _hints.Font = _smallFont;
            _hints.Text = "Enter inserir · Shift+Enter inserir vários · Ctrl+D favoritar · Tab trocar lista · #categoria filtra";
            footer.Controls.Add(_details);
            footer.Controls.Add(_hints);

            // Mode tabs
            _modes = new ModeStrip(ModeNames, _scale);
            _modes.Dock = DockStyle.Top;
            _modes.Height = S(30);
            _modes.BackColor = Back;
            _modes.ModeChanged += delegate { _mode = (SearchMode)_modes.Selected; RefreshResults(); _box.Focus(); };

            // Search box
            Panel boxPanel = new Panel();
            boxPanel.Dock = DockStyle.Top;
            boxPanel.Height = S(44);
            boxPanel.BackColor = Back;
            boxPanel.Padding = new Padding(S(12), S(11), S(12), S(4));

            _box = new TextBox();
            _box.Dock = DockStyle.Fill;
            _box.BorderStyle = BorderStyle.None;
            _box.Font = new Font("Segoe UI", 12.5f);
            _box.ForeColor = Ink;
            _box.BackColor = Back;
            _box.TextChanged += delegate { RefreshResults(); };
            boxPanel.Controls.Add(_box);

            Panel separator = new Panel();
            separator.Dock = DockStyle.Top;
            separator.Height = 1;
            separator.BackColor = Color.FromArgb(225, 225, 225);

            Controls.Add(_list);
            Controls.Add(_empty);
            Controls.Add(footer);
            Controls.Add(separator);
            Controls.Add(_modes);
            Controls.Add(boxPanel);

            Deactivate += delegate
            {
                if (!_busy && !IsDisposed)
                {
                    BeginInvoke((Action)Close);
                }
            };
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        public void ShowAt(Point screen, IWin32Window owner)
        {
            Rectangle area = Screen.FromPoint(screen).WorkingArea;
            int x = screen.X - S(24);
            int y = screen.Y - S(22);
            x = Math.Max(area.Left, Math.Min(x, area.Right - Width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - Height));
            Location = new Point(x, y);
            RefreshResults();
            if (owner != null)
            {
                Show(owner);
            }
            else
            {
                Show();
            }
            Activate();
            _box.Focus();
            SendMessage(_box.Handle, 0x1501, (IntPtr)1, "Buscar componente…  (pt ou en, sigla, apelido)");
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
            set { _modes.Selected = (int)value; _mode = value; RefreshResults(); }
        }

        public IList<Row> Rows
        {
            get { return _rows; }
        }

        public void RefreshResults()
        {
            string query = _box.Text;
            Guid keep = SelectedRow != null ? SelectedRow.ComponentId : Guid.Empty;
            bool queryChanged = !string.Equals(query, _lastQuery);
            _lastQuery = query;

            List<Row> rows = new List<Row>();
            AddSpecialRows(query, rows);
            foreach (SearchResult r in _engine.Search(query, _mode, _store, _store.MaxResults))
            {
                Row row = new Row();
                row.Item = r.Item;
                row.ComponentId = r.Item.Id;
                rows.Add(row);
            }
            _rows = rows;

            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (Row row in rows)
            {
                _list.Items.Add(row);
            }
            _list.EndUpdate();

            int index = 0;
            if (!queryChanged && keep != Guid.Empty)
            {
                index = Math.Max(0, rows.FindIndex(x => x.ComponentId == keep));
            }
            if (rows.Count > 0)
            {
                _list.SelectedIndex = Math.Min(index, rows.Count - 1);
            }

            bool empty = rows.Count == 0;
            _empty.Visible = empty;
            _list.Visible = !empty;
            if (empty)
            {
                _empty.Text = EmptyText(query);
            }
            _modes.Counts = new[]
            {
                -1,
                _store.Entries.Count(e => e.Favorite && _engine.Find(e.Id) != null),
                -1,
                -1
            };
            _modes.Invalidate();
            UpdateDetails();
        }

        private string _lastQuery;

        private string EmptyText(string query)
        {
            if (query.Trim().Length > 0)
            {
                return "Nada encontrado para “" + query.Trim() + "”.\n\nTente outra palavra, uma sigla (dc = Divide Curve)\nou Tab para mudar de lista. Ctrl+N abre a busca nativa.";
            }
            switch (_mode)
            {
                case SearchMode.Favorites:
                    return "Nenhum favorito ainda.\n\nSelecione um resultado e aperte Ctrl+D\nou clique na estrela ☆.";
                case SearchMode.Recent:
                case SearchMode.MostUsed:
                    return "Sem histórico ainda.\nOs componentes que você inserir aparecem aqui.";
                default:
                    return "Digite para buscar.\n\nSeus favoritos e componentes mais usados\naparecem aqui quando a busca está vazia.";
            }
        }

        private void AddSpecialRows(string query, List<Row> rows)
        {
            string q = query.Trim();
            if (q.Length == 0)
            {
                return;
            }
            if (NumberPattern.IsMatch(q) || RangePattern.IsMatch(q))
            {
                Row r = new Row();
                r.ComponentId = SmartSearchHost.SliderId;
                r.InitCode = q.Replace(',', '.');
                r.SpecialTitle = "Number Slider = " + q;
                r.SpecialSubtitle = RangePattern.IsMatch(q) ? "Slider com mínimo < valor < máximo" : "Slider com este valor (use 0<5<10 para definir o intervalo)";
                rows.Add(r);
            }
            else if (q.StartsWith("\"", StringComparison.Ordinal) && q.Length > 1)
            {
                string text = q.Substring(1);
                if (text.EndsWith("\"", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1);
                Row r = new Row();
                r.ComponentId = SmartSearchHost.PanelId;
                r.InitCode = text;
                r.SpecialTitle = "Panel: “" + text + "”";
                r.SpecialSubtitle = "Painel com este texto";
                rows.Add(r);
            }
        }

        private Row SelectedRow
        {
            get
            {
                int i = _list.SelectedIndex;
                return i >= 0 && i < _rows.Count ? _rows[i] : null;
            }
        }

        private void UpdateDetails()
        {
            Row row = SelectedRow;
            if (row == null)
            {
                _details.Text = "";
                return;
            }
            if (row.IsSpecial)
            {
                _details.Text = row.SpecialSubtitle;
                return;
            }
            SearchItem item = row.Item;
            string path = item.Category + (item.SubCategory.Length > 0 ? " › " + item.SubCategory : "");
            string uses = "";
            int count = _store.UseCount(item.Id);
            if (count > 0)
            {
                uses = "  ·  usado " + count + "x, último " + Ago(_store.LastUsed(item.Id));
            }
            _details.Text = path + uses + "\n" + item.Description.Replace("\r", " ").Replace("\n", " ");
        }

        private static string Ago(DateTime utc)
        {
            TimeSpan span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 1) return "agora";
            if (span.TotalHours < 1) return "há " + (int)span.TotalMinutes + " min";
            if (span.TotalDays < 1) return "há " + (int)span.TotalHours + " h";
            if (span.TotalDays < 60) return "há " + (int)span.TotalDays + " dias";
            return utc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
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
                ok = InsertRequested(row, _pivot, _box.Text);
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
                _pivot = new PointF(_pivot.X, _pivot.Y + 70);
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
            if (row == null)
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
            if (row == null || _mode != SearchMode.Favorites || !_store.IsFavorite(row.ComponentId))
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

        private void MoveSelection(int delta)
        {
            if (_rows.Count == 0)
            {
                return;
            }
            int i = _list.SelectedIndex < 0 ? 0 : _list.SelectedIndex + delta;
            if (delta == int.MinValue) i = 0;
            if (delta == int.MaxValue) i = _rows.Count - 1;
            if (i < 0) i = Math.Abs(delta) == 1 ? _rows.Count - 1 : 0;
            if (i >= _rows.Count) i = Math.Abs(delta) == 1 ? 0 : _rows.Count - 1;
            _list.SelectedIndex = i;
        }

        private void SetMode(int mode)
        {
            _modes.Selected = (mode + 4) % 4;
            _mode = (SearchMode)_modes.Selected;
            RefreshResults();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            int page = Math.Max(1, _list.ClientSize.Height / _list.ItemHeight - 1);
            switch (keyData)
            {
                case Keys.Escape:
                    Close();
                    return true;
                case Keys.Enter:
                    Commit(false);
                    return true;
                case Keys.Shift | Keys.Enter:
                    Commit(true);
                    return true;
                case Keys.Down:
                    MoveSelection(1);
                    return true;
                case Keys.Up:
                    MoveSelection(-1);
                    return true;
                case Keys.PageDown:
                    MoveSelection(page);
                    return true;
                case Keys.PageUp:
                    MoveSelection(-page);
                    return true;
                case Keys.Control | Keys.Home:
                    MoveSelection(int.MinValue);
                    return true;
                case Keys.Control | Keys.End:
                    MoveSelection(int.MaxValue);
                    return true;
                case Keys.Tab:
                    SetMode(_modes.Selected + 1);
                    return true;
                case Keys.Shift | Keys.Tab:
                    SetMode(_modes.Selected - 1);
                    return true;
                case Keys.Control | Keys.D1:
                case Keys.Control | Keys.D2:
                case Keys.Control | Keys.D3:
                case Keys.Control | Keys.D4:
                    SetMode((int)(keyData & Keys.KeyCode) - (int)Keys.D1);
                    return true;
                case Keys.Control | Keys.D:
                    ToggleFavorite();
                    return true;
                case Keys.Alt | Keys.Up:
                    MoveFavorite(-1);
                    return true;
                case Keys.Alt | Keys.Down:
                    MoveFavorite(1);
                    return true;
                case Keys.Control | Keys.Delete:
                    Forget();
                    return true;
                case Keys.Control | Keys.N:
                    Close();
                    if (NativeRequested != null) NativeRequested(this, EventArgs.Empty);
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ------------------------------------------------------------------ mouse

        private Rectangle StarRect(Rectangle bounds)
        {
            int size = S(28);
            return new Rectangle(bounds.Right - size - S(6), bounds.Top + (bounds.Height - size) / 2, size, size);
        }

        private void ListMouseMove(object sender, MouseEventArgs e)
        {
            if (e.Location == _lastMouse)
            {
                return;
            }
            _lastMouse = e.Location;
            SetHover(_list.IndexFromPoint(e.Location));
        }

        private void SetHover(int index)
        {
            if (index == _hover)
            {
                return;
            }
            int old = _hover;
            _hover = index;
            if (old >= 0 && old < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(old));
            if (index >= 0 && index < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(index));
        }

        private void ListMouseDown(object sender, MouseEventArgs e)
        {
            int index = _list.IndexFromPoint(e.Location);
            if (index < 0 || index >= _rows.Count)
            {
                return;
            }
            _list.SelectedIndex = index;
            Row row = _rows[index];
            if (e.Button == MouseButtons.Left)
            {
                bool star = !row.IsSpecial && StarRect(_list.GetItemRectangle(index)).Contains(e.Location);
                bool keep = (ModifierKeys & Keys.Shift) == Keys.Shift;
                // Act after the list finished processing the click.
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed) return;
                    if (star) ToggleFavorite();
                    else Commit(keep);
                });
            }
            else if (e.Button == MouseButtons.Right && !row.IsSpecial)
            {
                ShowRowMenu(row, e.Location);
            }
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
            if (_store.UseCount(row.ComponentId) > 0)
            {
                menu.Items.Add("Esquecer histórico deste item", null, delegate { Forget(); });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Copiar nome", null, delegate { Clipboard.SetText(row.Item.Name); });
            menu.Items.Add("Copiar GUID", null, delegate { Clipboard.SetText(row.ComponentId.ToString()); });
            _busy = true;
            menu.Closed += delegate { _busy = false; _box.Focus(); };
            menu.Show(_list, location);
        }

        // ------------------------------------------------------------------ drawing

        private Bitmap IconFor(Row row)
        {
            Bitmap icon;
            if (_icons.TryGetValue(row.ComponentId, out icon))
            {
                return icon;
            }
            icon = null;
            try
            {
                IGH_ObjectProxy proxy = row.Item != null ? row.Item.Tag as IGH_ObjectProxy : null;
                if (proxy == null)
                {
                    SearchItem item = _engine.Find(row.ComponentId);
                    proxy = item != null ? item.Tag as IGH_ObjectProxy : null;
                }
                if (proxy != null)
                {
                    icon = proxy.Icon;
                }
            }
            catch
            {
                icon = null;
            }
            _icons[row.ComponentId] = icon;
            return icon;
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _rows.Count)
            {
                return;
            }
            Row row = _rows[e.Index];
            Graphics g = e.Graphics;
            Rectangle b = e.Bounds;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool hover = e.Index == _hover;

            using (SolidBrush bg = new SolidBrush(selected ? SelectBack : hover ? HoverBack : Back))
            {
                g.FillRectangle(bg, b);
            }
            if (selected)
            {
                using (SolidBrush bar = new SolidBrush(Accent))
                {
                    g.FillRectangle(bar, b.X, b.Y, S(3), b.Height);
                }
            }

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int iconSize = S(24);
            Rectangle iconRect = new Rectangle(b.X + S(12), b.Y + (b.Height - iconSize) / 2, iconSize, iconSize);
            Bitmap icon = IconFor(row);
            if (icon != null)
            {
                g.DrawImage(icon, iconRect);
            }
            else
            {
                using (Pen p = new Pen(Color.FromArgb(190, 190, 190)))
                {
                    g.DrawRectangle(p, iconRect);
                }
            }

            int textX = iconRect.Right + S(12);
            Rectangle star = StarRect(b);
            int rightLimit = star.Left - S(4);

            string title;
            string nick = null;
            string sub;
            if (row.IsSpecial)
            {
                title = row.SpecialTitle;
                sub = "Enter para criar";
            }
            else
            {
                SearchItem item = row.Item;
                title = item.Name;
                if (!string.IsNullOrEmpty(item.NickName) && !item.NickName.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
                {
                    nick = item.NickName;
                }
                sub = item.Category + (item.SubCategory.Length > 0 ? " › " + item.SubCategory : "");
                if (item.Obsolete) sub += "  (obsoleto)";
            }

            // Usage count, right aligned before the star
            if (!row.IsSpecial)
            {
                int count = _store.UseCount(row.ComponentId);
                if (count > 0)
                {
                    string c = count + "×";
                    Size cs = TextRenderer.MeasureText(g, c, _smallFont);
                    Rectangle cr = new Rectangle(rightLimit - cs.Width, b.Y, cs.Width, b.Height);
                    TextRenderer.DrawText(g, c, _smallFont, cr, Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                    rightLimit = cr.Left - S(6);
                }
            }

            int line1 = b.Y + S(4);
            Rectangle titleRect = new Rectangle(textX, line1, Math.Max(10, rightLimit - textX), S(19));
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, title, _nameFont, titleRect, Ink, flags);
            if (nick != null)
            {
                int w = TextRenderer.MeasureText(g, title, _nameFont, titleRect.Size, flags).Width;
                Rectangle nickRect = new Rectangle(textX + w + S(6), line1, Math.Max(0, rightLimit - (textX + w + S(6))), S(19));
                if (nickRect.Width > S(20))
                {
                    TextRenderer.DrawText(g, nick, _smallFont, nickRect, Muted, flags);
                }
            }
            Rectangle subRect = new Rectangle(textX, line1 + S(18), Math.Max(10, rightLimit - textX), S(16));
            TextRenderer.DrawText(g, sub, _smallFont, subRect, Muted, flags);

            if (!row.IsSpecial)
            {
                bool fav = _store.IsFavorite(row.ComponentId);
                if (fav || selected || hover)
                {
                    TextRenderer.DrawText(g, fav ? "★" : "☆", _starFont, star, fav ? Gold : Color.FromArgb(175, 175, 175),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }

            using (Pen line = new Pen(Color.FromArgb(240, 240, 240)))
            {
                g.DrawLine(line, b.X + S(12), b.Bottom - 1, b.Right - S(12), b.Bottom - 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _nameFont.Dispose();
                _smallFont.Dispose();
                _starFont.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ nested controls

        private sealed class ResultList : ListBox
        {
            public ResultList()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            }

            protected override void OnPaintBackground(PaintEventArgs pevent)
            {
                // Rows paint everything; avoids flicker.
            }

            protected override void WndProc(ref Message m)
            {
                const int WM_ERASEBKGND = 0x0014;
                if (m.Msg == WM_ERASEBKGND)
                {
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
                const int WM_PAINT = 0x000F;
                if (m.Msg == WM_PAINT)
                {
                    PaintBlankArea();
                }
            }

            private void PaintBlankArea()
            {
                int lastBottom = Items.Count == 0 ? 0 : GetItemRectangle(Items.Count - 1).Bottom;
                if (lastBottom < ClientSize.Height)
                {
                    using (Graphics g = CreateGraphics())
                    using (SolidBrush b = new SolidBrush(BackColor))
                    {
                        g.FillRectangle(b, 0, Math.Max(0, lastBottom), ClientSize.Width, ClientSize.Height - lastBottom);
                    }
                }
            }
        }

        private sealed class ModeStrip : Control
        {
            private readonly string[] _names;
            private readonly float _scale;
            private int _selected;
            private int _hover = -1;
            public int[] Counts;
            public event EventHandler ModeChanged;

            public ModeStrip(string[] names, float scale)
            {
                _names = names;
                _scale = scale;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                Font = new Font("Segoe UI", 9f);
                Cursor = Cursors.Hand;
            }

            public int Selected
            {
                get { return _selected; }
                set { _selected = value; Invalidate(); }
            }

            private int S(int v)
            {
                return (int)Math.Round(v * _scale);
            }

            private string Label(int i)
            {
                if (Counts != null && i < Counts.Length && Counts[i] >= 0)
                {
                    return _names[i] + " " + Counts[i];
                }
                return _names[i];
            }

            private Rectangle[] Tabs(Graphics g)
            {
                Rectangle[] r = new Rectangle[_names.Length];
                int x = S(10);
                for (int i = 0; i < _names.Length; i++)
                {
                    int w = TextRenderer.MeasureText(g, Label(i), Font).Width + S(14);
                    r[i] = new Rectangle(x, 0, w, Height);
                    x += w + S(2);
                }
                return r;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(BackColor);
                Rectangle[] tabs = Tabs(g);
                for (int i = 0; i < tabs.Length; i++)
                {
                    bool sel = i == _selected;
                    Color fg = sel ? Accent : (i == _hover ? Ink : Muted);
                    TextRenderer.DrawText(g, Label(i), Font, tabs[i], fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    if (sel)
                    {
                        using (SolidBrush b = new SolidBrush(Accent))
                        {
                            g.FillRectangle(b, tabs[i].X + S(6), Height - S(3), tabs[i].Width - S(12), S(3));
                        }
                    }
                }
                string hint = "Tab ⇄";
                Size hs = TextRenderer.MeasureText(g, hint, Font);
                TextRenderer.DrawText(g, hint, Font, new Rectangle(Width - hs.Width - S(12), 0, hs.Width, Height), Color.FromArgb(170, 170, 170), TextFormatFlags.VerticalCenter);
            }

            private int HitTest(Point p)
            {
                using (Graphics g = CreateGraphics())
                {
                    Rectangle[] tabs = Tabs(g);
                    for (int i = 0; i < tabs.Length; i++)
                    {
                        if (tabs[i].Contains(p)) return i;
                    }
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
        }
    }
}
