using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v18 B: which grids of a blueprint are the build itself. The core is the main grid plus the subgrids on a rotor,
    /// piston, hinge or wheel (TopBlockId). A grid held by a connector, landing gear or merge block (ConnectedEntityId)
    /// is loose. Projections are ignored. A shared host or base that is the largest grid is left out when the blueprint
    /// name points at a smaller grid, so the SHS base does not make unrelated ships one build.
    /// </summary>
    public static class CoreGrids
    {
        /// <summary>Bumped when the classification or the cached core block count changes, so the index re-reads bp.sbc. Not the index file version.</summary>
        public const int Version = 2;

        /// <summary>What one walk of bp.sbc collected. Filled by the index, then <see cref="Apply"/>.</summary>
        public class Acc
        {
            public class Grid
            {
                public string Id;
                public string Name = "";
                public int Blocks;
            }

            public struct Link
            {
                public int Grid;
                public string TopId;
            }

            public readonly List<Grid> Grids = new List<Grid>();
            public readonly List<Link> Links = new List<Link>();
            public readonly Dictionary<string, int> BlockGrid = new Dictionary<string, int>(StringComparer.Ordinal);
            int _cur = -1;

            public void BeginGrid()
            {
                Grids.Add(new Grid());
                _cur = Grids.Count - 1;
            }

            /// <summary>The first real EntityId of the grid (the one before its blocks). Zero is not an id.</summary>
            public void GridId(string id)
            {
                if (_cur < 0 || Grids[_cur].Id != null) return;
                if (string.IsNullOrEmpty(id) || id == "0") return;
                Grids[_cur].Id = id;
            }

            public void CountBlock() { if (_cur >= 0) Grids[_cur].Blocks++; }

            public void BlockId(string id)
            {
                if (_cur < 0 || string.IsNullOrEmpty(id) || id == "0") return;
                BlockGrid[id] = _cur;
            }

            /// <summary>A rotor, piston, hinge or wheel TopBlockId. Zero is not a link. A connector's ConnectedEntityId is not recorded.</summary>
            public void Top(string id)
            {
                if (_cur < 0 || string.IsNullOrEmpty(id) || id == "0") return;
                Links.Add(new Link { Grid = _cur, TopId = id });
            }

            public void EndGrid(string name)
            {
                if (_cur >= 0 && !string.IsNullOrEmpty(name)) Grids[_cur].Name = name;
            }
        }

        /// <summary>Write CoreGridIds, LooseGridIds, MainGridId, CoreBlocks and CoreIdsV onto the entry. The grid hash is not involved.</summary>
        public static void Apply(BpEntry e, Acc acc)
        {
            if (e == null) return;
            e.CoreIdsV = Version;
            e.CoreGridIds = null;
            e.LooseGridIds = null;
            e.MainGridId = null;
            e.CoreBlocks = 0;
            if (acc == null || acc.Grids.Count == 0) return;

            int n = acc.Grids.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            Func<int, int> find = null;
            find = i => parent[i] == i ? i : (parent[i] = find(parent[i]));
            foreach (var link in acc.Links)
            {
                int host;
                if (!acc.BlockGrid.TryGetValue(link.TopId, out host) || host == link.Grid) continue;
                int a = find(link.Grid), b = find(host);
                if (a != b) parent[a] = b;
            }

            int largest = 0;
            for (int i = 1; i < n; i++)
                if (acc.Grids[i].Blocks > acc.Grids[largest].Blocks) largest = i;

            int largestScore = Score(e.Name, acc.Grids[largest].Name);
            int pointed = -1;
            int pointedScore = largestScore;
            for (int i = 0; i < n; i++)
            {
                if (acc.Grids[i].Blocks >= acc.Grids[largest].Blocks) continue;
                int s = Score(e.Name, acc.Grids[i].Name);
                if (s > pointedScore || (pointed >= 0 && s == pointedScore && acc.Grids[i].Blocks > acc.Grids[pointed].Blocks))
                {
                    pointed = i;
                    pointedScore = s;
                }
            }

            var compScore = new Dictionary<int, int>();
            for (int i = 0; i < n; i++)
            {
                int c = find(i);
                int s;
                compScore.TryGetValue(c, out s);
                compScore[c] = s + acc.Grids[i].Blocks + 1;
            }
            int coreComp = find(largest);
            int bestScore = compScore[coreComp];
            foreach (var kv in compScore)
                if (kv.Value > bestScore) { coreComp = kv.Key; bestScore = kv.Value; }

            int skipComp = -1;
            string skipId = null;
            // The host skip applies only when a smaller grid's name matches the blueprint name better than the largest grid's name.
            if (pointed >= 0)
            {
                coreComp = find(pointed);
                int hostComp = find(largest);
                if (hostComp != coreComp) skipComp = hostComp;
                else skipId = acc.Grids[largest].Id;
            }

            var core = new List<string>();
            var loose = new List<string>();
            int main = -1;
            int coreBlocks = 0;
            for (int i = 0; i < n; i++)
            {
                int c = find(i);
                if (c == skipComp) continue;
                var id = acc.Grids[i].Id;
                if (skipId != null && !string.IsNullOrEmpty(id) && id == skipId) continue;
                if (c == coreComp)
                {
                    // Docked ships are loose and are not counted. A skipped host or base is not counted either.
                    coreBlocks += acc.Grids[i].Blocks;
                    if (string.IsNullOrEmpty(id)) continue;
                    core.Add(id);
                    if (main < 0 || acc.Grids[i].Blocks > acc.Grids[main].Blocks) main = i;
                }
                else if (!string.IsNullOrEmpty(id)) loose.Add(id);
            }
            e.CoreBlocks = coreBlocks;
            e.CoreGridIds = Join(core);
            e.LooseGridIds = Join(loose);
            e.MainGridId = main < 0 ? null : acc.Grids[main].Id;
        }

        /// <summary>How many of the blueprint's cleaned words (3 letters or more) are words of the grid name. An unnamed grid or a game default scores 0.</summary>
        static int Score(string blueprintName, string gridName)
        {
            if (string.IsNullOrWhiteSpace(gridName) || gridName == "(unnamed grid)") return 0;
            var rules = RootRules.Defaults();
            var cleaned = RootRules.Clean(gridName, rules);
            if (cleaned.Length == 0 || FamilyNames.IsGameDefault(cleaned)) return 0;
            var words = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in cleaned.Split(' '))
            {
                var w = RootRules.Word(raw);
                if (w.Length >= 3) words.Add(w);
            }
            if (words.Count == 0) return 0;
            int score = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in RootRules.Clean(blueprintName, rules).Split(' '))
            {
                var w = RootRules.Word(raw);
                if (w.Length < 3 || !seen.Add(w)) continue;
                if (words.Contains(w)) score++;
            }
            return score;
        }

        static string Join(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return null;
            var u = ids.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            return u.Length == 0 ? null : string.Join(",", u);
        }
    }
}
