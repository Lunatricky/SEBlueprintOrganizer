using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v18: guided cleanup progress, saved in settings.json (<see cref="AppSettings.Guided"/>).
    /// The player can stop, skip a step and resume it later. A later run shows only what is new
    /// since the last completed run, unless they ask for a full pass. Nothing here writes a blueprint.
    /// </summary>
    [DataContract]
    public class GuidedProgress
    {
        /// <summary>1..6. The step the player would open next.</summary>
        [DataMember(Order = 1, EmitDefaultValue = false)] public int CurrentStep;
        [DataMember(Order = 2, EmitDefaultValue = false)] public List<int> CompletedSteps;
        [DataMember(Order = 3, EmitDefaultValue = false)] public List<int> SkippedSteps;
        /// <summary>Family, join, multi-family or row keys the player chose to leave alone. A full pass shows them again.</summary>
        [DataMember(Order = 4, EmitDefaultValue = false)] public List<string> LeftAlone;
        /// <summary>The guided window has opened on its own once.</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)] public bool Shown;
        /// <summary>The wrap-up of a run was reached. Cleared when the next run starts; <see cref="RunsCompleted"/> stays.</summary>
        [DataMember(Order = 6, EmitDefaultValue = false)] public bool Completed;
        /// <summary>Blueprint keys already shown on a completed run. The next run can hide them.</summary>
        [DataMember(Order = 7, EmitDefaultValue = false)] public List<string> SeenKeys;
        /// <summary>How many runs have been finished. A new run uses this to show only what is new.</summary>
        [DataMember(Order = 8, EmitDefaultValue = false)] public int RunsCompleted;
        /// <summary>Set when a run starts after a finished one, so the next build shows only what is new.</summary>
        [DataMember(Order = 9, EmitDefaultValue = false)] public bool Delta;
        /// <summary>This run shows everything again, including leave-it-alone choices and seen blueprints.</summary>
        [DataMember(Order = 10, EmitDefaultValue = false)] public bool FullPass;

        public GuidedProgress() { ClearLists(); }

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) { ClearLists(); }

        void ClearLists()
        {
            CompletedSteps = new List<int>();
            SkippedSteps = new List<int>();
            LeftAlone = new List<string>();
            SeenKeys = new List<string>();
        }
    }

    /// <summary>v18: a round-2 "move to family" choice. The window applies it; the preview only reads it.</summary>
    public class GuidedMove
    {
        public string Key;
        public string Family;
    }

    /// <summary>
    /// v18: choices that change what duplicates round 2 can see. Null lists mean the preview default:
    /// accept every round-2 family, accept no hull join, and bin every safe copy. An empty list accepts none.
    /// </summary>
    public class GuidedDecisions
    {
        public List<string> AcceptedFamilies;
        public List<string> AcceptedJoins;
        public List<GuidedMove> Moves;
        /// <summary>Blueprint keys the player chose to bin. Null bins every safe copy on a duplicate step that was not skipped.</summary>
        public List<string> Binned;
        /// <summary>Round-1 family keys confirmed in step 2 (<c>family:pike</c>). Null keeps every round-1 family, which is the preview. An empty list confirms none, so step 3 does not bin their older copies.</summary>
        public List<string> ConfirmedRound1Families;
    }

    /// <summary>v18: how to build one guided pass. Null uses the defaults (25 rows, the whole library, the preview choices).</summary>
    public class GuidedOptions
    {
        public RootRules Rules;
        /// <summary>0 uses <see cref="GuidedCleanup.RowsPerScreen"/>.</summary>
        public int RowsPerScreen;
        public bool FullPass;
        /// <summary>Null follows <see cref="GuidedProgress.Delta"/>. True shows only unseen blueprints.</summary>
        public bool? OnlyNew;
        public GuidedDecisions Decisions;
        /// <summary>When set, only blocks whose name, root or a row matches. The plan itself is still built from the whole library.</summary>
        public string Name;
    }

    /// <summary>v18: one blueprint on a guided screen.</summary>
    public class GuidedRow
    {
        public string Key;
        public string Name;
        public string RelPath;
        public string Family;
        public string Variant;
        public string Status;
        public string Reason;
        public string Flag;
        public bool Selected;
        /// <summary>An older copy sitting under its variant's keeper.</summary>
        public bool Folded;
        /// <summary>Shown so a fold has its keeper. Not a new decision, and not remembered as seen again.</summary>
        public bool Context;
        /// <summary>The keeper repeated at the top of a later screen of a family that did not fit on one screen.</summary>
        public bool Repeated;
        public bool SafeKill;
        public bool NeedsCheck;
        /// <summary>The keeper names this older copy is folded under.</summary>
        public string FoldUnder;
        public BpEntry Entry;
    }

    /// <summary>v18: one variant. Keepers first, older copies folded under them.</summary>
    public class GuidedVariant
    {
        public string Name;
        public List<GuidedRow> Keepers = new List<GuidedRow>();
        public List<GuidedRow> Older = new List<GuidedRow>();
    }

    /// <summary>v18: one family, join, multi-family group or duplicate group. Packed in the order it is given.</summary>
    public class GuidedBlock
    {
        public string Key;
        /// <summary>family, join, multi or duplicates.</summary>
        public string Kind;
        public string Name;
        public string Root;
        public int Round;
        public int Certainty;
        public string Note;
        /// <summary>The family a lone blueprint or an offer would join.</summary>
        public string Existing;
        public bool LeaveAloneOption;
        /// <summary>False on a duplicate group that fits on a shared screen: only the older copies are rows. A family, and any block that needed its own screen, shows the keepers.</summary>
        public bool ShowKeepers;
        public List<string> Picker = new List<string>();
        public List<GuidedVariant> Variants = new List<GuidedVariant>();

        public int RowCount
        {
            get
            {
                int n = 0;
                foreach (var v in Variants ?? new List<GuidedVariant>())
                {
                    if (v == null) continue;
                    if (ShowKeepers && v.Keepers != null) n += v.Keepers.Count;
                    if (v.Older != null) n += v.Older.Count;
                }
                return n;
            }
        }
    }

    /// <summary>v18: one screen of about <see cref="GuidedCleanup.RowsPerScreen"/> rows.</summary>
    public class GuidedScreen
    {
        public int Number;
        public int RowCount;
        /// <summary>The family did not fit in the cap, so this screen is its own and is not shared.</summary>
        public bool OwnFamily;
        public string FamilyName;
        public List<GuidedBlock> Blocks = new List<GuidedBlock>();
    }

    /// <summary>v18: the counts on step 1.</summary>
    public class GuidedMeet
    {
        public int Blueprints;
        public int LibraryBlueprints;
        public bool OnlyNew;
        public int ExistingFamilies;
        public int Round1Families;
        public int SafeDuplicates;
        public int Ambiguous;
        public int MultiFamily;
        public int Joins;
        public int Round2Items;
    }

    /// <summary>v18: the counts on the wrap-up. A skipped step's work is counted as skipped, not created or binned.</summary>
    public class GuidedWrap
    {
        public int FamiliesCreated;
        public int Joined;
        public int CopiesBinned;
        public int LeftAlone;
        public int Skipped;
        public int StepsSkipped;
    }

    /// <summary>v18: one of the six guided steps.</summary>
    public class GuidedStep
    {
        public int Number;
        public string Title;
        public string Story;
        public GuidedMeet Meet;
        public GuidedWrap Wrap;
        public List<GuidedScreen> Screens = new List<GuidedScreen>();
        public int Rows;
        public int SafeKills;
        public int NeedsCheck;
    }

    /// <summary>v18: the six steps for one pass. Read only.</summary>
    public class GuidedFlow
    {
        public List<GuidedStep> Steps = new List<GuidedStep>();
        public bool OnlyNew;
        public bool FullPass;
        /// <summary>"blueprint key -&gt; family" for a round-2 choice the preview applied on a copy of the library.</summary>
        public List<string> Applied = new List<string>();

        public GuidedStep Step(int number)
        {
            if (Steps == null) return null;
            for (int i = 0; i < Steps.Count; i++) if (Steps[i] != null && Steps[i].Number == number) return Steps[i];
            return null;
        }
    }

    /// <summary>
    /// v18: the guided library cleanup, without a window. Six steps, screens of about 25 rows, and progress
    /// the player can skip and resume. Families are packed in certainty order and are not reshuffled to fill a gap.
    /// A family bigger than the cap gets its own screen or screens, each variant's keeper with its older copies folded under it.
    /// Duplicates reuse <see cref="RootDupGroups"/>, so a numbered series and an older copy with more blocks stay out of the bin.
    /// Nothing here writes a blueprint, a notes file or a family. The window does that later.
    /// </summary>
    public static class GuidedCleanup
    {
        public const int RowsPerScreen = 25;
        public const int StepCount = 6;
        public const int MeetStep = 1;
        public const int Families1 = 2;
        public const int Duplicates1 = 3;
        public const int Families2 = 4;
        public const int Duplicates2 = 5;
        public const int WrapStep = 6;
        public const string LeaveAloneLabel = "Leave it alone";

        public const string TitleMeet = "Meet your library";
        public const string TitleFamilies1 = "Families, round 1";
        public const string TitleDuplicates1 = "Duplicates, round 1";
        public const string TitleFamilies2 = "Families, round 2";
        public const string TitleDuplicates2 = "Duplicates, round 2";
        public const string TitleWrap = "Wrap-up";

        /// <summary>True until the guided window has opened on its own once.</summary>
        public static bool OpenOnFirstRun(GuidedProgress progress) { return progress == null || !progress.Shown; }

        public static void Ensure(GuidedProgress progress)
        {
            if (progress == null) return;
            if (progress.CompletedSteps == null) progress.CompletedSteps = new List<int>();
            if (progress.SkippedSteps == null) progress.SkippedSteps = new List<int>();
            if (progress.LeftAlone == null) progress.LeftAlone = new List<string>();
            if (progress.SeenKeys == null) progress.SeenKeys = new List<string>();
        }

        public static void MarkShown(GuidedProgress progress)
        {
            if (progress == null) return;
            progress.Shown = true;
        }

        /// <summary>The step to open: the current one when it is still pending, otherwise the first that is not completed and not skipped. 0 when every step is done or skipped.</summary>
        public static int NextStep(GuidedProgress progress)
        {
            if (progress == null) return MeetStep;
            Ensure(progress);
            if (progress.CurrentStep >= 1 && progress.CurrentStep <= StepCount && !Has(progress.CompletedSteps, progress.CurrentStep) && !Has(progress.SkippedSteps, progress.CurrentStep))
                return progress.CurrentStep;
            for (int s = 1; s <= StepCount; s++)
                if (!Has(progress.CompletedSteps, s) && !Has(progress.SkippedSteps, s)) return s;
            return 0;
        }

        public static void CompleteStep(GuidedProgress progress, int step)
        {
            if (progress == null || step < 1 || step > StepCount) return;
            Ensure(progress);
            Remove(progress.SkippedSteps, step);
            Add(progress.CompletedSteps, step);
            progress.CurrentStep = NextAfter(progress, step);
        }

        public static void SkipStep(GuidedProgress progress, int step)
        {
            if (progress == null || step < 1 || step > StepCount) return;
            Ensure(progress);
            Remove(progress.CompletedSteps, step);
            Add(progress.SkippedSteps, step);
            progress.CurrentStep = NextAfter(progress, step);
        }

        /// <summary>Puts a skipped or completed step back. The player continues from it.</summary>
        public static void ResumeStep(GuidedProgress progress, int step)
        {
            if (progress == null || step < 1 || step > StepCount) return;
            Ensure(progress);
            Remove(progress.SkippedSteps, step);
            Remove(progress.CompletedSteps, step);
            progress.CurrentStep = step;
        }

        public static void LeaveAlone(GuidedProgress progress, string key)
        {
            if (progress == null || string.IsNullOrWhiteSpace(key)) return;
            Ensure(progress);
            var k = Norm(key);
            if (k.Length == 0) return;
            if (!progress.LeftAlone.Any(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase))) progress.LeftAlone.Add(k);
        }

        public static void RememberSeen(GuidedProgress progress, IEnumerable<string> keys)
        {
            if (progress == null) return;
            Ensure(progress);
            foreach (var raw in keys ?? new string[0])
            {
                var k = BlueprintKey(raw);
                if (k.Length == 0) continue;
                if (!progress.SeenKeys.Any(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase))) progress.SeenKeys.Add(k);
            }
        }

        /// <summary>Marks the run finished and remembers the blueprint keys it showed.</summary>
        public static void FinishRun(GuidedProgress progress, IEnumerable<string> keys)
        {
            if (progress == null) return;
            Ensure(progress);
            progress.Shown = true;
            progress.Completed = true;
            progress.Delta = false;
            progress.FullPass = false;
            progress.RunsCompleted = progress.RunsCompleted + 1;
            progress.CurrentStep = WrapStep;
            if (!Has(progress.CompletedSteps, WrapStep)) progress.CompletedSteps.Add(WrapStep);
            RememberSeen(progress, keys);
        }

        /// <summary>Starts another run. Seen keys and leave-it-alone choices stay. A full pass shows them again; otherwise only what is new.</summary>
        public static void BeginRun(GuidedProgress progress, bool fullPass)
        {
            if (progress == null) return;
            Ensure(progress);
            bool seen = progress.SeenKeys != null && progress.SeenKeys.Count > 0;
            progress.FullPass = fullPass;
            progress.Delta = !fullPass && (progress.Completed || progress.RunsCompleted > 0 || seen);
            progress.Completed = false;
            progress.CompletedSteps = new List<int>();
            progress.SkippedSteps = new List<int>();
            progress.CurrentStep = MeetStep;
        }

        /// <summary>The blueprint key the progress lists use. Same shape as a declined suggestion: folder below the library, lower case.</summary>
        public static string BlueprintKey(BpEntry entry) { return FamilyProposals.DeclineKey(entry); }

        static string BlueprintKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            return raw.Replace('\\', '/').Trim('/').ToLowerInvariant();
        }

        public static string FamilyKey(RootFamily family)
        {
            return "family:" + (family == null || family.Root == null ? "" : family.Root.ToLowerInvariant());
        }

        public static string JoinKey(RootMerge merge)
        {
            var lone = merge == null ? "" : BlueprintKey(merge.Lone);
            var root = merge == null || merge.Root == null ? "" : merge.Root.ToLowerInvariant();
            return "join:" + lone + "|" + root;
        }

        public static string MultiKey(RootFamily family)
        {
            return "multi:" + (family == null || family.Root == null ? "" : family.Root.ToLowerInvariant());
        }

        public static string RowKey(string blueprintKey) { return "row:" + BlueprintKey(blueprintKey); }

        /// <summary>
        /// Blueprint keys shown as decisions (not a repeated keeper, not a context row).
        /// A step in <see cref="GuidedProgress.SkippedSteps"/> adds nothing. A key that still has a decision row on a skipped step stays unseen, so finishing step 2 does not hide step 3's older copies on the next delta run.
        /// </summary>
        public static List<string> ShownKeys(GuidedFlow flow, GuidedProgress progress = null)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var held = HeldBySkipped(flow, progress);
            if (flow == null || flow.Steps == null) return list;
            foreach (var step in flow.Steps)
            {
                if (step == null || (progress != null && Has(progress.SkippedSteps, step.Number))) continue;
                foreach (var row in DecisionRows(step))
                    if (row != null && !string.IsNullOrEmpty(row.Key) && !held.Contains(row.Key) && seen.Add(row.Key)) list.Add(row.Key);
            }
            return list;
        }

        /// <summary>Decision-row keys on steps the player skipped. Those blueprints were not reviewed.</summary>
        static HashSet<string> HeldBySkipped(GuidedFlow flow, GuidedProgress progress)
        {
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (flow == null || flow.Steps == null || progress == null || progress.SkippedSteps == null) return held;
            foreach (var step in flow.Steps)
            {
                if (step == null || !Has(progress.SkippedSteps, step.Number)) continue;
                foreach (var row in DecisionRows(step))
                    if (row != null && !string.IsNullOrEmpty(row.Key)) held.Add(row.Key);
            }
            return held;
        }

        public static List<GuidedRow> DecisionRows(GuidedStep step)
        {
            var list = new List<GuidedRow>();
            if (step == null || step.Screens == null) return list;
            foreach (var screen in step.Screens)
                if (screen != null && screen.Blocks != null)
                    foreach (var block in screen.Blocks)
                        foreach (var row in Rows(block))
                            if (row != null && !row.Context && !row.Repeated) list.Add(row);
            return list;
        }

        /// <summary>The short note on a group header. A series, a join or a multi-family row keeps its own note. An offer names the family. A new family says so.</summary>
        public static string HeaderNote(GuidedBlock block)
        {
            if (block == null) return "";
            if (!string.IsNullOrWhiteSpace(block.Note)) return block.Note.Trim();
            if (!string.IsNullOrWhiteSpace(block.Existing)) return "offered to join \"" + block.Existing.Trim() + "\"";
            if (block.Kind == "family") return "new family";
            return "";
        }

        /// <summary>The header box matches the rows it covers: every one selected, some, or none.</summary>
        public static TickState HeaderSelect(IList<GuidedRow> rows)
        {
            int n = 0, on = 0;
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    if (row == null) continue;
                    n++;
                    if (row.Selected) on++;
                }
            }
            if (n == 0 || on == 0) return TickState.None;
            return on == n ? TickState.All : TickState.Some;
        }

        /// <summary>
        /// The six steps. <paramref name="progress"/> null is the first pass: everything, nothing left alone.
        /// Round-2 family choices are applied on copies of the entries, so the caller's blueprints stay as they were.
        /// </summary>
        public static GuidedFlow Build(IList<BpEntry> entries, GuidedProgress progress = null, GuidedOptions options = null)
        {
            options = options ?? new GuidedOptions();
            var rules = options.Rules ?? RootRules.Defaults();
            int cap = options.RowsPerScreen > 0 ? options.RowsPerScreen : RowsPerScreen;
            bool full = options.FullPass || (progress != null && progress.FullPass);
            var seen = SeenSet(progress);
            bool onlyNew = false;
            if (!full)
            {
                if (options.OnlyNew.HasValue) onlyNew = options.OnlyNew.Value;
                else if (progress != null && progress.Delta) onlyNew = true;
            }
            if (onlyNew && seen.Count == 0) onlyNew = false;
            var left = full ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : LeftSet(progress);

            var list = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var plan = RootFamilies.Build(list, rules);
            var user = UserFamilies.Build(list);
            var acc = ApplyRound2(list, plan, left, options.Decisions);
            var plan2 = RootFamilies.Build(acc.Copies, rules);

            var families1 = OrderFamilies(plan.Families.Where(f => f != null && f.Suggested && f.Round == 1)).ToList();
            var families2 = OrderRound2(plan.Families.Where(f => f != null && f.Suggested && f.Round == 2)).ToList();
            var raw3 = DupBlocks(plan, families1, acc.Moved, left, ConfirmedRound1(options.Decisions));
            var raw5 = SecondDupBlocks(plan2, acc, left, KeysOf(raw3));
            var blocks2 = Present(FamilyBlocks(families1, plan, list, rules, false), left, seen, onlyNew, options.Name);
            var blocks4 = Present(Round2Blocks(families2, plan, list, rules), left, seen, onlyNew, options.Name);
            var blocks3 = Present(raw3, left, seen, onlyNew, options.Name);
            var blocks5 = Present(raw5, left, seen, onlyNew, options.Name);

            var screens2 = Pack(blocks2, cap);
            var screens3 = Pack(blocks3, cap);
            var screens4 = Pack(blocks4, cap);
            var screens5 = Pack(blocks5, cap);

            var flow = new GuidedFlow { OnlyNew = onlyNew, FullPass = full, Applied = acc.Applied };
            flow.Steps.Add(Step(MeetStep, TitleMeet, StoryMeet(), null));
            flow.Steps.Add(Step(Families1, TitleFamilies1, StoryFamilies1(), screens2));
            flow.Steps.Add(Step(Duplicates1, TitleDuplicates1, StoryDups(), screens3));
            flow.Steps.Add(Step(Families2, TitleFamilies2, StoryFamilies2(), screens4));
            flow.Steps.Add(Step(Duplicates2, TitleDuplicates2, StoryDups(), screens5));
            flow.Steps.Add(Step(WrapStep, TitleWrap, StoryWrap(), null));

            var meet = new GuidedMeet
            {
                LibraryBlueprints = list.Count(e => e.Error == null),
                OnlyNew = onlyNew,
                ExistingFamilies = ExistingCount(user, options.Name),
                Round1Families = blocks2.Count,
                SafeDuplicates = SafeCount(blocks3),
                Ambiguous = blocks4.Count(b => b.Kind == "family"),
                MultiFamily = DecisionCount(blocks4.Where(b => b.Kind == "multi")),
                Joins = blocks4.Count(b => b.Kind == "join"),
            };
            meet.Blueprints = BlueprintCount(list, options.Name, seen, onlyNew);
            meet.Round2Items = meet.Ambiguous + meet.MultiFamily + meet.Joins;
            flow.Step(MeetStep).Meet = meet;

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in user) if (f != null && !string.IsNullOrWhiteSpace(f.Name)) names.Add(f.Name.Trim());
            flow.Step(WrapStep).Wrap = WrapOf(flow, progress, full, names, options.Decisions);
            return flow;
        }

        /// <summary>
        /// Packs blocks in the order given. The next block starts a new screen when it does not fit.
        /// Nothing is moved back to fill a gap. A block bigger than <paramref name="cap"/> takes its own screens.
        /// </summary>
        public static List<GuidedScreen> Pack(IList<GuidedBlock> blocks, int cap)
        {
            if (cap < 1) cap = RowsPerScreen;
            var screens = new List<GuidedScreen>();
            var current = new List<GuidedBlock>();
            int rows = 0;
            foreach (var block in blocks ?? new GuidedBlock[0])
            {
                if (block == null || block.RowCount <= 0) continue;
                if (block.RowCount > cap)
                {
                    FlushPack(screens, current, ref rows);
                    screens.AddRange(SplitLarge(block, cap));
                    continue;
                }
                if (current.Count > 0 && rows + block.RowCount > cap) FlushPack(screens, current, ref rows);
                current.Add(block);
                rows += block.RowCount;
            }
            FlushPack(screens, current, ref rows);
            for (int i = 0; i < screens.Count; i++)
            {
                screens[i].Number = i + 1;
                if (screens[i].RowCount <= 0 && screens[i].Blocks != null)
                {
                    int n = 0;
                    foreach (var b in screens[i].Blocks) n += b.RowCount;
                    screens[i].RowCount = n;
                }
            }
            return screens;
        }

        /// <summary>The read-only text <c>bpo family plan --guided</c> prints.</summary>
        public static string Format(GuidedFlow flow)
        {
            var sb = new StringBuilder();
            if (flow == null) return "Guided cleanup (read only). Nothing was written.";
            sb.AppendLine("Guided cleanup (read only). Nothing was written.");
            foreach (var step in flow.Steps ?? new List<GuidedStep>())
            {
                if (step == null) continue;
                sb.AppendLine();
                sb.Append("Step ").Append(step.Number).Append("  ").AppendLine(step.Title);
                sb.Append("  ").AppendLine(step.Story);
                if (step.Meet != null) sb.Append("  ").AppendLine(MeetLine(step.Meet));
                if (step.Number == Duplicates1 || step.Number == Duplicates2) sb.Append("  ").AppendLine(DupLine(step));
                if (step.Screens != null && step.Screens.Count > 0)
                {
                    sb.Append("  ").Append(Plural.N(step.Screens.Count, "screen")).Append(", ").Append(Plural.N(step.Rows, "row")).AppendLine();
                    foreach (var screen in step.Screens)
                    {
                        sb.Append("  ").AppendLine(ScreenLine(screen));
                        if (screen == null || screen.Blocks == null) continue;
                        foreach (var block in screen.Blocks) AppendRows(sb, block);
                    }
                }
                else if (step.Number >= Families1 && step.Number <= Duplicates2)
                    sb.AppendLine("  no screens");
                if (step.Wrap != null) sb.Append("  ").AppendLine(WrapLine(step.Wrap));
            }
            return sb.ToString().TrimEnd();
        }

        static GuidedStep Step(int number, string title, string story, List<GuidedScreen> screens)
        {
            var step = new GuidedStep { Number = number, Title = title, Story = story, Screens = screens ?? new List<GuidedScreen>() };
            foreach (var screen in step.Screens) step.Rows += screen.RowCount;
            foreach (var row in RowsOf(step))
            {
                if (row.SafeKill && !row.Context && !row.Repeated) step.SafeKills++;
                if (row.NeedsCheck && !row.Context && !row.Repeated) step.NeedsCheck++;
            }
            return step;
        }

        static string StoryMeet()
        {
            return "Here is what this library holds. Nothing is deleted unless you say so. A kill goes to the recycle bin for " + HistoryStore.BinDays + " days.";
        }

        static string StoryFamilies1()
        {
            return "These look sure: a shared grid ID, or a strong root name. Select the ones to make into a family.";
        }

        static string StoryDups()
        {
            return "Older copies can go to the recycle bin for " + HistoryStore.BinDays + " days. A numbered series, or an older copy with more blocks, stays out for you to check.";
        }

        static string StoryFamilies2()
        {
            return "These are less sure: a wide or prefix name, a blueprint that also fits another family, or a lone blueprint built from the same hull. The family list puts matching roots first. You can leave any of them alone.";
        }

        static string StoryWrap()
        {
            return "Families created, copies in the " + HistoryStore.BinDays + "-day bin, and what was left alone or skipped. Restore a killed blueprint from the History tab.";
        }

        static string MeetLine(GuidedMeet meet)
        {
            var blueprints = meet.OnlyNew
                ? Plural.N(meet.Blueprints, "new blueprint") + " (of " + meet.LibraryBlueprints + ")"
                : Plural.N(meet.Blueprints, "blueprint");
            return blueprints + ", " + Plural.N(meet.ExistingFamilies, "existing family", "existing families")
                + ", " + Plural.N(meet.Round1Families, "round-1 family", "round-1 families")
                + ", " + Plural.N(meet.SafeDuplicates, "safe possible duplicate")
                + ", " + Plural.N(meet.Round2Items, "round-2 item")
                + " (" + meet.Ambiguous + " ambiguous, " + meet.MultiFamily + " multi-family, " + Plural.N(meet.Joins, "join") + ")";
        }

        static string DupLine(GuidedStep step)
        {
            var text = Plural.N(step.SafeKills, "safe copy", "safe copies") + " for the " + HistoryStore.BinDays + "-day bin";
            if (step.NeedsCheck > 0)
            {
                var note = RootDupGroups.SkipNote(CheckRows(step));
                if (!string.IsNullOrEmpty(note)) text += ", " + note.TrimEnd('.');
            }
            return text;
        }

        static void AppendRows(StringBuilder sb, GuidedBlock block)
        {
            foreach (var row in Rows(block))
            {
                if (row == null) continue;
                sb.Append("    ");
                if (row.SafeKill) sb.Append("[safe] ");
                else if (row.NeedsCheck) sb.Append("[check] ");
                else if (row.Selected) sb.Append("[x] ");
                else sb.Append("[ ] ");
                sb.Append(string.IsNullOrEmpty(row.RelPath) ? row.Name : row.RelPath);
                if (row.Repeated) sb.Append("   (again)");
                else if (row.Context) sb.Append("   (keeper)");
                if (!string.IsNullOrEmpty(row.Status)) sb.Append("   ").Append(row.Status);
                if (!string.IsNullOrEmpty(row.Reason)) sb.Append("   ").Append(row.Reason);
                if (!string.IsNullOrEmpty(row.Flag)) sb.Append("   ! ").Append(row.Flag);
                if (row.Folded && !string.IsNullOrEmpty(row.FoldUnder)) sb.Append("   folded under ").Append(row.FoldUnder);
                sb.AppendLine();
            }
        }

        static string ScreenLine(GuidedScreen screen)
        {
            var sb = new StringBuilder();
            sb.Append("screen ").Append(screen.Number).Append(" (").Append(screen.RowCount).Append(screen.RowCount == 1 ? " row" : " rows");
            if (screen.OwnFamily) sb.Append(", its own screen");
            sb.Append("): ");
            bool any = false;
            foreach (var block in screen.Blocks ?? new List<GuidedBlock>())
            {
                if (any) sb.Append(", ");
                any = true;
                if (block.Kind == "join") sb.Append("Join? ").Append(block.Name).Append(" -> ").Append(block.Existing);
                else if (block.Kind == "multi") sb.Append("multi ").Append(block.Name);
                else sb.Append(block.Name);
                sb.Append(" ").Append(block.RowCount);
            }
            return sb.ToString();
        }

        static string WrapLine(GuidedWrap wrap)
        {
            return Plural.N(wrap.FamiliesCreated, "family", "families") + " created, "
                + Plural.N(wrap.CopiesBinned, "copy", "copies") + " binned, "
                + wrap.LeftAlone + " left alone, "
                + wrap.Skipped + " skipped.";
        }

        static GuidedWrap WrapOf(GuidedFlow flow, GuidedProgress progress, bool full, HashSet<string> existingNames, GuidedDecisions decisions)
        {
            var wrap = new GuidedWrap();
            wrap.LeftAlone = full || progress == null || progress.LeftAlone == null ? 0 : progress.LeftAlone.Count;
            wrap.StepsSkipped = progress == null || progress.SkippedSteps == null ? 0 : progress.SkippedSteps.Count(s => s >= 1 && s <= StepCount);
            var binned = decisions == null ? null : decisions.Binned;
            var binnedSet = binned == null ? null : new HashSet<string>(binned.Where(k => !string.IsNullOrWhiteSpace(k)).Select(BlueprintKey), StringComparer.OrdinalIgnoreCase);
            foreach (var step in flow.Steps)
            {
                if (step == null) continue;
                bool skipped = progress != null && Has(progress.SkippedSteps, step.Number);
                if (step.Number == Families1 || step.Number == Families2)
                {
                    foreach (var block in Blocks(step))
                    {
                        int decisionsOn = DecisionCount(block);
                        if (skipped) { wrap.Skipped += decisionsOn; continue; }
                        if (block.Kind == "join")
                        {
                            if (Applied(flow, block)) wrap.Joined++;
                            continue;
                        }
                        if (block.Kind != "family") continue;
                        if (!string.IsNullOrEmpty(block.Existing))
                        {
                            if (Applied(flow, block)) wrap.Joined++;
                            continue;
                        }
                        bool round2 = step.Number == Families2;
                        if (SelectedCount(block) > 0 && (!round2 || Applied(flow, block)) && (string.IsNullOrEmpty(block.Name) || !existingNames.Contains(block.Name)))
                            wrap.FamiliesCreated++;
                    }
                }
                else if (step.Number == Duplicates1 || step.Number == Duplicates2)
                {
                    foreach (var row in DecisionRows(step))
                    {
                        if (skipped) { wrap.Skipped++; continue; }
                        if (row.NeedsCheck || !row.SafeKill) { wrap.Skipped++; continue; }
                        if (binnedSet != null && !binnedSet.Contains(row.Key)) { wrap.Skipped++; continue; }
                        wrap.CopiesBinned++;
                    }
                }
            }
            return wrap;
        }

        class Acceptance
        {
            public List<BpEntry> Copies = new List<BpEntry>();
            public HashSet<string> AcceptedFamilyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Applied = new List<string>();
        }

        static bool Applied(GuidedFlow flow, GuidedBlock block)
        {
            if (flow == null || flow.Applied == null || block == null) return false;
            foreach (var row in Rows(block))
            {
                if (row == null || row.Context || string.IsNullOrEmpty(row.Key)) continue;
                var prefix = row.Key + " ->";
                foreach (var line in flow.Applied)
                    if (line != null && line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static Acceptance ApplyRound2(List<BpEntry> entries, RootPlan plan, HashSet<string> left, GuidedDecisions decisions)
        {
            var acc = new Acceptance();
            var index = new Dictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                var copy = e.Clone();
                acc.Copies.Add(copy);
                var key = BlueprintKey(copy);
                if (key.Length > 0 && !index.ContainsKey(key)) index[key] = copy;
            }
            if (plan == null) return acc;
            foreach (var fam in plan.Families ?? new List<RootFamily>())
            {
                if (fam == null || !fam.Suggested || fam.Round != 2) continue;
                var key = FamilyKey(fam);
                if (left.Contains(key)) continue;
                if (decisions != null && decisions.AcceptedFamilies != null && !ListHas(decisions.AcceptedFamilies, key)) continue;
                acc.AcceptedFamilyKeys.Add(key);
                var target = string.IsNullOrWhiteSpace(fam.Existing) ? fam.Name : fam.Existing;
                foreach (var row in fam.Rows ?? new List<RootRow>())
                {
                    if (row == null || row.Secondary || row.E == null || !row.Selected) continue;
                    Assign(index, acc, BlueprintKey(row.E), target, false);
                }
            }
            if (decisions != null && decisions.AcceptedJoins != null && plan.Merges != null)
            {
                foreach (var merge in plan.Merges)
                {
                    if (merge == null || merge.Lone == null) continue;
                    var key = JoinKey(merge);
                    if (left.Contains(key)) continue;
                    if (!ListHas(decisions.AcceptedJoins, key)) continue;
                    Assign(index, acc, BlueprintKey(merge.Lone), merge.Family, false);
                }
            }
            if (decisions != null && decisions.Moves != null)
            {
                foreach (var move in decisions.Moves)
                {
                    if (move == null || string.IsNullOrWhiteSpace(move.Family)) continue;
                    var key = BlueprintKey(move.Key);
                    acc.Moved.Add(key);
                    Assign(index, acc, key, move.Family.Trim(), true);
                }
            }
            return acc;
        }

        static void Assign(Dictionary<string, BpEntry> index, Acceptance acc, string key, string family, bool force)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrWhiteSpace(family)) return;
            BpEntry copy;
            if (!index.TryGetValue(key, out copy) || copy == null) return;
            if (!force && !string.IsNullOrWhiteSpace(copy.UserFamily)) return;
            copy.UserFamily = family.Trim();
            acc.Touched.Add(key);
            acc.Applied.Add(key + " -> " + copy.UserFamily);
        }

        static List<GuidedBlock> FamilyBlocks(List<RootFamily> families, RootPlan plan, List<BpEntry> entries, RootRules rules, bool round2)
        {
            var blocks = new List<GuidedBlock>();
            int band = families.Count;
            foreach (var fam in families)
            {
                var block = BlockFromFamily(fam, band, round2);
                block.Picker = round2 ? Picker(entries, plan, RowsOf(fam), rules, string.IsNullOrEmpty(fam.Existing) ? null : new[] { fam.Existing }) : new List<string>();
                blocks.Add(block);
                band--;
            }
            return blocks;
        }

        static List<GuidedBlock> Round2Blocks(List<RootFamily> families, RootPlan plan, List<BpEntry> entries, RootRules rules)
        {
            var blocks = FamilyBlocks(families, plan, entries, rules, true);
            var multi = new List<RootFamily>();
            foreach (var fam in plan.Families ?? new List<RootFamily>())
                if (fam != null && fam.AlsoRows != null && fam.AlsoRows.Count > 0) multi.Add(fam);
            multi = multi.OrderByDescending(f => f.AlsoRows.Count).ThenBy(f => f.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();
            int band = multi.Count;
            foreach (var fam in multi)
            {
                var block = new GuidedBlock
                {
                    Key = MultiKey(fam),
                    Kind = "multi",
                    Name = fam.Name,
                    Root = fam.Root,
                    Round = 2,
                    Certainty = band,
                    Note = "multi-family",
                    LeaveAloneOption = true,
                    ShowKeepers = true,
                    Variants = new List<GuidedVariant>(),
                };
                var variant = new GuidedVariant { Name = "", Keepers = new List<GuidedRow>(), Older = new List<GuidedRow>() };
                foreach (var row in fam.AlsoRows)
                {
                    if (row == null || row.E == null) continue;
                    var guided = FromRoot(row, fam.Name);
                    guided.Selected = false;
                    variant.Keepers.Add(guided);
                }
                if (variant.Keepers.Count == 0) continue;
                block.Variants.Add(variant);
                block.Picker = MultiPicker(entries, plan, variant.Keepers.Select(r => r.Entry), rules);
                blocks.Add(block);
                band--;
            }
            if (plan.Merges != null)
            {
                foreach (var merge in plan.Merges)
                {
                    if (merge == null || merge.Lone == null) continue;
                    var block = new GuidedBlock
                    {
                        Key = JoinKey(merge),
                        Kind = "join",
                        Name = merge.Lone.Name,
                        Root = merge.Root,
                        Round = merge.Round,
                        Certainty = 0,
                        Note = merge.Note,
                        Existing = merge.Family,
                        LeaveAloneOption = true,
                        ShowKeepers = true,
                        Variants = new List<GuidedVariant>(),
                    };
                    var row = new GuidedRow
                    {
                        Key = BlueprintKey(merge.Lone),
                        Name = merge.Lone.Name,
                        RelPath = string.IsNullOrEmpty(merge.Lone.RelPath) ? merge.Lone.Name : merge.Lone.RelPath,
                        Family = merge.Family,
                        Status = "join?",
                        Reason = merge.Note,
                        Selected = false,
                        Entry = merge.Lone,
                    };
                    block.Variants.Add(new GuidedVariant { Name = "", Keepers = new List<GuidedRow> { row }, Older = new List<GuidedRow>() });
                    block.Picker = Picker(entries, plan, new[] { merge.Lone }, rules, string.IsNullOrEmpty(merge.Family) ? null : new[] { merge.Family });
                    blocks.Add(block);
                }
            }
            return blocks;
        }

        static GuidedBlock BlockFromFamily(RootFamily fam, int certainty, bool leaveAlone)
        {
            var block = new GuidedBlock
            {
                Key = FamilyKey(fam),
                Kind = "family",
                Name = fam.Name,
                Root = fam.Root,
                Round = fam.Round,
                Certainty = certainty + Band(fam) * 1000,
                Note = fam.Note,
                Existing = fam.Existing,
                LeaveAloneOption = leaveAlone,
                ShowKeepers = true,
                Variants = new List<GuidedVariant>(),
            };
            GuidedVariant current = null;
            string currentName = null;
            foreach (var row in fam.Rows ?? new List<RootRow>())
            {
                if (row == null || row.Secondary || row.E == null) continue;
                var variant = row.Variant ?? "";
                if (current == null || !string.Equals(currentName, variant, StringComparison.Ordinal))
                {
                    current = new GuidedVariant { Name = variant, Keepers = new List<GuidedRow>(), Older = new List<GuidedRow>() };
                    currentName = variant;
                    block.Variants.Add(current);
                }
                var guided = FromRoot(row, fam.Name);
                if (IsKeeper(row.Status)) current.Keepers.Add(guided);
                else current.Older.Add(guided);
            }
            StampFold(block);
            return block;
        }

        static HashSet<string> ConfirmedRound1(GuidedDecisions decisions)
        {
            if (decisions == null || decisions.ConfirmedRound1Families == null) return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in decisions.ConfirmedRound1Families)
                if (!string.IsNullOrWhiteSpace(key)) set.Add(Norm(key));
            return set;
        }

        static List<GuidedBlock> DupBlocks(RootPlan plan, List<RootFamily> families, HashSet<string> moved, HashSet<string> left, HashSet<string> confirmed)
        {
            var blocks = new List<GuidedBlock>();
            if (plan == null) return blocks;
            var famOf = MapRows(plan);
            var groups = RootDupGroups.Build(plan);
            var emitted = new HashSet<RootRow>();
            int certainty = families.Count;
            foreach (var fam in families)
            {
                if (fam == null || left.Contains(FamilyKey(fam)) || (confirmed != null && !confirmed.Contains(FamilyKey(fam)))) { certainty--; continue; }
                foreach (var group in groups)
                {
                    if (group == null) continue;
                    var filtered = FilterGroup(group, famOf, moved, left, null, row =>
                    {
                        if (row == null || emitted.Contains(row)) return false;
                        RootFamily owner;
                        return famOf.TryGetValue(row, out owner) && ReferenceEquals(owner, fam);
                    });
                    if (filtered.Older.Count == 0) continue;
                    foreach (var row in filtered.Older) emitted.Add(row);
                    blocks.Add(DupBlock(filtered, fam, certainty));
                }
                certainty--;
            }
            return blocks;
        }

        static List<GuidedBlock> SecondDupBlocks(RootPlan plan, Acceptance acc, HashSet<string> left, HashSet<string> already)
        {
            var blocks = new List<GuidedBlock>();
            if (plan == null || acc == null) return blocks;
            var famOf = MapRows(plan);
            var groups = RootDupGroups.Build(plan);
            var families = OrderRound2(plan.Families.Where(f => f != null && acc.AcceptedFamilyKeys.Contains(FamilyKey(f)))).ToList();
            var emitted = new HashSet<RootRow>();
            int certainty = families.Count;
            foreach (var fam in families)
            {
                if (left.Contains(FamilyKey(fam))) { certainty--; continue; }
                foreach (var group in groups)
                {
                    if (group == null) continue;
                    var filtered = FilterGroup(group, famOf, null, left, already, row =>
                    {
                        if (row == null || emitted.Contains(row)) return false;
                        RootFamily owner;
                        return famOf.TryGetValue(row, out owner) && ReferenceEquals(owner, fam);
                    });
                    if (filtered.Older.Count == 0) continue;
                    foreach (var row in filtered.Older) emitted.Add(row);
                    blocks.Add(DupBlock(filtered, fam, certainty));
                }
                certainty--;
            }
            foreach (var group in groups)
            {
                if (group == null) continue;
                var filtered = FilterGroup(group, famOf, null, left, already, row => row != null && !emitted.Contains(row) && row.E != null && acc.Touched.Contains(BlueprintKey(row.E)));
                if (filtered.Older.Count == 0) continue;
                foreach (var row in filtered.Older) emitted.Add(row);
                RootFamily fam = null;
                foreach (var row in filtered.Older)
                {
                    RootFamily owner;
                    if (famOf.TryGetValue(row, out owner)) { fam = owner; break; }
                }
                blocks.Add(DupBlock(filtered, fam, 0));
            }
            return blocks;
        }

        static RootDupGroup FilterGroup(RootDupGroup group, Dictionary<RootRow, RootFamily> famOf, HashSet<string> moved, HashSet<string> left, HashSet<string> already, Func<RootRow, bool> keep)
        {
            var filtered = new RootDupGroup { Name = group.Name };
            foreach (var row in group.Older ?? new List<RootRow>())
            {
                if (row == null || row.E == null) continue;
                if (keep != null && !keep(row)) continue;
                var key = BlueprintKey(row.E);
                if (already != null && already.Contains(key)) continue;
                if (moved != null && moved.Contains(key)) continue;
                if (left != null && (left.Contains(RowKey(key)) || left.Contains("row:" + key))) continue;
                RootFamily owner;
                if (left != null && famOf != null && famOf.TryGetValue(row, out owner) && left.Contains(FamilyKey(owner))) continue;
                if (row.Status != RootFamilies.PossibleDuplicate) continue;
                filtered.Older.Add(row);
            }
            return filtered;
        }

        static HashSet<string> KeysOf(List<GuidedBlock> blocks)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in blocks ?? new List<GuidedBlock>())
                foreach (var row in Rows(block))
                    if (row != null && !string.IsNullOrEmpty(row.Key)) set.Add(row.Key);
            return set;
        }

        static GuidedBlock DupBlock(RootDupGroup group, RootFamily source, int certainty)
        {
            var block = new GuidedBlock
            {
                Key = "dup:" + (group.Name ?? ""),
                Kind = "duplicates",
                Name = group.Name,
                Root = source == null ? "" : source.Root,
                Round = source == null ? 0 : source.Round,
                Certainty = certainty,
                ShowKeepers = false,
                Variants = new List<GuidedVariant>(),
            };
            var byVariant = new Dictionary<string, GuidedVariant>(StringComparer.Ordinal);
            foreach (var row in group.Older)
            {
                var variantName = row.Variant ?? "";
                GuidedVariant variant;
                if (!byVariant.TryGetValue(variantName, out variant))
                {
                    variant = new GuidedVariant { Name = variantName, Keepers = new List<GuidedRow>(), Older = new List<GuidedRow>() };
                    if (source != null)
                    {
                        foreach (var keeper in source.Rows ?? new List<RootRow>())
                        {
                            if (keeper == null || keeper.Secondary || keeper.E == null) continue;
                            if (!string.Equals(keeper.Variant ?? "", variantName, StringComparison.Ordinal)) continue;
                            if (!IsKeeper(keeper.Status)) continue;
                            var shown = FromRoot(keeper, group.Name);
                            shown.Context = true;
                            shown.Selected = false;
                            shown.SafeKill = false;
                            variant.Keepers.Add(shown);
                        }
                    }
                    byVariant[variantName] = variant;
                    block.Variants.Add(variant);
                }
                var older = FromRoot(row, group.Name);
                older.NeedsCheck = RootDupGroups.NeedsCheck(row);
                older.SafeKill = !older.NeedsCheck;
                older.Selected = older.SafeKill;
                variant.Older.Add(older);
            }
            StampFold(block);
            return block;
        }

        static List<GuidedBlock> Present(List<GuidedBlock> blocks, HashSet<string> left, HashSet<string> seen, bool onlyNew, string name)
        {
            var res = new List<GuidedBlock>();
            foreach (var block in blocks ?? new List<GuidedBlock>())
            {
                if (block == null) continue;
                if (left.Contains(block.Key)) continue;
                if (block.Kind == "duplicates" && !string.IsNullOrEmpty(block.Root) && left.Contains("family:" + block.Root.ToLowerInvariant())) continue;
                var copy = FilterRows(block, left, seen, onlyNew);
                if (copy == null) continue;
                if (!NameHit(copy, name)) continue;
                res.Add(copy);
            }
            return res;
        }

        static GuidedBlock FilterRows(GuidedBlock block, HashSet<string> left, HashSet<string> seen, bool onlyNew)
        {
            var copy = Shell(block, block.ShowKeepers);
            foreach (var variant in block.Variants ?? new List<GuidedVariant>())
            {
                if (variant == null) continue;
                var older = new List<GuidedRow>();
                bool newOlder = false;
                foreach (var row in variant.Older ?? new List<GuidedRow>())
                {
                    if (row == null || RowHidden(left, row)) continue;
                    if (onlyNew && seen.Contains(row.Key)) continue;
                    older.Add(row);
                    if (!seen.Contains(row.Key)) newOlder = true;
                }
                var keepers = new List<GuidedRow>();
                foreach (var row in variant.Keepers ?? new List<GuidedRow>())
                {
                    if (row == null || RowHidden(left, row)) continue;
                    if (onlyNew && seen.Contains(row.Key))
                    {
                        if (!newOlder) continue;
                        var context = CloneRow(row, false);
                        context.Context = true;
                        context.Selected = false;
                        context.SafeKill = false;
                        keepers.Add(context);
                    }
                    else keepers.Add(row);
                }
                if (keepers.Count + older.Count == 0) continue;
                copy.Variants.Add(new GuidedVariant { Name = variant.Name, Keepers = keepers, Older = older });
            }
            if (DecisionCount(copy) == 0) return null;
            return copy;
        }

        static bool RowHidden(HashSet<string> left, GuidedRow row)
        {
            if (row == null || left == null || left.Count == 0) return false;
            if (!string.IsNullOrEmpty(row.Key) && (left.Contains(RowKey(row.Key)) || left.Contains("row:" + row.Key))) return true;
            return false;
        }

        static bool NameHit(GuidedBlock block, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            if (HasText(block.Name, name) || HasText(block.Root, name) || HasText(block.Note, name) || HasText(block.Existing, name) || HasText(block.Key, name)) return true;
            foreach (var row in Rows(block))
                if (row != null && (HasText(row.Name, name) || HasText(row.RelPath, name) || HasText(row.Reason, name))) return true;
            return false;
        }

        static void FlushPack(List<GuidedScreen> screens, List<GuidedBlock> current, ref int rows)
        {
            if (current.Count == 0) return;
            screens.Add(new GuidedScreen
            {
                RowCount = rows,
                OwnFamily = false,
                Blocks = new List<GuidedBlock>(current),
            });
            current.Clear();
            rows = 0;
        }

        static List<GuidedScreen> SplitLarge(GuidedBlock block, int cap)
        {
            var screens = new List<GuidedScreen>();
            GuidedBlock current = null;
            foreach (var variant in block.Variants ?? new List<GuidedVariant>())
            {
                if (variant == null) continue;
                int visible = Visible(block, variant);
                if (visible <= 0) continue;
                if (visible > cap)
                {
                    FlushLarge(screens, ref current);
                    var slices = ChunkVariant(block, variant, cap);
                    for (int i = 0; i < slices.Count; i++)
                    {
                        bool last = i == slices.Count - 1;
                        if (!last || slices[i].RowCount >= cap) screens.Add(Own(slices[i]));
                        else current = slices[i];
                    }
                }
                else
                {
                    bool show = current != null ? current.ShowKeepers : block.ShowKeepers;
                    int add = show ? Count(variant.Keepers) + Count(variant.Older) : Count(variant.Older);
                    if (add <= 0) add = visible;
                    if (current != null && current.RowCount + add > cap) FlushLarge(screens, ref current);
                    if (current == null) current = Shell(block, block.ShowKeepers);
                    current.Variants.Add(CopyVariant(variant, current.ShowKeepers));
                }
            }
            FlushLarge(screens, ref current);
            return screens;
        }

        static void FlushLarge(List<GuidedScreen> screens, ref GuidedBlock current)
        {
            if (current == null || current.RowCount <= 0) { current = null; return; }
            screens.Add(Own(current));
            current = null;
        }

        static List<GuidedBlock> ChunkVariant(GuidedBlock block, GuidedVariant variant, int cap)
        {
            var slices = new List<GuidedBlock>();
            var keepers = variant.Keepers ?? new List<GuidedRow>();
            var older = variant.Older ?? new List<GuidedRow>();
            bool header = keepers.Count > 0 && keepers.Count < cap;
            if (keepers.Count >= cap)
            {
                var only = Shell(block, true);
                only.Variants.Add(new GuidedVariant { Name = variant.Name, Keepers = CloneRows(keepers, false), Older = new List<GuidedRow>() });
                slices.Add(only);
                header = false;
            }
            int room = header ? cap - keepers.Count : cap;
            if (room < 1) room = cap;
            if (older.Count == 0) return slices;
            for (int i = 0; i < older.Count; i += room)
            {
                int n = Math.Min(room, older.Count - i);
                var sliceOlder = new List<GuidedRow>();
                for (int j = 0; j < n; j++) sliceOlder.Add(CloneRow(older[i + j], false));
                var slice = Shell(block, true);
                var copy = new GuidedVariant { Name = variant.Name, Keepers = header ? CloneRows(keepers, i > 0) : new List<GuidedRow>(), Older = sliceOlder };
                slice.Variants.Add(copy);
                slices.Add(slice);
            }
            return slices;
        }

        static GuidedScreen Own(GuidedBlock block)
        {
            StampFold(block);
            return new GuidedScreen
            {
                RowCount = block.RowCount,
                OwnFamily = true,
                FamilyName = block.Name,
                Blocks = new List<GuidedBlock> { block },
            };
        }

        static GuidedBlock Shell(GuidedBlock block, bool showKeepers)
        {
            return new GuidedBlock
            {
                Key = block.Key,
                Kind = block.Kind,
                Name = block.Name,
                Root = block.Root,
                Round = block.Round,
                Certainty = block.Certainty,
                Note = block.Note,
                Existing = block.Existing,
                LeaveAloneOption = block.LeaveAloneOption,
                ShowKeepers = showKeepers,
                Picker = block.Picker ?? new List<string>(),
                Variants = new List<GuidedVariant>(),
            };
        }

        static GuidedVariant CopyVariant(GuidedVariant variant, bool showKeepers)
        {
            var copy = new GuidedVariant { Name = variant.Name, Keepers = new List<GuidedRow>(), Older = new List<GuidedRow>() };
            if (showKeepers) copy.Keepers = CloneRows(variant.Keepers, false);
            if (variant.Older != null) foreach (var row in variant.Older) copy.Older.Add(CloneRow(row, false));
            return copy;
        }

        static List<GuidedRow> CloneRows(IList<GuidedRow> rows, bool repeated)
        {
            var list = new List<GuidedRow>();
            if (rows == null) return list;
            foreach (var row in rows) if (row != null) list.Add(CloneRow(row, repeated));
            return list;
        }

        static GuidedRow CloneRow(GuidedRow row, bool repeated)
        {
            return new GuidedRow
            {
                Key = row.Key,
                Name = row.Name,
                RelPath = row.RelPath,
                Family = row.Family,
                Variant = row.Variant,
                Status = row.Status,
                Reason = row.Reason,
                Flag = row.Flag,
                Selected = repeated ? false : row.Selected,
                Folded = row.Folded,
                Context = row.Context || repeated,
                Repeated = row.Repeated || repeated,
                SafeKill = repeated ? false : row.SafeKill,
                NeedsCheck = repeated ? false : row.NeedsCheck,
                FoldUnder = row.FoldUnder,
                Entry = row.Entry,
            };
        }

        static void StampFold(GuidedBlock block)
        {
            foreach (var variant in block.Variants ?? new List<GuidedVariant>())
            {
                var names = new List<string>();
                foreach (var keeper in variant.Keepers ?? new List<GuidedRow>())
                    if (keeper != null && !string.IsNullOrEmpty(keeper.Name) && !names.Contains(keeper.Name)) names.Add(keeper.Name);
                var under = string.Join(" / ", names.ToArray());
                foreach (var older in variant.Older ?? new List<GuidedRow>())
                {
                    if (older == null) continue;
                    older.Folded = true;
                    older.FoldUnder = under;
                }
            }
        }

        static GuidedRow FromRoot(RootRow row, string family)
        {
            var entry = row.E;
            return new GuidedRow
            {
                Key = BlueprintKey(entry),
                Name = entry == null ? "" : entry.Name,
                RelPath = entry == null ? "" : (string.IsNullOrEmpty(entry.RelPath) ? entry.Name : entry.RelPath),
                Family = family,
                Variant = row.Variant ?? "",
                Status = row.Status,
                Reason = row.Reason,
                Flag = row.Flag,
                Selected = row.Selected,
                Entry = entry,
            };
        }

        static List<string> Picker(List<BpEntry> entries, RootPlan plan, IEnumerable<BpEntry> rows, RootRules rules, IList<string> pinFirst)
        {
            var names = FamilyNames(entries, plan);
            var ordered = RootFamilies.PickerOrder(rows, names, rules);
            if (pinFirst != null)
            {
                for (int i = pinFirst.Count - 1; i >= 0; i--)
                {
                    var pin = pinFirst[i];
                    if (string.IsNullOrWhiteSpace(pin)) continue;
                    pin = pin.Trim();
                    ordered.RemoveAll(n => string.Equals(n, pin, StringComparison.OrdinalIgnoreCase));
                    ordered.Insert(0, pin);
                }
            }
            return ordered;
        }

        /// <summary>Matching roots first, where a root is any word of the blueprint, so both families of a multi-family row come first.</summary>
        static List<string> MultiPicker(List<BpEntry> entries, RootPlan plan, IEnumerable<BpEntry> rows, RootRules rules)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in rows ?? new BpEntry[0])
            {
                if (entry == null) continue;
                var parsed = RootRules.Parse(entry.Name, rules);
                if (parsed.Tokens == null) continue;
                foreach (var token in parsed.Tokens) if (!string.IsNullOrEmpty(token)) tokens.Add(token);
            }
            var match = new List<string>();
            var rest = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in FamilyNames(entries, plan))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var name = raw.Trim();
                if (!seen.Add(name)) continue;
                var parsed = RootRules.Parse(name, rules);
                if (!parsed.Skip && !string.IsNullOrEmpty(parsed.Root) && tokens.Contains(parsed.Root)) match.Add(name);
                else rest.Add(name);
            }
            match.Sort((a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            rest.Sort((a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            match.AddRange(rest);
            return match;
        }

        static List<string> FamilyNames(List<BpEntry> entries, RootPlan plan)
        {
            var names = new List<string>();
            foreach (var fam in UserFamilies.Build(entries)) if (fam != null && !string.IsNullOrWhiteSpace(fam.Name)) names.Add(fam.Name);
            if (plan != null && plan.Families != null)
                foreach (var fam in plan.Families)
                    if (fam != null && fam.Suggested && !string.IsNullOrWhiteSpace(fam.Name)) names.Add(fam.Name);
            return names;
        }

        static IEnumerable<RootFamily> OrderFamilies(IEnumerable<RootFamily> families)
        {
            return (families ?? new RootFamily[0]).OrderByDescending(Band).ThenByDescending(f => f.Count).ThenBy(f => f.Name ?? "", StringComparer.OrdinalIgnoreCase);
        }

        static IEnumerable<RootFamily> OrderRound2(IEnumerable<RootFamily> families)
        {
            return (families ?? new RootFamily[0]).OrderByDescending(Round2Band).ThenByDescending(f => f.Count).ThenBy(f => f.Name ?? "", StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>A shared core id is the surest round-1 family, then a shared hull, then the rest. Member count breaks the tie.</summary>
        static int Band(RootFamily family)
        {
            bool share = false, hull = false;
            foreach (var row in family.Rows ?? new List<RootRow>())
            {
                if (row == null || string.IsNullOrEmpty(row.IdNote)) continue;
                if (row.IdNote.IndexOf("shares a grid ID", StringComparison.Ordinal) >= 0) share = true;
                else if (row.IdNote.IndexOf("built from the same hull", StringComparison.Ordinal) >= 0) hull = true;
            }
            if (share) return 2;
            if (hull) return 1;
            return 0;
        }

        /// <summary>An offer to a family the player already made, then a wide or prefix family.</summary>
        static int Round2Band(RootFamily family)
        {
            if (!string.IsNullOrEmpty(family.Existing)) return 3;
            if (family.Wide) return 2;
            return 1;
        }

        static Dictionary<RootRow, RootFamily> MapRows(RootPlan plan)
        {
            var map = new Dictionary<RootRow, RootFamily>();
            if (plan == null || plan.Families == null) return map;
            foreach (var fam in plan.Families)
                if (fam != null && fam.Rows != null)
                    foreach (var row in fam.Rows)
                        if (row != null && !map.ContainsKey(row)) map[row] = fam;
            return map;
        }

        static int BlueprintCount(List<BpEntry> entries, string name, HashSet<string> seen, bool onlyNew)
        {
            int n = 0;
            foreach (var entry in entries)
            {
                if (entry == null || entry.Error != null) continue;
                if (!string.IsNullOrWhiteSpace(name) && !HasText(entry.Name, name) && !HasText(entry.RelPath, name)) continue;
                if (onlyNew && seen.Contains(BlueprintKey(entry))) continue;
                n++;
            }
            return n;
        }

        static int ExistingCount(IList<UserFamily> families, string name)
        {
            int n = 0;
            foreach (var fam in families ?? new UserFamily[0])
            {
                if (fam == null) continue;
                if (string.IsNullOrWhiteSpace(name) || HasText(fam.Name, name) || (fam.Members != null && fam.Members.Any(m => m != null && (HasText(m.Name, name) || HasText(m.RelPath, name)))))
                    n++;
            }
            return n;
        }

        static int SafeCount(List<GuidedBlock> blocks)
        {
            int n = 0;
            foreach (var block in blocks) foreach (var row in Rows(block)) if (row != null && row.SafeKill && !row.Context && !row.Repeated) n++;
            return n;
        }

        static int DecisionCount(IEnumerable<GuidedBlock> blocks)
        {
            int n = 0;
            if (blocks == null) return 0;
            foreach (var block in blocks) n += DecisionCount(block);
            return n;
        }

        static int DecisionCount(GuidedBlock block)
        {
            int n = 0;
            foreach (var row in Rows(block)) if (row != null && !row.Context && !row.Repeated) n++;
            return n;
        }

        static int SelectedCount(GuidedBlock block)
        {
            int n = 0;
            foreach (var row in Rows(block)) if (row != null && row.Selected && !row.Context && !row.Repeated) n++;
            return n;
        }

        static int Visible(GuidedBlock block, GuidedVariant variant)
        {
            if (variant == null) return 0;
            int older = Count(variant.Older);
            int keepers = block != null && block.ShowKeepers ? Count(variant.Keepers) : 0;
            return keepers + older;
        }

        static int Count(IList<GuidedRow> rows) { return rows == null ? 0 : rows.Count; }

        static IEnumerable<GuidedBlock> Blocks(GuidedStep step)
        {
            if (step == null || step.Screens == null) yield break;
            foreach (var screen in step.Screens)
                if (screen != null && screen.Blocks != null)
                    foreach (var block in screen.Blocks) yield return block;
        }

        static IEnumerable<GuidedRow> RowsOf(GuidedStep step)
        {
            foreach (var block in Blocks(step)) foreach (var row in Rows(block)) yield return row;
        }

        static IEnumerable<BpEntry> RowsOf(RootFamily family)
        {
            if (family == null || family.Rows == null) yield break;
            foreach (var row in family.Rows) if (row != null && row.E != null) yield return row.E;
        }

        static IEnumerable<GuidedRow> Rows(GuidedBlock block)
        {
            if (block == null || block.Variants == null) yield break;
            foreach (var variant in block.Variants)
            {
                if (variant == null) continue;
                if (variant.Keepers != null) foreach (var row in variant.Keepers) yield return row;
                if (variant.Older != null) foreach (var row in variant.Older) yield return row;
            }
        }

        static List<RootRow> CheckRows(GuidedStep step)
        {
            var list = new List<RootRow>();
            foreach (var row in RowsOf(step))
                if (row != null && row.NeedsCheck && !row.Context && !row.Repeated)
                    list.Add(new RootRow { Reason = row.Reason, Flag = row.Flag, Status = row.Status, E = row.Entry });
            return list;
        }

        static bool IsKeeper(string status)
        {
            return status == RootFamilies.KeeperNewest || status == RootFamilies.KeeperComplete || status == RootFamilies.Offered;
        }

        static HashSet<string> SeenSet(GuidedProgress progress)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (progress == null || progress.SeenKeys == null) return set;
            foreach (var key in progress.SeenKeys) if (!string.IsNullOrWhiteSpace(key)) set.Add(BlueprintKey(key));
            return set;
        }

        static HashSet<string> LeftSet(GuidedProgress progress)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (progress == null || progress.LeftAlone == null) return set;
            foreach (var key in progress.LeftAlone) if (!string.IsNullOrWhiteSpace(key)) set.Add(Norm(key));
            return set;
        }

        static string Norm(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return "";
            return key.Trim().Replace('\\', '/').ToLowerInvariant();
        }

        static bool HasText(string text, string q)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool Has(List<int> list, int step) { return list != null && list.Contains(step); }

        static bool ListHas(List<string> list, string key)
        {
            if (list == null || string.IsNullOrEmpty(key)) return false;
            return list.Any(x => string.Equals(Norm(x), Norm(key), StringComparison.OrdinalIgnoreCase));
        }

        static void Add(List<int> list, int step) { if (!list.Contains(step)) list.Add(step); }

        static void Remove(List<int> list, int step) { list.RemoveAll(s => s == step); }

        static int NextAfter(GuidedProgress progress, int from)
        {
            for (int s = from + 1; s <= StepCount; s++)
                if (!Has(progress.CompletedSteps, s) && !Has(progress.SkippedSteps, s)) return s;
            for (int s = 1; s <= StepCount; s++)
                if (!Has(progress.CompletedSteps, s) && !Has(progress.SkippedSteps, s)) return s;
            return StepCount;
        }
    }
}
