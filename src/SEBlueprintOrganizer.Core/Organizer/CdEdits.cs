using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v13: one Custom Data value edited in the Update scripts dialog: block (ordinal in the blueprint), section, key, the new value.</summary>
    public class CdOverride
    {
        public int Ordinal;
        public string Section, Key, Value;
        /// <summary>Why the value cannot be written (not a number, not true / false, more than one line); null = fine.</summary>
        public string Problem;
        public override string ToString() { return "#" + Ordinal + " [" + Section + "] " + Key + "=" + Value; }
    }

    /// <summary>
    /// v13: what the user changed in the Update scripts dialog: edited Custom Data values per blueprint and block, and which blueprints of a
    /// bulk update are selected (all by default). It lives as long as the dialog: nothing here is saved, the next Update scripts starts clean.
    /// </summary>
    public class CdEdits
    {
        readonly Dictionary<string, Dictionary<string, CdOverride>> _byDir = new Dictionary<string, Dictionary<string, CdOverride>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>v14: the PBs chosen per blueprint ("FS#3"); a blueprint without an entry keeps the default selection.</summary>
        readonly Dictionary<string, HashSet<string>> _pbPicks = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        public static string Norm(string dir) { return Path.GetFullPath(dir).TrimEnd('\\', '/'); }
        public static string KeyOf(CdMergeRow r) { return r.Ordinal + "|" + (r.Section ?? "").Trim().ToLowerInvariant() + "|" + (r.Key ?? "").Trim().ToLowerInvariant(); }

        public static bool IsBool(CdMergeRow r)
        {
            var d = (r.Default ?? "").Trim();
            return d.Equals("true", StringComparison.OrdinalIgnoreCase) || d.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsNumber(CdMergeRow r)
        {
            double x;
            return !IsBool(r) && double.TryParse((r.Default ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x);
        }

        /// <summary>Why value cannot be written for this key (null = it can): numbers where the default is a number, true / false where it is a bool, one line.</summary>
        public static string Problem(CdMergeRow r, string value)
        {
            var v = value ?? "";
            if (v.IndexOf('\n') >= 0 || v.IndexOf('\r') >= 0) return "one line only";
            v = v.Trim();
            if (IsBool(r) && !(v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase))) return "true or false";
            double x;
            if (IsNumber(r) && !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return "not a number (the default is " + r.Default.Trim() + ")";
            return null;
        }

        /// <summary>A value that would break the INI text, whatever the key (line breaks); null = fine.</summary>
        public static string ProblemOfValue(string value) { var v = value ?? ""; return v.IndexOf('\n') >= 0 || v.IndexOf('\r') >= 0 ? "one line only" : null; }

        Dictionary<string, CdOverride> MapOf(string dir, bool create)
        {
            Dictionary<string, CdOverride> m;
            var d = Norm(dir);
            if (!_byDir.TryGetValue(d, out m) && create) _byDir[d] = m = new Dictionary<string, CdOverride>(StringComparer.OrdinalIgnoreCase);
            return m;
        }

        /// <summary>Sets the value to write for this row; the planned value (r.Value) removes the edit.</summary>
        public void Set(string dir, CdMergeRow r, string value)
        {
            var raw = value ?? "";
            var v = raw.Trim();
            var m = MapOf(dir, true);
            var k = KeyOf(r);
            if (v == (r.Value ?? "").Trim() && raw.IndexOf('\n') < 0) { m.Remove(k); return; }
            m[k] = new CdOverride { Ordinal = r.Ordinal, Section = (r.Section ?? "").Trim(), Key = (r.Key ?? "").Trim(), Value = raw.IndexOf('\n') >= 0 || raw.IndexOf('\r') >= 0 ? raw : v, Problem = Problem(r, raw) };
        }

        public void Revert(string dir, CdMergeRow r) { var m = MapOf(dir, false); if (m != null) m.Remove(KeyOf(r)); }

        public CdOverride Get(string dir, CdMergeRow r)
        {
            var m = MapOf(dir, false);
            CdOverride o;
            return m != null && m.TryGetValue(KeyOf(r), out o) ? o : null;
        }

        public bool IsEdited(string dir, CdMergeRow r) { return Get(dir, r) != null; }
        public string ValueOf(string dir, CdMergeRow r) { var o = Get(dir, r); return o != null ? o.Value : r.Value; }

        public List<CdOverride> Of(string dir) { var m = MapOf(dir, false); return m == null ? new List<CdOverride>() : m.Values.OrderBy(x => x.Ordinal).ThenBy(x => x.Section).ThenBy(x => x.Key).ToList(); }
        public int Count(string dir) { return Of(dir).Count; }
        public int CountOn(string dir, int ordinal) { return Of(dir).Count(x => x.Ordinal == ordinal); }

        public bool IsSelected(string dir) { return !_excluded.Contains(Norm(dir)); }
        public void Select(string dir, bool selected) { if (selected) _excluded.Remove(Norm(dir)); else _excluded.Add(Norm(dir)); }
        public List<string> Selected(IEnumerable<string> dirs) { return dirs.Where(IsSelected).GroupBy(Norm, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList(); }   // a blueprint listed twice counts once

        // ---------- v14: PBs per script ----------

        /// <summary>Whether this candidate is selected now: the user's choice for the blueprint, else its default.</summary>
        public bool IsPbSelected(string dir, PbCandidate c)
        {
            HashSet<string> s;
            return _pbPicks.TryGetValue(Norm(dir), out s) ? s.Contains(c.Key) : c.DefaultSelected;
        }

        /// <summary>Selects or leaves out one PB; the first change copies the blueprint's current selection (all candidates of every script).</summary>
        public void SelectPb(string dir, IEnumerable<PbCandidate> all, PbCandidate c, bool on)
        {
            var d = Norm(dir);
            HashSet<string> s;
            if (!_pbPicks.TryGetValue(d, out s)) _pbPicks[d] = s = new HashSet<string>(all.Where(x => x.Selected).Select(x => x.Key), StringComparer.OrdinalIgnoreCase);
            if (on) s.Add(c.Key); else s.Remove(c.Key);
        }

        public bool HasPbPicks(string dir) { return _pbPicks.ContainsKey(Norm(dir)); }

        /// <summary>For UpdateOptions.PbPicks: the selected blueprints whose PB choice was changed.</summary>
        public Dictionary<string, List<string>> PbPicksForUpdate(IEnumerable<string> dirs)
        {
            var res = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Selected(dirs)) { HashSet<string> s; if (_pbPicks.TryGetValue(Norm(d), out s)) res[Norm(d)] = s.OrderBy(x => x).ToList(); }
            return res.Count == 0 ? null : res;
        }

        /// <summary>Drops the edits of rows that are no longer in the preview (a PB left out); returns how many.</summary>
        public int Prune(string dir, IEnumerable<CdMergeRow> rows)
        {
            var m = MapOf(dir, false);
            if (m == null) return 0;
            var keep = new HashSet<string>(rows.Select(KeyOf), StringComparer.OrdinalIgnoreCase);
            var gone = m.Keys.Where(k => !keep.Contains(k)).ToList();
            foreach (var k in gone) m.Remove(k);
            return gone.Count;
        }

        /// <summary>Edits that cannot be written, in the selected blueprints only (a blueprint left out never blocks the update).</summary>
        public List<CdOverride> Invalid(IEnumerable<string> dirs) { return Selected(dirs).SelectMany(d => Of(d)).Where(x => x.Problem != null).ToList(); }

        /// <summary>The overrides for UpdateOptions.Overrides: the selected blueprints that have edits. Throws while any edit is invalid.</summary>
        public Dictionary<string, List<CdOverride>> ForUpdate(IEnumerable<string> dirs)
        {
            var list = dirs.ToList();
            var bad = Invalid(list);
            if (bad.Count > 0) throw new InvalidOperationException(bad.Count + " edited value(s) cannot be written: " + string.Join(", ", bad.Select(b => b.Key + " (" + b.Problem + ")")));
            var res = new Dictionary<string, List<CdOverride>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Selected(list)) { var l = Of(d); if (l.Count > 0) res[Norm(d)] = l; }
            return res;
        }
    }
}