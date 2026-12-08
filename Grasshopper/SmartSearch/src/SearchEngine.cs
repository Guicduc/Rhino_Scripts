using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SmartSearch
{
    /// <summary>
    /// Plain searchable description of a Grasshopper object. Kept free of Grasshopper
    /// types so the ranking logic can be unit tested outside Rhino.
    /// </summary>
    public sealed class SearchItem
    {
        public Guid Id;
        public string Name = "";
        public string NickName = "";
        public string Category = "";
        public string SubCategory = "";
        public string Description = "";
        public string[] Keywords = new string[0];
        public bool Obsolete;
        public bool Hidden;
        /// <summary>Ships with Grasshopper itself (not a third party plugin).</summary>
        public bool Core;
        /// <summary>0..1 prior popularity (see Popularity).</summary>
        public double Popularity;
        public object Tag;

        internal string NName;
        internal string NNick;
        internal string NameCompact;
        internal string Acronym;
        internal string[] NameWords;
        internal string[] NickWords;
        internal string[] KeyWords;
        internal string[] CatWords;
        internal string[] DescWords;
        internal string NCat;
        internal string NSub;
        internal string[] AliasWords = new string[0];
        internal HashSet<string> Aliases = new HashSet<string>();

        public void Prepare()
        {
            NName = Text.Normalize(Name);
            NNick = Text.Normalize(NickName);
            NameWords = Text.Words(Name);
            NickWords = Text.Words(NickName);
            NameCompact = string.Join("", NameWords);
            Acronym = new string(NameWords.Where(w => w.Length > 0).Select(w => w[0]).ToArray());
            List<string> kw = new List<string>();
            if (Keywords != null)
            {
                foreach (string k in Keywords)
                {
                    kw.AddRange(Text.Words(k));
                }
            }
            KeyWords = kw.Distinct().ToArray();
            NCat = Text.Normalize(Category);
            NSub = Text.Normalize(SubCategory);
            CatWords = Text.Words(Category).Concat(Text.Words(SubCategory)).Distinct().ToArray();
            DescWords = Text.Words(Description).Where(w => w.Length >= 3).Distinct().ToArray();
        }

        public void AddAlias(string alias)
        {
            string n = Text.Normalize(alias);
            if (n.Length == 0)
            {
                return;
            }
            Aliases.Add(n);
            AliasWords = AliasWords.Concat(Text.Words(alias)).Distinct().ToArray();
        }

        public override string ToString()
        {
            return Name;
        }
    }

    public enum SearchMode
    {
        All = 0,
        Favorites = 1,
        Recent = 2,
        MostUsed = 3
    }

    public sealed class SearchResult
    {
        public SearchItem Item;
        public double Score;
        public double TextScore;
        /// <summary>Other components with the same name, best first (shown as one row).</summary>
        public List<SearchItem> Alternatives = new List<SearchItem>();
    }

    /// <summary>
    /// Personal data used to rank results (implemented by UsageStore).
    /// </summary>
    public interface IUsageSource
    {
        bool IsFavorite(Guid id);
        int FavoriteOrder(Guid id);
        int UseCount(Guid id);
        DateTime LastUsed(Guid id);
        /// <summary>How many times this item was picked for exactly this normalized query.</summary>
        int PickCount(string normalizedQuery, Guid id);
        /// <summary>Times each item was picked for longer queries starting with this text.</summary>
        Dictionary<Guid, int> PrefixPicks(string normalizedQuery);
    }

    public static class Text
    {
        public static string RemoveDiacritics(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            string d = s.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder(d.Length);
            foreach (char c in d)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        /// <summary>Lowercase, no accents, only letters/digits separated by single spaces.</summary>
        public static string Normalize(string s)
        {
            return string.Join(" ", Words(s));
        }

        /// <summary>
        /// Splits on non alphanumerics, CamelCase boundaries and letter/digit boundaries:
        /// "SrfSplit" -> srf split, "Pt3D" -> pt 3 d, "Divide Curve" -> divide curve.
        /// </summary>
        public static string[] Words(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return new string[0];
            }
            s = RemoveDiacritics(s);
            List<string> words = new List<string>();
            StringBuilder cur = new StringBuilder();
            char prev = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!char.IsLetterOrDigit(c))
                {
                    Flush(cur, words);
                    prev = '\0';
                    continue;
                }
                if (cur.Length > 0)
                {
                    bool boundary =
                        (char.IsLower(prev) && char.IsUpper(c)) ||
                        (char.IsLetter(prev) && char.IsDigit(c)) ||
                        (char.IsDigit(prev) && char.IsLetter(c)) ||
                        (char.IsUpper(prev) && char.IsUpper(c) && i + 1 < s.Length && char.IsLower(s[i + 1]) && cur.Length > 1);
                    if (boundary)
                    {
                        Flush(cur, words);
                    }
                }
                cur.Append(char.ToLowerInvariant(c));
                prev = c;
            }
            Flush(cur, words);
            return words.ToArray();
        }

        private static void Flush(StringBuilder cur, List<string> words)
        {
            if (cur.Length > 0)
            {
                words.Add(cur.ToString());
                cur.Length = 0;
            }
        }

        /// <summary>Optimal string alignment distance, aborts early above max.</summary>
        public static int Distance(string a, string b, int max)
        {
            if (Math.Abs(a.Length - b.Length) > max)
            {
                return max + 1;
            }
            int[,] d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int rowMin = int.MaxValue;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    {
                        v = Math.Min(v, d[i - 2, j - 2] + 1);
                    }
                    d[i, j] = v;
                    if (v < rowMin) rowMin = v;
                }
                if (rowMin > max)
                {
                    return max + 1;
                }
            }
            return d[a.Length, b.Length];
        }

        /// <summary>
        /// Scores how well the letters of query appear in order inside target (0..1).
        /// Consecutive runs and matches at word starts score higher.
        /// </summary>
        public static double Subsequence(string query, string target, string[] targetWords)
        {
            if (query.Length == 0 || query.Length > target.Length)
            {
                return 0;
            }
            HashSet<int> starts = new HashSet<int>();
            int pos = 0;
            foreach (string w in targetWords)
            {
                starts.Add(pos);
                pos += w.Length;
            }
            int ti = 0;
            int run = 0;
            double score = 0;
            for (int qi = 0; qi < query.Length; qi++)
            {
                char c = query[qi];
                bool found = false;
                while (ti < target.Length)
                {
                    if (target[ti] == c)
                    {
                        found = true;
                        break;
                    }
                    ti++;
                    run = 0;
                }
                if (!found)
                {
                    return 0;
                }
                run++;
                score += 1 + (run > 1 ? 1 : 0) + (starts.Contains(ti) ? 1.5 : 0);
                ti++;
            }
            return Math.Min(1.0, score / (query.Length * 2.5));
        }
    }

    public sealed class SearchEngine
    {
        private readonly List<SearchItem> _items = new List<SearchItem>();
        private readonly Dictionary<Guid, SearchItem> _byId = new Dictionary<Guid, SearchItem>();

        public bool IncludeObsolete;

        public IList<SearchItem> Items
        {
            get { return _items; }
        }

        public void Clear()
        {
            _items.Clear();
            _byId.Clear();
        }

        public void Add(SearchItem item)
        {
            if (_byId.ContainsKey(item.Id))
            {
                return;
            }
            item.Prepare();
            _items.Add(item);
            _byId[item.Id] = item;
        }

        public SearchItem Find(Guid id)
        {
            SearchItem item;
            return _byId.TryGetValue(id, out item) ? item : null;
        }

        /// <summary>Finds items by exact name, nickname or guid text (used for user aliases).</summary>
        public List<SearchItem> Resolve(string reference)
        {
            List<SearchItem> found = new List<SearchItem>();
            Guid g;
            if (Guid.TryParse(reference.Trim(), out g))
            {
                SearchItem i = Find(g);
                if (i != null) found.Add(i);
                return found;
            }
            string n = Text.Normalize(reference);
            found.AddRange(_items.Where(i => i.NName == n && !i.Obsolete));
            if (found.Count == 0)
            {
                found.AddRange(_items.Where(i => i.NNick == n && !i.Obsolete));
            }
            return found;
        }

        // ------------------------------------------------------------------ query

        public sealed class ParsedQuery
        {
            public string Normalized = "";
            public string Compact = "";
            public List<string> Tokens = new List<string>();
            public List<string> CategoryFilters = new List<string>();
            /// <summary>Per token: the token itself plus translations.</summary>
            public List<string[]> Variants = new List<string[]>();
            public Dictionary<Guid, int> PrefixPicks;
        }

        private static readonly HashSet<string> StopWords = new HashSet<string>(new[]
        {
            "de", "da", "do", "das", "dos", "a", "o", "as", "os", "um", "uma", "em", "no", "na", "nos", "nas",
            "para", "pra", "por", "com", "mais", "entre", "ao", "the", "of", "to", "and"
        });

        public static ParsedQuery Parse(string query)
        {
            ParsedQuery q = new ParsedQuery();
            List<string> rest = new List<string>();
            foreach (string raw in (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith("#") && raw.Length > 1)
                {
                    string c = Text.Normalize(raw.Substring(1)).Replace(" ", "");
                    if (c.Length > 0) q.CategoryFilters.Add(c);
                    continue;
                }
                rest.Add(raw);
            }
            q.Normalized = Text.Normalize(string.Join(" ", rest));
            q.Tokens = q.Normalized.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            List<string> meaningful = q.Tokens.Where(t => !StopWords.Contains(t)).ToList();
            if (meaningful.Count > 0 && meaningful.Count < q.Tokens.Count)
            {
                q.Tokens = meaningful;
            }
            q.Compact = q.Normalized.Replace(" ", "");
            foreach (string t in q.Tokens)
            {
                q.Variants.Add(Translations.Expand(t).Distinct().ToArray());
            }
            return q;
        }

        public List<SearchResult> Search(string query, SearchMode mode, IUsageSource usage, int max)
        {
            ParsedQuery q = Parse(query);
            if (usage != null && q.Normalized.Length > 0)
            {
                q.PrefixPicks = usage.PrefixPicks(q.Normalized);
            }
            DateTime now = DateTime.UtcNow;
            List<SearchResult> results = new List<SearchResult>();

            foreach (SearchItem item in _items)
            {
                if (!InMode(item, mode, usage))
                {
                    continue;
                }
                if (!PassesCategory(item, q))
                {
                    continue;
                }

                double text;
                if (q.Tokens.Count == 0)
                {
                    if (item.Hidden || (item.Obsolete && !IncludeObsolete))
                    {
                        continue;
                    }
                    if (mode == SearchMode.All && q.CategoryFilters.Count == 0 && usage != null &&
                        !usage.IsFavorite(item.Id) && usage.UseCount(item.Id) == 0)
                    {
                        // Empty query in "All": only show personal items (favorites + history).
                        continue;
                    }
                    text = 0;
                }
                else
                {
                    text = TextScore(item, q);
                    if (text <= 0)
                    {
                        continue;
                    }
                    if (item.Obsolete && !IncludeObsolete)
                    {
                        continue;
                    }
                    if (item.Hidden && text < 150)
                    {
                        continue;
                    }
                    // Cold-start prior: native and commonly used components win ties.
                    text += (item.Core ? 4 : 0) + 14 * item.Popularity;
                }

                double personal = usage == null ? 0 : PersonalScore(item, q, usage, now);
                // Personal data reorders relevant matches, it never drags in weak ones.
                double factor = q.Tokens.Count == 0 ? 1.0 : (text >= 60 ? 1.0 : 0.35);
                SearchResult r = new SearchResult();
                r.Item = item;
                r.TextScore = text;
                r.Score = text + personal * factor;
                results.Add(r);
            }

            results = MergeSameName(results);

            IOrderedEnumerable<SearchResult> ordered;
            if (q.Tokens.Count == 0 && usage != null)
            {
                switch (mode)
                {
                    case SearchMode.Favorites:
                        ordered = results.OrderBy(r => usage.FavoriteOrder(r.Item.Id)).ThenBy(r => r.Item.Name);
                        break;
                    case SearchMode.Recent:
                        ordered = results.OrderByDescending(r => usage.LastUsed(r.Item.Id)).ThenBy(r => r.Item.Name);
                        break;
                    case SearchMode.MostUsed:
                        ordered = results.OrderByDescending(r => usage.UseCount(r.Item.Id)).ThenBy(r => r.Item.Name);
                        break;
                    default:
                        ordered = results
                            .OrderByDescending(r => usage.IsFavorite(r.Item.Id))
                            .ThenBy(r => usage.IsFavorite(r.Item.Id) ? usage.FavoriteOrder(r.Item.Id) : 0)
                            .ThenByDescending(r => r.Score)
                            .ThenBy(r => r.Item.Name);
                        break;
                }
            }
            else
            {
                ordered = results
                    .OrderByDescending(r => r.Score)
                    .ThenBy(r => r.Item.Name.Length)
                    .ThenBy(r => r.Item.Name);
            }
            return ordered.Take(max).ToList();
        }

        /// <summary>
        /// Grasshopper has many components sharing a name (Rotate in Transform and Vector, Line as
        /// component and as parameter, plugin copies). Show one row per name; the rest become alternatives.
        /// </summary>
        private static List<SearchResult> MergeSameName(List<SearchResult> results)
        {
            Dictionary<string, List<SearchResult>> groups = new Dictionary<string, List<SearchResult>>();
            List<string> order = new List<string>();
            foreach (SearchResult r in results)
            {
                string key = r.Item.NName;
                List<SearchResult> g;
                if (!groups.TryGetValue(key, out g))
                {
                    g = new List<SearchResult>();
                    groups[key] = g;
                    order.Add(key);
                }
                g.Add(r);
            }
            if (groups.Count == results.Count)
            {
                return results;
            }
            List<SearchResult> merged = new List<SearchResult>(groups.Count);
            foreach (string key in order)
            {
                List<SearchResult> g = groups[key];
                if (g.Count == 1)
                {
                    merged.Add(g[0]);
                    continue;
                }
                List<SearchResult> ranked = g
                    .OrderByDescending(r => r.Score + CollisionPrior(r.Item))
                    .ThenBy(r => r.Item.Category)
                    .ToList();
                SearchResult best = ranked[0];
                best.Alternatives = ranked.Skip(1).Select(r => r.Item).ToList();
                merged.Add(best);
            }
            return merged;
        }

        /// <summary>When names collide, prefer native components over parameters and over plugins.</summary>
        private static double CollisionPrior(SearchItem item)
        {
            double p = item.Core ? 3 : 0;
            if (item.Category == "Params") p -= 6;
            return p;
        }

        private static bool InMode(SearchItem item, SearchMode mode, IUsageSource usage)
        {
            if (usage == null)
            {
                return true;
            }
            switch (mode)
            {
                case SearchMode.Favorites:
                    return usage.IsFavorite(item.Id);
                case SearchMode.Recent:
                case SearchMode.MostUsed:
                    return usage.UseCount(item.Id) > 0;
                default:
                    return true;
            }
        }

        private static bool PassesCategory(SearchItem item, ParsedQuery q)
        {
            foreach (string c in q.CategoryFilters)
            {
                string cat = item.NCat.Replace(" ", "");
                string sub = item.NSub.Replace(" ", "");
                if (!cat.StartsWith(c, StringComparison.Ordinal) && !sub.StartsWith(c, StringComparison.Ordinal) && !cat.Contains(c) && !sub.Contains(c))
                {
                    return false;
                }
            }
            return true;
        }

        private static double PersonalScore(SearchItem item, ParsedQuery q, IUsageSource usage, DateTime now)
        {
            double s = 0;
            if (usage.IsFavorite(item.Id))
            {
                s += 30;
            }
            int count = usage.UseCount(item.Id);
            if (count > 0)
            {
                s += 10 * Math.Log(1 + count, 2);
                double days = Math.Max(0, (now - usage.LastUsed(item.Id)).TotalDays);
                s += 18 * Math.Exp(-days / 10.0);
            }
            if (q.Normalized.Length > 0)
            {
                int exact = usage.PickCount(q.Normalized, item.Id);
                if (exact > 0)
                {
                    // Picking a result for this exact text is the strongest signal we have.
                    s += 90 + 20 * Math.Min(4, exact);
                }
                else
                {
                    int prefix;
                    if (q.PrefixPicks != null && q.PrefixPicks.TryGetValue(item.Id, out prefix) && prefix > 0)
                    {
                        s += 20 + 5 * Math.Min(4, prefix);
                    }
                }
            }
            return s;
        }

        // ------------------------------------------------------------------ text scoring

        public static double TextScore(SearchItem item, ParsedQuery q)
        {
            string norm = q.Normalized;
            string compact = q.Compact;
            double bonus = 0;

            if (item.Aliases.Contains(norm))
            {
                bonus += 200;
            }
            if (item.NName == norm)
            {
                bonus += 160;
            }
            else if (item.NNick == norm || item.NNick.Replace(" ", "") == compact)
            {
                bonus += 110;
            }
            else if (item.NName.StartsWith(norm, StringComparison.Ordinal))
            {
                bonus += 40;
            }

            bool acronym = compact.Length >= 2 && item.Acronym.Length >= 2 && q.Tokens.Count == 1;
            bool acronymExact = acronym && item.Acronym == compact;
            if (acronymExact)
            {
                bonus += 90;
            }
            else if (acronym && compact.Length >= 2 && item.Acronym.StartsWith(compact, StringComparison.Ordinal))
            {
                bonus += 35;
            }

            // Every token has to match something (AND semantics).
            double sum = 0;
            bool all = true;
            int nameHits = 0;
            for (int ti = 0; ti < q.Tokens.Count; ti++)
            {
                bool inName;
                double t = TokenScore(q.Tokens[ti], q.Variants[ti], item, out inName);
                if (t <= 0)
                {
                    all = false;
                    break;
                }
                if (inName) nameHits++;
                sum += t;
            }

            double score = 0;
            if (all && q.Tokens.Count > 0)
            {
                score = sum / q.Tokens.Count;
                // Reward items where everything typed is in the name itself.
                if (nameHits == q.Tokens.Count) score += 15;
                // Fewer unmatched name words = tighter match.
                score -= 2 * Math.Max(0, item.NameWords.Length - q.Tokens.Count);
            }
            else if (bonus > 0)
            {
                score = 40;
            }
            else if (compact.Length >= 3)
            {
                // Last resort: letters in order, e.g. "dvcrv" -> Divide Curve.
                double sub = Text.Subsequence(compact, item.NameCompact, item.NameWords);
                if (sub >= 0.55)
                {
                    score = 45 * sub;
                }
                else
                {
                    sub = Text.Subsequence(compact, item.NNick.Replace(" ", ""), item.NickWords);
                    if (sub >= 0.7) score = 35 * sub;
                }
            }

            if (acronymExact)
            {
                // "dc" is a complete description of "Divide Curve", as good as a prefix match.
                score = Math.Max(score, 85);
            }
            if (score <= 0 && bonus <= 0)
            {
                return 0;
            }
            return Math.Max(1, score + bonus);
        }

        private static double TokenScore(string token, string[] variants, SearchItem item, out bool inName)
        {
            inName = false;
            double best = 0;
            foreach (string variant in variants)
            {
                double variantFactor = variant == token ? 1.0 : 0.92;

                double n = Max(WordsScore(variant, item.NameWords, true), CompactScore(variant, item.NameCompact)) * variantFactor;
                if (n > 0 && n >= best)
                {
                    best = n;
                    inName = true;
                }
                best = Math.Max(best, WordsScore(variant, item.NickWords, true) * 0.9 * variantFactor);
                best = Math.Max(best, WordsScore(variant, item.AliasWords, true) * 1.0 * variantFactor);
                best = Math.Max(best, WordsScore(variant, item.KeyWords, true) * 0.75 * variantFactor);
                best = Math.Max(best, WordsScore(variant, item.CatWords, false) * 0.45 * variantFactor);
                best = Math.Max(best, WordsScore(variant, item.DescWords, false) * 0.3 * variantFactor);
            }
            return best;
        }

        private static double Max(double a, double b)
        {
            return a > b ? a : b;
        }

        private static double CompactScore(string token, string compact)
        {
            if (token.Length < 4 || compact.Length == 0)
            {
                return 0;
            }
            if (compact.StartsWith(token, StringComparison.Ordinal)) return 75;
            if (compact.Contains(token)) return 50;
            return 0;
        }

        private static double WordsScore(string token, string[] words, bool allowTypos)
        {
            double best = 0;
            foreach (string w in words)
            {
                double s;
                if (w == token)
                {
                    s = 100;
                }
                else if (w.StartsWith(token, StringComparison.Ordinal))
                {
                    s = 70 + 25.0 * token.Length / w.Length;
                }
                else if (token.Length >= 3 && w.Contains(token))
                {
                    s = 50;
                }
                else if (allowTypos && token.Length >= 4 && w.Length >= 4)
                {
                    int allowed = token.Length >= 7 ? 2 : 1;
                    string head = w.Length > token.Length ? w.Substring(0, token.Length) : w;
                    if (Text.Distance(token, w, allowed) <= allowed)
                    {
                        s = 48;
                    }
                    else if (head.Length == token.Length && Text.Distance(token, head, 1) <= 1)
                    {
                        // Typo while still typing a prefix: "extru" vs "extrude" handled above, "exrtu" here.
                        s = 40;
                    }
                    else
                    {
                        s = 0;
                    }
                }
                else
                {
                    s = 0;
                }
                if (s > best) best = s;
                if (best >= 100) break;
            }
            return best;
        }
    }
}
