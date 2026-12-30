using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Custom Data section saved before Update scripts (the Custom Data restore source).</summary>
    [DataContract]
    public class SavedSection
    {
        [DataMember(Name = "block", Order = 1)] public string Block;
        /// <summary>Index in BlueprintFile.AllBlocks() document order.</summary>
        [DataMember(Name = "ordinal", Order = 2)] public int Ordinal;
        [DataMember(Name = "section", Order = 3)] public string Section;
        [DataMember(Name = "text", Order = 4)] public string Text;
    }

    /// <summary>One compressed snapshot in Blueprints\.history\&lt;family&gt;\. The .json next to the archive holds this.</summary>
    [DataContract]
    public class SnapshotInfo
    {
        /// <summary>"&lt;family folder&gt;/&lt;archive name without extension&gt;".</summary>
        [DataMember(Name = "id", Order = 1)] public string Id;
        [DataMember(Name = "family", Order = 2)] public string Family;
        [DataMember(Name = "blueprint", Order = 3)] public string Blueprint;
        /// <summary>Folder path relative to local with '/' at the time of the snapshot (where Restore puts it back).</summary>
        [DataMember(Name = "relPath", Order = 4)] public string RelPath;
        [DataMember(Name = "trigger", Order = 5)] public string Trigger;
        /// <summary>ISO 8601 UTC.</summary>
        [DataMember(Name = "created", Order = 6)] public string Created;
        /// <summary>zip | 7z</summary>
        [DataMember(Name = "format", Order = 7)] public string Format;
        [DataMember(Name = "originalBytes", Order = 8)] public long OriginalBytes;
        [DataMember(Name = "packedBytes", Order = 9)] public long PackedBytes;
        [DataMember(Name = "files", Order = 10)] public int Files;
        [DataMember(Name = "ownedCustomData", Order = 11, EmitDefaultValue = false)] public List<SavedSection> OwnedCustomData;
        /// <summary>v13: recycle bin only: when the bin entry is purged (ISO 8601 UTC; the kill time + 30 days).</summary>
        [DataMember(Name = "expires", Order = 12, EmitDefaultValue = false)] public string Expires;

        public string ArchivePath, MetaPath;
        /// <summary>v13: a killed blueprint in the recycle bin (Blueprints\.history\.bin).</summary>
        public bool InBin { get { return Id != null && Id.StartsWith(HistoryStore.BinFolder + "/", StringComparison.OrdinalIgnoreCase); } }
        /// <summary>v13: the bin expiry in UTC; null when not set.</summary>
        public DateTime? ExpiresUtc
        {
            get
            {
                DateTime t;
                return !string.IsNullOrEmpty(Expires) && DateTime.TryParse(Expires, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t : (DateTime?)null;
            }
        }

        public DateTime CreatedLocal
        {
            get
            {
                DateTime t;
                return DateTime.TryParse(Created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t.ToLocalTime() : DateTime.MinValue;
            }
        }
        public string ArchiveName { get { return ArchivePath == null ? null : Path.GetFileName(ArchivePath); } }
    }

    /// <summary>
    /// Single backup policy: every write to a blueprint snapshots its folder here first. Store: Blueprints\.history beside local (the game never
    /// lists it; the indexer skips it). Archives are 7-Zip when 7z.exe is found, else Zip. Retention is per family: the latest snapshot of the family's newest FULL blueprint (by bp.sbc time; a newer "Part of"
    /// subgrid part does not count) is kept, and, when the blueprint just snapshotted is not that one, also the latest snapshot of that blueprint, or of
    /// the newer part (at most 2). The family is the resolved one (grid identity) when <see cref="KeptLookup"/> is set.
    /// </summary>
    public class HistoryStore
    {
        public string Root { get; private set; }
        public string LocalRoot { get; private set; }
        public int KeepPerFamily { get; private set; }
        /// <summary>auto | zip | 7z</summary>
        public string Format { get; private set; }
        public string SevenZip { get; private set; }
        /// <summary>Family of a blueprint folder (the window passes the index's family). Default: sidecar family, else the name without version suffixes.</summary>
        public Func<string, string> FamilyOf;
        /// <summary>
        /// v12d: the resolved family (grid identity, subgrid parts) by name: its members newest first and which of them are only a part of another. When set,
        /// <see cref="Prune"/> follows it: the newest FULL blueprint's snapshot is kept even when a newer part exists, family members come from every
        /// folder of the library (not only the notes file's family), and a snapshot of a blueprint that is alive in another family is never pruned.
        /// null, or null for the family: the older rule (own family, newest blueprint) applies.
        /// </summary>
        public Func<string, KeptFamily> KeptLookup;

        static readonly object Gate = new object();

        /// <summary>v13: the recycle bin folder under the store: killed blueprints, kept <see cref="BinDays"/> days after the kill. The family retention never sees it.</summary>
        public const string BinFolder = ".bin";
        public const int BinDays = 30;
        public string BinRoot { get { return Path.Combine(Root, BinFolder); } }

        public HistoryStore(string root, string localRoot, int keepPerFamily = 2, string format = "auto", string sevenZipExe = null)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\', '/');
            LocalRoot = Path.GetFullPath(localRoot).TrimEnd('\\', '/');
            KeepPerFamily = Math.Max(1, Math.Min(2, keepPerFamily));
            Format = string.IsNullOrWhiteSpace(format) ? "auto" : format.Trim().ToLowerInvariant();
            SevenZip = FindSevenZip(sevenZipExe);
            if (Format == "7z" && SevenZip == null) throw new FileNotFoundException("SnapshotFormat is 7z but 7z.exe was not found");
        }

        public static HistoryStore For(AppSettings s)
        {
            return new HistoryStore(s.HistoryRoot, AppSettings.Expand(s.BlueprintsDir), s.SnapshotsPerFamily, s.SnapshotFormat, s.SevenZipExe);
        }

        public bool Uses7z { get { return Format != "zip" && SevenZip != null; } }
        public string FormatText { get { return Uses7z ? "7-Zip" : "Zip"; } }

        public static string FindSevenZip(string configured)
        {
            var c = AppSettings.Expand(configured);
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                var p = Path.Combine(pf, "7-Zip", "7z.exe");
                if (File.Exists(p)) return p;
            }
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { if (d.Trim().Length > 0 && File.Exists(Path.Combine(d.Trim(), "7z.exe"))) return Path.Combine(d.Trim(), "7z.exe"); } catch { }
            }
            return null;
        }

        public static string SafeName(string s)
        {
            s = (s ?? "").Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = Regex.Replace(s, @"\s+", " ").Trim().TrimEnd('.');
            if (s.Length == 0) s = "_";
            return s.Length > 60 ? s.Substring(0, 60).TrimEnd() : s;
        }

        /// <summary>
        /// Family of a blueprint folder, computed the way the library does it (sidecar family, else from all folder names under local), so a
        /// snapshot lands in the same .history\&lt;family&gt; folder whichever command takes it. Falls back to the folder's own notes file / name.
        /// </summary>
        string DefaultFamily(string dir)
        {
            try
            {
                var full = Path.GetFullPath(dir).TrimEnd('\\', '/');
                var e = LibraryEntries().FirstOrDefault(x => string.Equals(Path.GetFullPath(x.Path).TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase));
                if (e != null && !string.IsNullOrWhiteSpace(e.Family)) return e.Family.Trim();
            }
            catch { }
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (sc != null && !string.IsNullOrWhiteSpace(sc.Family)) return sc.Family.Trim();
            }
            catch { }
            return FamilyName.Guess(Path.GetFileName(dir.TrimEnd('\\', '/')));
        }

        /// <summary>Compresses the whole blueprint folder into the store, then applies the family's retention. Returns the snapshot.</summary>
        public SnapshotInfo Snapshot(string dir, string trigger, string family = null, List<SavedSection> owned = null, ICollection<string> protectIds = null)
        {
            return SnapshotAs(dir, trigger, family, owned, protectIds, null, null, null);
        }

        /// <summary>
        /// Snapshot with the blueprint name, relative path and creation time given by the caller (null = from the folder / now).
        /// </summary>
        public SnapshotInfo SnapshotAs(string dir, string trigger, string family, List<SavedSection> owned, ICollection<string> protectIds, string relPath, string blueprintName, DateTime? createdUtc)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (!File.Exists(Path.Combine(dir, "bp.sbc"))) throw new FileNotFoundException("no bp.sbc in " + dir);
            if (dir.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("cannot snapshot a folder inside the history store");
            family = string.IsNullOrWhiteSpace(family) ? (FamilyOf != null ? FamilyOf(dir) : null) : family;
            if (string.IsNullOrWhiteSpace(family)) family = DefaultFamily(dir);
            lock (Gate)
            {
                var famDir = Path.Combine(Root, SafeName(family));
                var name = string.IsNullOrWhiteSpace(blueprintName) ? Path.GetFileName(dir) : blueprintName;
                string stem; int fileCount; long orig;
                var archive = Pack(dir, famDir, name, createdUtc, out stem, out fileCount, out orig);
                var info = new SnapshotInfo
                {
                    Id = SafeName(family) + "/" + stem, Family = family, Blueprint = name, RelPath = relPath ?? LibraryScan.RelPath(LocalRoot, dir), Trigger = trigger ?? "",
                    Created = createdUtc.HasValue ? createdUtc.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : Sidecar.NowIso(), Format = Uses7z ? "7z" : "zip", OriginalBytes = orig, PackedBytes = new FileInfo(archive).Length, Files = fileCount,
                    OwnedCustomData = owned != null && owned.Count > 0 ? owned : null, ArchivePath = archive, MetaPath = Path.Combine(famDir, stem + ".json"),
                };
                WriteMeta(info);
                Log.Info("Snapshot " + info.Id + " (" + trigger + "): " + BlueprintIndex.FormatBytes(orig) + " -> " + BlueprintIndex.FormatBytes(info.PackedBytes) + " " + FormatText);
                var protect = new HashSet<string>(protectIds ?? new string[0], StringComparer.OrdinalIgnoreCase) { info.Id };
                Prune(family, protect, info.RelPath);
                return info;
            }
        }

        /// <summary>Compresses a blueprint folder into <paramref name="folder"/> (checked archive, written under a temp name first). Returns the archive path.</summary>
        string Pack(string dir, string folder, string name, DateTime? createdUtc, out string stem, out int fileCount, out long orig)
        {
            Directory.CreateDirectory(folder);
            stem = (createdUtc.HasValue ? createdUtc.Value.ToLocalTime() : DateTime.Now).ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "_" + SafeName(name);
            var ext = Uses7z ? ".7z" : ".zip";
            var archive = Path.Combine(folder, stem + ext);
            for (int i = 2; File.Exists(archive) || File.Exists(Path.Combine(folder, Path.GetFileNameWithoutExtension(archive) + ".json")); i++) archive = Path.Combine(folder, stem + "-" + i + ext);
            stem = Path.GetFileNameWithoutExtension(archive);
            var files = new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories);
            fileCount = files.Length;
            orig = files.Sum(f => f.Length);
            var tmp = archive + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            try
            {
                if (Uses7z) Run7z("a -t7z -mx=5 -bd -y \"" + tmp + "\" *", dir, "-t7z needs the temp name", true);
                else ZipFile.CreateFromDirectory(dir, tmp, CompressionLevel.Optimal, false);
                VerifyArchive(tmp, files.Length, dir);
                File.Move(tmp, archive);
            }
            catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } throw; }
            return archive;
        }

        // ---------- v13: recycle bin ----------

        /// <summary>
        /// v13 Kill: compresses the blueprint folder into the recycle bin (Blueprints\.history\.bin, the same format as every snapshot) with an expiry of
        /// <paramref name="days"/> days after <paramref name="killedUtc"/>. No family retention applies to the bin; <see cref="PurgeBin"/> removes expired entries.
        /// The caller deletes the folder afterwards.
        /// </summary>
        public SnapshotInfo SnapshotToBin(string dir, string trigger, string family = null, DateTime? killedUtc = null, int days = BinDays)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (!File.Exists(Path.Combine(dir, "bp.sbc"))) throw new FileNotFoundException("no bp.sbc in " + dir);
            if (dir.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("cannot snapshot a folder inside the history store");
            family = string.IsNullOrWhiteSpace(family) ? (FamilyOf != null ? FamilyOf(dir) : null) : family;
            if (string.IsNullOrWhiteSpace(family)) family = DefaultFamily(dir);
            var killed = (killedUtc ?? DateTime.UtcNow).ToUniversalTime();
            lock (Gate)
            {
                var name = Path.GetFileName(dir);
                string stem; int fileCount; long orig;
                var archive = Pack(dir, BinRoot, name, killed, out stem, out fileCount, out orig);
                var info = new SnapshotInfo
                {
                    Id = BinFolder + "/" + stem, Family = family, Blueprint = name, RelPath = LibraryScan.RelPath(LocalRoot, dir), Trigger = trigger ?? "",
                    Created = killed.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), Format = Uses7z ? "7z" : "zip", OriginalBytes = orig,
                    PackedBytes = new FileInfo(archive).Length, Files = fileCount, ArchivePath = archive, MetaPath = Path.Combine(BinRoot, stem + ".json"),
                    Expires = killed.AddDays(days).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                };
                WriteMeta(info);
                Log.Info("Recycle bin: " + info.Id + " (" + trigger + "): " + BlueprintIndex.FormatBytes(orig) + " -> " + BlueprintIndex.FormatBytes(info.PackedBytes) + " " + FormatText + ", expires " + info.Expires);
                return info;
            }
        }

        /// <summary>v13: the recycle bin entries, newest kill first.</summary>
        public List<SnapshotInfo> ListBin()
        {
            var res = new List<SnapshotInfo>();
            if (!Directory.Exists(BinRoot)) return res;
            foreach (var m in Directory.EnumerateFiles(BinRoot, "*.json"))
            {
                var i = ReadMeta(m);
                if (i != null) res.Add(i);
            }
            return res.OrderByDescending(i => i.Created, StringComparer.Ordinal).ThenByDescending(i => i.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// v13: removes the bin entries whose expiry is at or before <paramref name="nowUtc"/> (an entry without an expiry gets kill time + 30 days). Every purge
        /// is logged. Returns what was purged. Called when the app starts (it is not always running) and while it runs.
        /// </summary>
        public List<SnapshotInfo> PurgeBin(DateTime nowUtc)
        {
            var purged = new List<SnapshotInfo>();
            lock (Gate)
            {
                foreach (var s in ListBin())
                {
                    var exp = ExpiryOf(s);
                    if (exp == null || exp.Value > nowUtc.ToUniversalTime()) continue;
                    try
                    {
                        if (s.ArchivePath != null && File.Exists(s.ArchivePath)) File.Delete(s.ArchivePath);
                        if (File.Exists(s.MetaPath)) File.Delete(s.MetaPath);
                        purged.Add(s);
                        Log.Info("Recycle bin: purged " + s.Id + " (" + (s.RelPath ?? s.Blueprint) + ", killed " + s.Created + ", expired " + exp.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + ", " + BlueprintIndex.FormatBytes(s.PackedBytes) + ")");
                    }
                    catch (Exception ex) { Log.Warn("Recycle bin: could not purge " + s.Id + ": " + ex.Message); }
                }
            }
            if (purged.Count > 0) Log.Info("Recycle bin: " + purged.Count + " expired entr" + (purged.Count == 1 ? "y" : "ies") + " purged");
            return purged;
        }

        /// <summary>The expiry of a bin entry: its own, else kill time + 30 days; null when neither can be read.</summary>
        static DateTime? ExpiryOf(SnapshotInfo s)
        {
            var exp = s.ExpiresUtc;
            if (exp == null) { DateTime k; if (DateTime.TryParse(s.Created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out k)) exp = k.AddDays(BinDays); }
            return exp;
        }

        /// <summary>
        /// v13 fix (History tab freeze): purges expired bin entries only when the store lock is free within <paramref name="waitMs"/>. The lock is
        /// shared by every snapshot, restore and kill of the process (a 7-Zip run of a big blueprint holds it for many seconds), so a caller that must
        /// not wait gets an empty list and the purge is postponed to the next call (logged). Nothing is locked when nothing has expired.
        /// </summary>
        public List<SnapshotInfo> TryPurgeBin(DateTime nowUtc, int waitMs = 0)
        {
            var now = nowUtc.ToUniversalTime();
            if (!ListBin().Any(s => { var e = ExpiryOf(s); return e.HasValue && e.Value <= now; })) return new List<SnapshotInfo>();
            if (!System.Threading.Monitor.TryEnter(Gate, Math.Max(0, waitMs))) { Log.Info("Recycle bin: purge postponed (a snapshot, restore or kill is running)"); return new List<SnapshotInfo>(); }
            try { return PurgeBin(nowUtc); }
            finally { System.Threading.Monitor.Exit(Gate); }
        }

        /// <summary>
        /// v13 fix: what the History tab shows: every snapshot plus the recycle bin, newest first. Never waits for the store lock (listing reads only
        /// the .json files; the purge is tried, see <see cref="TryPurgeBin"/>), so the tab never hangs behind a running snapshot.
        /// </summary>
        public List<SnapshotInfo> LoadForView(DateTime nowUtc, int purgeWaitMs = 0)
        {
            TryPurgeBin(nowUtc, purgeWaitMs);
            return List().Concat(ListBin()).OrderByDescending(s => s.CreatedLocal).ThenByDescending(s => s.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>Runs <paramref name="a"/> while holding the store lock (tests: stands in for a long snapshot on another thread).</summary>
        public static void WithStoreLock(Action a) { lock (Gate) a(); }

        /// <summary>
        /// v13 migration: moves an existing snapshot (an old "Before delete of" one in a family folder) into the recycle bin with the given expiry. The archive
        /// and its .json move; nothing is unpacked. Logged. Returns the bin entry.
        /// </summary>
        public SnapshotInfo MoveToBin(SnapshotInfo s, DateTime expiresUtc)
        {
            if (s == null || s.InBin) return s;
            lock (Gate)
            {
                Directory.CreateDirectory(BinRoot);
                var stem = Path.GetFileNameWithoutExtension(s.ArchivePath);
                var ext = Path.GetExtension(s.ArchivePath);
                var target = Path.Combine(BinRoot, stem + ext);
                for (int i = 2; File.Exists(target) || File.Exists(Path.Combine(BinRoot, Path.GetFileNameWithoutExtension(target) + ".json")); i++) target = Path.Combine(BinRoot, stem + "-" + i + ext);
                File.Move(s.ArchivePath, target);
                var oldMeta = s.MetaPath; var oldId = s.Id;
                s.ArchivePath = target;
                s.MetaPath = Path.Combine(BinRoot, Path.GetFileNameWithoutExtension(target) + ".json");
                s.Id = BinFolder + "/" + Path.GetFileNameWithoutExtension(target);
                s.Expires = expiresUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                WriteMeta(s);
                try { File.Delete(oldMeta); } catch { }
                Log.Info("Recycle bin: moved " + oldId + " -> " + s.Id + ", expires " + s.Expires);
                return s;
            }
        }

        void VerifyArchive(string archive, int expectedFiles, string dir)
        {
            if (!File.Exists(archive) || new FileInfo(archive).Length == 0) throw new IOException("snapshot archive was not written");
            if (Uses7z)
            {
                // 7z needs a known extension to test a .tmp file: pass the type
                Run7z("t -t7z -bd \"" + archive + "\"", Root, null, false);
                return;
            }
            using (var z = ZipFile.OpenRead(archive))
            {
                int n = z.Entries.Count(e => !string.IsNullOrEmpty(e.Name));
                if (n != expectedFiles) throw new IOException("snapshot has " + n + " files, folder has " + expectedFiles);
                var sbc = z.Entries.FirstOrDefault(e => string.Equals(e.FullName, "bp.sbc", StringComparison.OrdinalIgnoreCase));
                if (sbc == null || sbc.Length != new FileInfo(Path.Combine(dir, "bp.sbc")).Length) throw new IOException("snapshot bp.sbc size mismatch");
            }
        }

        void Run7z(string args, string workDir, string note, bool create)
        {
            var psi = new ProcessStartInfo(SevenZip, args) { WorkingDirectory = workDir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                var outText = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                var err = errTask.Result;
                if (p.ExitCode != 0) throw new IOException("7z " + args.Split(' ')[0] + " failed (exit " + p.ExitCode + "): " + (err + " " + outText).Trim());
            }
        }

        static DataContractJsonSerializer Ser() { return new DataContractJsonSerializer(typeof(SnapshotInfo)); }

        static void WriteMeta(SnapshotInfo info)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  ")) Ser().WriteObject(w, info);
                File.WriteAllText(info.MetaPath, Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + Environment.NewLine, new UTF8Encoding(false));
            }
        }

        static SnapshotInfo ReadMeta(string metaPath)
        {
            try
            {
                SnapshotInfo i;
                using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(File.ReadAllText(metaPath)))) i = (SnapshotInfo)Ser().ReadObject(ms);
                if (i == null) return null;
                i.MetaPath = metaPath;
                var dir = Path.GetDirectoryName(metaPath);
                var stem = Path.GetFileNameWithoutExtension(metaPath);
                var a7 = Path.Combine(dir, stem + ".7z"); var az = Path.Combine(dir, stem + ".zip");
                i.ArchivePath = File.Exists(a7) ? a7 : File.Exists(az) ? az : null;
                return i.ArchivePath == null ? null : i;
            }
            catch (Exception ex) { Log.Warn("Snapshot info " + metaPath + " ignored: " + ex.Message); return null; }
        }

        /// <summary>All snapshots (optionally of one family), newest first.</summary>
        public List<SnapshotInfo> List(string family = null)
        {
            var res = new List<SnapshotInfo>();
            if (!Directory.Exists(Root)) return res;
            IEnumerable<string> dirs = family == null ? Directory.EnumerateDirectories(Root) : new[] { Path.Combine(Root, SafeName(family)) };
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d) || Path.GetFileName(d).StartsWith(".")) continue;
                foreach (var m in Directory.EnumerateFiles(d, "*.json"))
                {
                    var i = ReadMeta(m);
                    if (i != null) res.Add(i);
                }
            }
            return res.OrderByDescending(i => i.Created, StringComparer.Ordinal).ThenByDescending(i => i.Id, StringComparer.Ordinal).ToList();
        }

        public SnapshotInfo Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            id = id.Replace('\\', '/').Trim();
            var all = List().Concat(ListBin()).ToList();   // v13: the recycle bin too
            return all.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(i => string.Equals(Path.GetFileNameWithoutExtension(i.ArchivePath), id, StringComparison.OrdinalIgnoreCase));
        }

        static string NormRel(string rel) { return (rel ?? "").Replace('\\', '/').Trim('/'); }

        /// <summary>The blueprints under local with their family (sidecar family, else from the names) and bp.sbc time.</summary>
        List<BpEntry> LibraryEntries()
        {
            var list = new List<BpEntry>();
            foreach (var d in LibraryScan.BlueprintDirs(LocalRoot))
            {
                try
                {
                    list.Add(new BpEntry { Name = Path.GetFileName(d), Path = d, SbcTicks = File.GetLastWriteTimeUtc(Path.Combine(d, "bp.sbc")).Ticks });
                }
                catch { }
            }
            BlueprintIndex.ReadSidecars(list);
            return list;
        }

        /// <summary>
        /// Retention per family (Daniel's rule): keep the latest snapshot of the family's newest FULL blueprint (newest by bp.sbc time; v12d: a
        /// newer "Part of" subgrid part does not count, and its own latest snapshot is kept too), and, when the blueprint just snapshotted is not that one,
        /// also the latest snapshot of that blueprint. At most KeepPerFamily (2), plus the
        /// protected ids (delete batches, the snapshot a restore puts back). A snapshot of a blueprint that no longer exists and is not a delete
        /// snapshot is dropped; a delete snapshot is kept while no later snapshot of that blueprint exists, so a deleted blueprint can be put back.
        /// </summary>
        public List<SnapshotInfo> Prune(string family, ICollection<string> protect = null)
        {
            return Prune(family, protect, null);
        }

        List<SnapshotInfo> Prune(string family, ICollection<string> protect, string justSnapshottedRel)
        {
            var list = List(family);   // newest first
            var keep = new HashSet<string>(protect ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var lib = LibraryEntries();
            KeptFamily kept = null;
            try { if (KeptLookup != null) kept = KeptLookup(family); } catch (Exception ex) { Log.Warn("Kept lookup failed, using the own family: " + ex.Message); }
            if (kept != null && kept.Members.Count == 0) kept = null;
            // v12d: with the resolved family the members are its blueprints (newest first); a snapshot whose blueprint lives in the library but in another
            // family (an older .history folder of its own family) is left alone
            var members = kept != null ? kept.Members.Where(m => m.Path != null).ToList()
                : lib.Where(e => string.Equals(e.Family, family, StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var elsewhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (kept != null)
            {
                var mine = new HashSet<string>(members.Select(e => NormRel(LibraryScan.RelPath(LocalRoot, e.Path))), StringComparer.OrdinalIgnoreCase);
                foreach (var e in lib) { var r = NormRel(LibraryScan.RelPath(LocalRoot, e.Path)); if (!mine.Contains(r)) elsewhere.Add(r); }
            }
            var live = new HashSet<string>(members.Select(e => NormRel(LibraryScan.RelPath(LocalRoot, e.Path))), StringComparer.OrdinalIgnoreCase);
            // a snapshot taken before its blueprint was moved has the old relPath: follow it to the moved folder when exactly one live
            // blueprint of the family has that folder name
            var byName = members.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            Func<SnapshotInfo, string> rel = i =>
            {
                var r = NormRel(i.RelPath);
                if (live.Contains(r)) return r;
                List<BpEntry> same;
                if (!(i.Trigger ?? "").StartsWith("Before delete of ", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(i.Blueprint) && byName.TryGetValue(i.Blueprint, out same) && same.Count == 1)
                    return NormRel(LibraryScan.RelPath(LocalRoot, same[0].Path));
                return r;
            };
            Func<string, SnapshotInfo> latestOf = r => list.FirstOrDefault(i => string.Equals(rel(i), r, StringComparison.OrdinalIgnoreCase));
            var just = justSnapshottedRel != null ? NormRel(justSnapshottedRel) : null;

            if (members.Count == 0)
            {
                // nothing of the family is left in local (all deleted): the newest snapshots stay, so they can be put back
                foreach (var i in list.Take(KeepPerFamily)) keep.Add(i.Id);
            }
            else
            {
                // v12d: the newest FULL blueprint (a newer "Part of" part is not it); without the resolved family that is the newest one
                var fullE = kept != null ? (kept.NewestFull ?? members[0]) : members[0];
                var newestRel = NormRel(LibraryScan.RelPath(LocalRoot, fullE.Path));
                var newestSnap = latestOf(newestRel);
                if (newestSnap != null) keep.Add(newestSnap.Id);
                var edited = just;
                if (edited == null && protect != null)
                {
                    var p = list.FirstOrDefault(i => protect.Contains(i.Id));
                    if (p != null) edited = rel(p);
                }
                if (edited != null && !string.Equals(edited, newestRel, StringComparison.OrdinalIgnoreCase) && KeepPerFamily >= 2)
                {
                    var editedSnap = latestOf(edited);
                    if (editedSnap != null) keep.Add(editedSnap.Id);
                }
                else if (kept != null && kept.NewestIsPart && KeepPerFamily >= 2)
                {
                    // the newest blueprint is a part of the full one: its latest snapshot stays too
                    var partSnap = latestOf(NormRel(LibraryScan.RelPath(LocalRoot, kept.Newest.Path)));
                    if (partSnap != null) keep.Add(partSnap.Id);
                }
                foreach (var i in list.Where(i => elsewhere.Contains(rel(i)))) keep.Add(i.Id);
                // deleted blueprints: keep the newest delete snapshot of each, until a later snapshot of it exists
                foreach (var g in list.Where(i => !live.Contains(rel(i))).GroupBy(rel, StringComparer.OrdinalIgnoreCase))
                {
                    var newest = g.First();
                    if ((newest.Trigger ?? "").StartsWith("Before delete of ", StringComparison.Ordinal)) keep.Add(newest.Id);
                }
                // never more than KeepPerFamily unless protected: drop the oldest unprotected kept ones (never the one just made)
                var justId = just != null ? list.FirstOrDefault(i => string.Equals(NormRel(i.RelPath), just, StringComparison.OrdinalIgnoreCase)) : null;
                var keptOrdered = list.Where(i => keep.Contains(i.Id) && !elsewhere.Contains(rel(i))).ToList();
                while (keptOrdered.Count > KeepPerFamily)
                {
                    var drop = keptOrdered.LastOrDefault(i => (protect == null || !protect.Contains(i.Id)) && (justId == null || i.Id != justId.Id));
                    if (drop == null) break;
                    keep.Remove(drop.Id);
                    keptOrdered.Remove(drop);
                }
            }
            // v13: every member of a user-made family keeps its own latest snapshot (persistent; outside the per-family cap above)
            foreach (var m in lib.Where(e => e.UserFamily != null))
            {
                var mr = NormRel(LibraryScan.RelPath(LocalRoot, m.Path));
                var ms = latestOf(mr);
                if (ms != null) keep.Add(ms.Id);
            }
            var removed = new List<SnapshotInfo>();
            foreach (var i in list.Where(i => !keep.Contains(i.Id)))
            {
                try { File.Delete(i.ArchivePath); File.Delete(i.MetaPath); removed.Add(i); Log.Info("Snapshot pruned (family " + family + " keeps the newest blueprint's latest snapshot and the edited one's): " + i.Id); }
                catch (Exception ex) { Log.Warn("Could not prune " + i.Id + ": " + ex.Message); }
            }
            return removed;
        }

        /// <summary>Reads one top-level file (for example the sidecar) out of a snapshot without unpacking the rest. null if it is not in there.</summary>
        public string ReadText(SnapshotInfo s, string fileName)
        {
            var b = ReadBytes(s, fileName);
            if (b == null) return null;
            using (var r = new StreamReader(new MemoryStream(b))) return r.ReadToEnd();
        }

        /// <summary>One top-level file of a snapshot as bytes (thumb.png, the sidecar ...), or null.</summary>
        public byte[] ReadBytes(SnapshotInfo s, string fileName)
        {
            if (s == null || s.ArchivePath == null || !File.Exists(s.ArchivePath)) return null;
            if (s.ArchivePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                if (SevenZip == null) return null;
                var tmp = Path.Combine(Path.GetTempPath(), "bpo-restore", Guid.NewGuid().ToString("N").Substring(0, 12));
                Directory.CreateDirectory(tmp);
                try
                {
                    Run7z("e -bd -y -o\"" + tmp + "\" \"" + s.ArchivePath + "\" \"" + fileName + "\"", Root, null, false);
                    var p = Path.Combine(tmp, fileName);
                    return File.Exists(p) ? File.ReadAllBytes(p) : null;
                }
                catch { return null; }
                finally { try { Directory.Delete(tmp, true); } catch { } }
            }
            using (var z = ZipFile.OpenRead(s.ArchivePath))
            {
                var e = z.Entries.FirstOrDefault(x => string.Equals(x.FullName, fileName, StringComparison.OrdinalIgnoreCase));
                if (e == null) return null;
                using (var st = e.Open())
                using (var ms = new MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
            }
        }

        /// <summary>Unpacks a snapshot into a new temp folder and returns it.</summary>
        public string Extract(SnapshotInfo s)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "bpo-restore", Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(tmp);
            if (s.ArchivePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                if (SevenZip == null) throw new FileNotFoundException("7z.exe is needed to restore " + s.ArchiveName);
                Run7z("x -bd -y -o\"" + tmp + "\" \"" + s.ArchivePath + "\"", Root, null, false);
            }
            else ZipFile.ExtractToDirectory(s.ArchivePath, tmp);
            if (!File.Exists(Path.Combine(tmp, "bp.sbc"))) throw new InvalidDataException(s.ArchiveName + " has no bp.sbc");
            return tmp;
        }

        /// <summary>
        /// Puts a snapshot back. Default target: its relPath under local. If the target exists, it is snapshotted first (restoring is a write)
        /// and its contents are replaced. Returns the folder written.
        /// </summary>
        public string Restore(SnapshotInfo s, string targetDir = null, bool snapshotFirst = true)
        {
            var target = targetDir ?? LibraryScan.FullPath(LocalRoot, string.IsNullOrEmpty(s.RelPath) ? s.Blueprint : s.RelPath);
            var tmp = Extract(s);
            try
            {
                if (Directory.Exists(target) && File.Exists(Path.Combine(target, "bp.sbc")) && snapshotFirst)
                    Snapshot(target, "Before restore of " + s.Id, s.Family, null, new[] { s.Id });
                ReplaceContents(tmp, target);
                Log.Info("Restored " + s.Id + " to " + target);
                return target;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        static void ReplaceContents(string from, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(target)) File.Delete(f);
            foreach (var d in Directory.GetDirectories(target)) Directory.Delete(d, true);
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(from.TrimEnd('\\').Length + 1);
                var dest = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(f, dest, true);
            }
        }
    }
}
