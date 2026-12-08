using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SmartSearch
{
    public sealed class UsageEntry
    {
        public Guid Id;
        public int Count;
        public DateTime LastUsed = DateTime.MinValue;
        public bool Favorite;
        public int FavoriteOrder;
    }

    /// <summary>
    /// Favorites, usage history, learned query picks, user aliases and settings.
    /// Stored as small text files in %APPDATA%\Grasshopper\SmartSearch.
    /// </summary>
    public sealed class UsageStore : IUsageSource
    {
        private const int MaxQueries = 800;

        private readonly Dictionary<Guid, UsageEntry> _entries = new Dictionary<Guid, UsageEntry>();
        // normalized query -> (component -> times picked)
        private readonly Dictionary<string, Dictionary<Guid, int>> _picks = new Dictionary<string, Dictionary<Guid, int>>();
        private readonly Dictionary<string, DateTime> _pickTimes = new Dictionary<string, DateTime>();

        public readonly string Folder;

        // Settings
        public bool ReplaceDoubleClick = true;
        public bool TrackAllInsertions = true;
        public bool IncludeObsolete;
        public string Hotkey = "Ctrl+Space";
        public int MaxResults = 80;

        public UsageStore(string folder)
        {
            Folder = folder;
        }

        public static string DefaultFolder()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Grasshopper", "SmartSearch");
        }

        private string UsagePath { get { return Path.Combine(Folder, "usage.tsv"); } }
        private string QueriesPath { get { return Path.Combine(Folder, "queries.tsv"); } }
        private string SettingsPath { get { return Path.Combine(Folder, "settings.ini"); } }
        public string AliasesPath { get { return Path.Combine(Folder, "aliases.txt"); } }

        // ------------------------------------------------------------------ IUsageSource

        public bool IsFavorite(Guid id)
        {
            UsageEntry e;
            return _entries.TryGetValue(id, out e) && e.Favorite;
        }

        public int FavoriteOrder(Guid id)
        {
            UsageEntry e;
            return _entries.TryGetValue(id, out e) && e.Favorite ? e.FavoriteOrder : int.MaxValue;
        }

        public int UseCount(Guid id)
        {
            UsageEntry e;
            return _entries.TryGetValue(id, out e) ? e.Count : 0;
        }

        public DateTime LastUsed(Guid id)
        {
            UsageEntry e;
            return _entries.TryGetValue(id, out e) ? e.LastUsed : DateTime.MinValue;
        }

        public int PickCount(string normalizedQuery, Guid id)
        {
            Dictionary<Guid, int> d;
            int n;
            return _picks.TryGetValue(normalizedQuery, out d) && d.TryGetValue(id, out n) ? n : 0;
        }

        public Dictionary<Guid, int> PrefixPicks(string normalizedQuery)
        {
            Dictionary<Guid, int> totals = new Dictionary<Guid, int>();
            foreach (KeyValuePair<string, Dictionary<Guid, int>> kv in _picks)
            {
                if (kv.Key.Length > normalizedQuery.Length && kv.Key.StartsWith(normalizedQuery, StringComparison.Ordinal))
                {
                    foreach (KeyValuePair<Guid, int> p in kv.Value)
                    {
                        int n;
                        totals.TryGetValue(p.Key, out n);
                        totals[p.Key] = n + p.Value;
                    }
                }
            }
            return totals;
        }

        // ------------------------------------------------------------------ mutations

        private UsageEntry Get(Guid id)
        {
            UsageEntry e;
            if (!_entries.TryGetValue(id, out e))
            {
                e = new UsageEntry();
                e.Id = id;
                _entries[id] = e;
            }
            return e;
        }

        public IEnumerable<UsageEntry> Entries
        {
            get { return _entries.Values; }
        }

        public void RecordUse(Guid id, string query)
        {
            UsageEntry e = Get(id);
            e.Count++;
            e.LastUsed = DateTime.UtcNow;

            string q = Text.Normalize(query ?? "");
            if (q.Length > 0 && q.Length <= 40)
            {
                Dictionary<Guid, int> d;
                if (!_picks.TryGetValue(q, out d))
                {
                    d = new Dictionary<Guid, int>();
                    _picks[q] = d;
                }
                int n;
                d.TryGetValue(id, out n);
                d[id] = n + 1;
                _pickTimes[q] = DateTime.UtcNow;
                TrimQueries();
            }
        }

        public bool ToggleFavorite(Guid id)
        {
            UsageEntry e = Get(id);
            e.Favorite = !e.Favorite;
            if (e.Favorite)
            {
                e.FavoriteOrder = _entries.Values.Where(x => x.Favorite && x != e).Select(x => x.FavoriteOrder).DefaultIfEmpty(-1).Max() + 1;
            }
            return e.Favorite;
        }

        public void SetFavorite(Guid id, bool value)
        {
            if (IsFavorite(id) != value)
            {
                ToggleFavorite(id);
            }
        }

        /// <summary>Moves a favorite up (-1) or down (+1) in the favorites order.</summary>
        public void MoveFavorite(Guid id, int direction)
        {
            List<UsageEntry> favs = _entries.Values.Where(x => x.Favorite).OrderBy(x => x.FavoriteOrder).ToList();
            int i = favs.FindIndex(x => x.Id == id);
            int j = i + direction;
            if (i < 0 || j < 0 || j >= favs.Count)
            {
                return;
            }
            UsageEntry tmp = favs[i];
            favs[i] = favs[j];
            favs[j] = tmp;
            for (int k = 0; k < favs.Count; k++)
            {
                favs[k].FavoriteOrder = k;
            }
        }

        /// <summary>Removes usage history for one item (keeps it as favorite if it is one).</summary>
        public void Forget(Guid id)
        {
            UsageEntry e;
            if (_entries.TryGetValue(id, out e))
            {
                e.Count = 0;
                e.LastUsed = DateTime.MinValue;
                if (!e.Favorite) _entries.Remove(id);
            }
            foreach (Dictionary<Guid, int> d in _picks.Values)
            {
                d.Remove(id);
            }
        }

        public void ClearHistory()
        {
            foreach (UsageEntry e in _entries.Values.ToList())
            {
                Forget(e.Id);
            }
            _picks.Clear();
            _pickTimes.Clear();
        }

        private void TrimQueries()
        {
            if (_picks.Count <= MaxQueries)
            {
                return;
            }
            foreach (string q in _pickTimes.OrderBy(kv => kv.Value).Take(_picks.Count - MaxQueries).Select(kv => kv.Key).ToList())
            {
                _picks.Remove(q);
                _pickTimes.Remove(q);
            }
        }

        // ------------------------------------------------------------------ persistence

        public void Load()
        {
            try
            {
                LoadSettings();
                if (File.Exists(UsagePath))
                {
                    foreach (string line in File.ReadAllLines(UsagePath, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        Guid id;
                        if (f.Length < 5 || !Guid.TryParse(f[0], out id)) continue;
                        UsageEntry e = Get(id);
                        int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Count);
                        long ticks;
                        if (long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0)
                        {
                            e.LastUsed = new DateTime(ticks, DateTimeKind.Utc);
                        }
                        e.Favorite = f[3] == "1";
                        int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.FavoriteOrder);
                    }
                }
                if (File.Exists(QueriesPath))
                {
                    foreach (string line in File.ReadAllLines(QueriesPath, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        Guid id;
                        int n;
                        long ticks;
                        if (f.Length < 4 || !Guid.TryParse(f[1], out id) || !int.TryParse(f[2], out n)) continue;
                        Dictionary<Guid, int> d;
                        if (!_picks.TryGetValue(f[0], out d))
                        {
                            d = new Dictionary<Guid, int>();
                            _picks[f[0]] = d;
                        }
                        d[id] = n;
                        if (long.TryParse(f[3], out ticks))
                        {
                            DateTime t = new DateTime(ticks, DateTimeKind.Utc);
                            DateTime old;
                            if (!_pickTimes.TryGetValue(f[0], out old) || t > old) _pickTimes[f[0]] = t;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Falha ao carregar dados: " + ex.Message);
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                StringBuilder sb = new StringBuilder();
                foreach (UsageEntry e in _entries.Values)
                {
                    if (e.Count == 0 && !e.Favorite) continue;
                    sb.Append(e.Id.ToString("D")).Append('\t')
                      .Append(e.Count.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(e.LastUsed == DateTime.MinValue ? "0" : e.LastUsed.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(e.Favorite ? "1" : "0").Append('\t')
                      .Append(e.FavoriteOrder.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
                WriteAtomic(UsagePath, sb.ToString());

                sb.Length = 0;
                foreach (KeyValuePair<string, Dictionary<Guid, int>> kv in _picks)
                {
                    DateTime t;
                    _pickTimes.TryGetValue(kv.Key, out t);
                    foreach (KeyValuePair<Guid, int> p in kv.Value)
                    {
                        sb.Append(kv.Key).Append('\t').Append(p.Key.ToString("D")).Append('\t')
                          .Append(p.Value.ToString(CultureInfo.InvariantCulture)).Append('\t')
                          .Append(t.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    }
                }
                WriteAtomic(QueriesPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Log("Falha ao salvar dados: " + ex.Message);
            }
        }

        private void LoadSettings()
        {
            if (!File.Exists(SettingsPath))
            {
                return;
            }
            foreach (string raw in File.ReadAllLines(SettingsPath, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "replacedoubleclick": ReplaceDoubleClick = ParseBool(value, ReplaceDoubleClick); break;
                    case "trackallinsertions": TrackAllInsertions = ParseBool(value, TrackAllInsertions); break;
                    case "includeobsolete": IncludeObsolete = ParseBool(value, IncludeObsolete); break;
                    case "hotkey": Hotkey = value; break;
                    case "maxresults":
                        int n;
                        if (int.TryParse(value, out n) && n >= 10 && n <= 500) MaxResults = n;
                        break;
                }
            }
        }

        public void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                StringBuilder sb = new StringBuilder();
                sb.Append("# Smart Search - configuracoes (editavel; reinicie o Grasshopper ou use o menu Smart Search)\n");
                sb.Append("ReplaceDoubleClick=").Append(ReplaceDoubleClick ? "true" : "false").Append('\n');
                sb.Append("TrackAllInsertions=").Append(TrackAllInsertions ? "true" : "false").Append('\n');
                sb.Append("IncludeObsolete=").Append(IncludeObsolete ? "true" : "false").Append('\n');
                sb.Append("Hotkey=").Append(Hotkey).Append('\n');
                sb.Append("MaxResults=").Append(MaxResults.ToString(CultureInfo.InvariantCulture)).Append('\n');
                WriteAtomic(SettingsPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Log("Falha ao salvar configuracoes: " + ex.Message);
            }
        }

        /// <summary>Reads aliases.txt as (alias, component reference) pairs; creates a commented template on first run.</summary>
        public List<KeyValuePair<string, string>> LoadAliases()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            try
            {
                if (!File.Exists(AliasesPath))
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(AliasesPath,
                        "# Smart Search - apelidos pessoais\n" +
                        "# Formato:  apelido = Nome do Componente   (ou o GUID do componente)\n" +
                        "# Varios componentes para o mesmo apelido: apelido = Nome A | Nome B\n" +
                        "# Linhas com # sao ignoradas. Depois de editar, use Smart Search > Recarregar indice.\n" +
                        "#\n" +
                        "# Exemplos:\n" +
                        "# sl = Number Slider\n" +
                        "# div = Divide Curve | Divide Length\n" +
                        "# txt = Panel\n", new UTF8Encoding(false));
                }
                foreach (string raw in File.ReadAllLines(AliasesPath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string alias = line.Substring(0, eq).Trim();
                    foreach (string target in line.Substring(eq + 1).Split('|'))
                    {
                        if (target.Trim().Length > 0)
                        {
                            list.Add(new KeyValuePair<string, string>(alias, target.Trim()));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Falha ao ler apelidos: " + ex.Message);
            }
            return list;
        }

        private static bool ParseBool(string s, bool fallback)
        {
            s = s.ToLowerInvariant();
            if (s == "1" || s == "true" || s == "yes" || s == "sim") return true;
            if (s == "0" || s == "false" || s == "no" || s == "nao") return false;
            return fallback;
        }

        private static void WriteAtomic(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Replace(tmp, path, null);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        public static Action<string> Logger;

        private static void Log(string message)
        {
            if (Logger != null)
            {
                Logger(message);
            }
        }
    }
}
