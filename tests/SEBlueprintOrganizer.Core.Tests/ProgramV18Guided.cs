using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        static List<BpEntry> Story18()
        {
            var wing = Bp18("Wing ship", 8);
            wing.UserFamily = "SHS Oddball";
            var pike = Bp18("Pike", 5); pike.CoreGridIds = "77";
            var pike2 = Bp18("Pike_2", 4); pike2.CoreGridIds = "77";
            var skiff = Bp18("Exploration Skiff", 6); skiff.CoreGridIds = "77";
            return new List<BpEntry>
            {
                Bp18("GAU", 4), Bp18("GAU_2", 3), Bp18("GAU Turret", 2), Bp18("GAU Turret_2", 1),
                pike, pike2, skiff,
                Bp18("Missile 1", 1), Bp18("Missile 2", 2), Bp18("Missile 3", 3),
                Bp18("Oddball", 7), wing,
                Bp18("Beluga", 10), Bp18("Beluga_2", 11), Bp18("Beluga_3", 12), Bp18("Carminho Beluga", 13),
                Bp18("Calypso", 20, 1, 400), Bp18("Calypso_1", 19, 1, 400), Bp18("Calypso_2", 18, 1, 900),
            };
        }

        static string SafeNames(GuidedStep step)
        {
            return string.Join(", ", GuidedCleanup.DecisionRows(step).Where(r => r.SafeKill).Select(r => r.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        static string CheckNames(GuidedStep step)
        {
            return string.Join(", ", GuidedCleanup.DecisionRows(step).Where(r => r.NeedsCheck).Select(r => r.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        static List<GuidedRow> DecisionOf(GuidedBlock block)
        {
            var list = new List<GuidedRow>();
            if (block == null || block.Variants == null) return list;
            foreach (var variant in block.Variants)
            {
                if (variant == null) continue;
                if (variant.Keepers != null) foreach (var row in variant.Keepers) if (row != null && !row.Context && !row.Repeated) list.Add(row);
                if (variant.Older != null) foreach (var row in variant.Older) if (row != null && !row.Context && !row.Repeated) list.Add(row);
            }
            return list;
        }

        static string BlockNames(GuidedStep step)
        {
            if (step == null || step.Screens == null) return "";
            return string.Join(", ", step.Screens.SelectMany(s => s.Blocks).Select(b => b.Name).ToArray());
        }

        /// <summary>v18 R: the six steps, safe kills, round-2 duplicates after the family choices, leave it alone, and the roots-first picker.</summary>
        static void GuidedStoryTests()
        {
            Eq("v18 a guided screen holds about 25 rows", 25, GuidedCleanup.RowsPerScreen);
            Eq("v18 the guided cleanup has 6 steps", 6, GuidedCleanup.StepCount);

            var entries = Story18();
            string oddballFamily = entries.First(e => e.Name == "Oddball").UserFamily;
            var flow = GuidedCleanup.Build(entries);
            Eq("v18 building the steps does not put the lone blueprint in a family", null, oddballFamily);
            Eq("v18 building the steps does not write a user family onto a copy", null, entries.First(e => e.Name == "GAU Turret").UserFamily);

            Eq("v18 step 1 counts the library", "19 blueprints, 1 existing family, 5 round-1 families, 5 safe possible duplicates, 4 round-2 items (2 ambiguous, 1 multi-family, 1 join)", GuidedCleanup.Format(flow).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).First(l => l.Contains("blueprints")).Trim());
            var meet = flow.Step(1).Meet;
            Eq("v18 step 1 is the whole library on a first run", true, meet != null && !meet.OnlyNew && meet.LibraryBlueprints == 19 && meet.Blueprints == 19);

            var step2 = flow.Step(2);
            Eq("v18 round 1 puts a shared grid id ahead of a larger family", "Pike", step2.Screens[0].Blocks[0].Name);
            Eq("v18 round 1 families stay in certainty order", "Pike, Beluga, Calypso, Missile, GAU", BlockNames(step2));
            Eq("v18 a round-1 family does not offer leave it alone", false, step2.Screens[0].Blocks[0].LeaveAloneOption);
            Eq("v18 round 1 fits this library on one screen", 1, step2.Screens.Count);

            var step3 = flow.Step(3);
            Eq("v18 round 1 bins the safe older copies", "Beluga, Beluga_2, Calypso_1, GAU_2, Pike_2", SafeNames(step3));
            Eq("v18 a numbered series and a more-blocks copy stay out of the bin", "Calypso_2, Missile 1, Missile 2", CheckNames(step3));
            Eq("v18 the safe copies are selected and the checks are not", true, GuidedCleanup.DecisionRows(step3).Where(r => r.SafeKill).All(r => r.Selected) && GuidedCleanup.DecisionRows(step3).Where(r => r.NeedsCheck).All(r => !r.Selected));
            Eq("v18 round 1 does not bin the round-2 turret copy", false, SafeNames(step3).Contains("GAU Turret"));

            var step4 = flow.Step(4);
            Eq("v18 round 2 offers the surest ambiguous family first", "Oddball, GAU Turret, Beluga, Exploration Skiff", BlockNames(step4));
            var offer = step4.Screens.SelectMany(s => s.Blocks).First(b => b.Name == "Oddball");
            var wide = step4.Screens.SelectMany(s => s.Blocks).First(b => b.Name == "GAU Turret");
            var multi = step4.Screens.SelectMany(s => s.Blocks).First(b => b.Kind == "multi");
            var join = step4.Screens.SelectMany(s => s.Blocks).First(b => b.Kind == "join");
            Eq("v18 an offer, a wide family, a multi-family row and a join can all be left alone", true, offer.LeaveAloneOption && wide.LeaveAloneOption && multi.LeaveAloneOption && join.LeaveAloneOption);
            Eq("v18 the offer pins the family the blueprint would join", "SHS Oddball", offer.Picker[0]);
            Eq("v18 the offer header names the family it would join", "offered to join \"SHS Oddball\"", GuidedCleanup.HeaderNote(offer));
            Eq("v18 the offer header is selected when its row is", TickState.All, GuidedCleanup.HeaderSelect(DecisionOf(offer)));
            Eq("v18 a wide family header says it is a new family", "new family", GuidedCleanup.HeaderNote(wide));
            Eq("v18 the wide family header is mixed when only the keeper is selected", TickState.Some, GuidedCleanup.HeaderSelect(DecisionOf(wide)));
            Eq("v18 the join header keeps the hull note", "built from the same hull as Pike, Pike_2", GuidedCleanup.HeaderNote(join));
            Eq("v18 the join header is clear while the row is unselected", TickState.None, GuidedCleanup.HeaderSelect(DecisionOf(join)));
            Eq("v18 a header box is clear when no row is passed", TickState.None, GuidedCleanup.HeaderSelect(null));
            Eq("v18 the multi-family picker lists the matching root first", "Beluga", multi.Picker[0]);
            Eq("v18 the multi-family row names Carminho Beluga", "Carminho Beluga", multi.Variants[0].Keepers[0].Name);
            Eq("v18 the join pins the hull family and starts unselected", true, join.Existing == "Pike" && join.Picker[0] == "Pike" && !join.Variants[0].Keepers[0].Selected && join.Variants[0].Keepers[0].Status == "join?");
            Eq("v18 the join reason is the shared hull", "built from the same hull as Pike, Pike_2", join.Note);

            var step5 = flow.Step(5);
            Eq("v18 round 2 bins the turret copy after the family is accepted", "GAU Turret_2", SafeNames(step5));
            Eq("v18 round 2 does not bin the round-1 copies again", false, SafeNames(step5).Contains("Pike_2") || SafeNames(step5).Contains("GAU_2"));
            Eq("v18 a hull join is not applied until the player accepts it", false, flow.Applied.Any(a => a.StartsWith("ships/exploration skiff", StringComparison.OrdinalIgnoreCase)));
            Eq("v18 accepting the turret family is applied on a copy", true, flow.Applied.Any(a => a.IndexOf("ships/gau turret -> GAU Turret", StringComparison.OrdinalIgnoreCase) >= 0));

            var wrap = flow.Step(6).Wrap;
            Eq("v18 the wrap-up counts families, the bin, and the checks", "5 families created, 6 copies binned, 0 left alone, 3 skipped.", wrap.FamiliesCreated + " families created, " + wrap.CopiesBinned + " copies binned, " + wrap.LeftAlone + " left alone, " + wrap.Skipped + " skipped.");
            Eq("v18 the offer joins a family instead of creating one", 1, wrap.Joined);
            Eq("v18 the story says select, and a kill waits for the player", true, flow.Step(2).Story.Contains("Select") && flow.Step(1).Story.Contains("Nothing is deleted unless you say so") && flow.Step(3).Story.Contains("30 days"));

            var progress = new GuidedProgress();
            GuidedCleanup.LeaveAlone(progress, "family:gau turret");
            var held = GuidedCleanup.Build(entries, progress);
            Eq("v18 leave it alone takes the turret family out of round 2", "Oddball, Beluga, Exploration Skiff", BlockNames(held.Step(4)));
            Eq("v18 leave it alone takes that family's copies out of the bin", "", SafeNames(held.Step(5)));
            Eq("v18 leave it alone is counted once on the wrap-up", 1, held.Step(6).Wrap.LeftAlone);
            Eq("v18 a second leave it alone does not add the key again", 1, progress.LeftAlone.Count);

            var none = GuidedCleanup.Build(entries, null, new GuidedOptions { Decisions = new GuidedDecisions { AcceptedFamilies = new List<string>() } });
            Eq("v18 accepting no round-2 family leaves round 2 with nothing to bin", "", SafeNames(none.Step(5)));
            Eq("v18 a round-2 family that was not accepted is not created", 4, none.Step(6).Wrap.FamiliesCreated);

            var pair = new[] { Bp18("Pike", 2), Bp18("Pike_2", 1), Bp18("Mantis", 2), Bp18("Mantis_2", 1) };
            Eq("v18 both round-1 families bin an older copy when none were unselected", "Mantis_2, Pike_2", SafeNames(GuidedCleanup.Build(pair).Step(3)));
            var unselected = GuidedCleanup.Build(pair, null, new GuidedOptions { Decisions = new GuidedDecisions { ConfirmedRound1Families = new List<string> { "family:mantis" } } });
            Eq("v18 unselecting a round-1 family keeps its older copies out of step 3", "Mantis_2", SafeNames(unselected.Step(3)));

            var moved = GuidedCleanup.Build(entries, null, new GuidedOptions
            {
                Decisions = new GuidedDecisions { Moves = new List<GuidedMove> { new GuidedMove { Key = "ships/beluga", Family = "Archive" } } },
            });
            Eq("v18 a moved copy leaves the round-1 bin", false, SafeNames(moved.Step(3)).Contains("Beluga,") || SafeNames(moved.Step(3)).StartsWith("Beluga,") || SafeNames(moved.Step(3)) == "Beluga");
            Eq("v18 a moved copy is binned with the family the player picked", true, moved.Step(5).Screens.SelectMany(s => s.Blocks).Any(b => b.Name == "Archive" && b.Variants.Any(v => v.Older.Any(r => r.Name == "Beluga" && r.SafeKill))));
        }

        static GuidedBlock RowsBlock(string name, int rows)
        {
            var block = new GuidedBlock
            {
                Name = name,
                Key = "family:" + name.ToLowerInvariant(),
                Kind = "family",
                ShowKeepers = true,
                Variants = new List<GuidedVariant>(),
            };
            var variant = new GuidedVariant { Name = "", Keepers = new List<GuidedRow>(), Older = new List<GuidedRow>() };
            for (int i = 0; i < rows; i++)
            {
                var row = new GuidedRow { Name = name + " " + (i + 1), Key = (name + i).ToLowerInvariant() };
                if (i == 0) variant.Keepers.Add(row);
                else variant.Older.Add(row);
            }
            block.Variants.Add(variant);
            return block;
        }

        /// <summary>v18 R: families pack in order until the next one does not fit, and a family over the cap gets its own screens with keepers folded over the older copies.</summary>
        static void GuidedBatchTests()
        {
            var packed = GuidedCleanup.Pack(new[] { RowsBlock("Alpha", 4), RowsBlock("Beta", 4), RowsBlock("Gamma", 2) }, 6);
            Eq("v18 a block that does not fit starts the next screen", "Alpha 4 || Beta 4, Gamma 2", string.Join(" || ", packed.Select(s => string.Join(", ", s.Blocks.Select(b => b.Name + " " + b.RowCount).ToArray())).ToArray()));
            Eq("v18 Gamma is not moved back beside Alpha", "Beta", packed[1].Blocks[0].Name);
            Eq("v18 a shared screen is not marked as a family's own", false, packed[0].OwnFamily || packed[1].OwnFamily);

            var huge = GuidedCleanup.Pack(new[] { RowsBlock("Small", 2), RowsBlock("Huge", 8), RowsBlock("Tail", 2) }, 5);
            Eq("v18 a family over the cap is not packed with its neighbours", 4, huge.Count);
            Eq("v18 the small family stays on the first screen", "Small", huge[0].Blocks[0].Name);
            Eq("v18 the tail is not pulled back to fill the first screen", "Tail", huge[3].Blocks[0].Name);
            Eq("v18 each oversized screen belongs to that family", true, huge[1].OwnFamily && huge[1].FamilyName == "Huge" && huge[2].OwnFamily && huge[0].Blocks.Count == 1 && !huge[0].OwnFamily);
            Eq("v18 the first oversized screen shows the keeper and four older copies", 5, huge[1].RowCount);
            var again = huge[2].Blocks[0].Variants[0].Keepers;
            Eq("v18 the next screen repeats the keeper over the remaining copies", true, again.Count == 1 && again[0].Repeated && again[0].Context && huge[2].Blocks[0].Variants[0].Older.Count == 3);
            Eq("v18 an older copy is folded under the keeper", true, huge[1].Blocks[0].Variants[0].Older.All(r => r.Folded));

            var two = new GuidedBlock
            {
                Name = "Fleet",
                Key = "family:fleet",
                Kind = "family",
                ShowKeepers = true,
                Variants = new List<GuidedVariant>
                {
                    new GuidedVariant
                    {
                        Name = "heavy",
                        Keepers = new List<GuidedRow> { new GuidedRow { Name = "Heavy Fleet", Key = "heavy" } },
                        Older = new List<GuidedRow> { new GuidedRow { Name = "Heavy Fleet 2", Key = "heavy2" } },
                    },
                    new GuidedVariant
                    {
                        Name = "",
                        Keepers = new List<GuidedRow> { new GuidedRow { Name = "Fleet", Key = "fleet" } },
                        Older = new List<GuidedRow>
                        {
                            new GuidedRow { Name = "Fleet 2", Key = "f2" }, new GuidedRow { Name = "Fleet 3", Key = "f3" },
                            new GuidedRow { Name = "Fleet 4", Key = "f4" }, new GuidedRow { Name = "Fleet 5", Key = "f5" },
                            new GuidedRow { Name = "Fleet 6", Key = "f6" },
                        },
                    },
                },
            };
            var split = GuidedCleanup.Pack(new[] { two }, 4);
            Eq("v18 a variant that fits is not split to fill a later variant", "heavy", split[0].Blocks[0].Variants[0].Name);
            Eq("v18 the small variant keeps the whole screen when the next one does not fit", 1, split[0].Blocks[0].Variants.Count);
            Eq("v18 the oversized variant starts on its own screen under its keeper", "Fleet", split[1].Blocks[0].Variants[0].Keepers[0].Name);
            Eq("v18 the oversized variant's later screen repeats that keeper", true, split.Count == 3 && split[2].Blocks[0].Variants[0].Keepers[0].Repeated && split[2].Blocks[0].Variants[0].Older.Count == 2);

            var many = new List<BpEntry>();
            foreach (var name in new[] { "Fa", "Fb", "Fc", "Fd", "Fe", "Ff", "Fg", "Fh", "Fi" })
            {
                many.Add(Bp18(name, 30));
                many.Add(Bp18(name + "_2", 20));
                many.Add(Bp18(name + "_3", 10));
            }
            var batched = GuidedCleanup.Build(many, null, new GuidedOptions { RowsPerScreen = 25 });
            var screens = batched.Step(2).Screens;
            Eq("v18 25 rows takes eight families of three and leaves the next one", 2, screens.Count);
            Eq("v18 the first screen stops at 24 when the next family does not fit", 24, screens[0].RowCount);
            Eq("v18 the ninth family is not reshuffled onto the first screen", "Fi", screens[1].Blocks[0].Name);
            Eq("v18 the first screen holds the first eight families", "Fa, Fb, Fc, Fd, Fe, Ff, Fg, Fh", string.Join(", ", screens[0].Blocks.Select(b => b.Name).ToArray()));

            var fleet = new List<BpEntry>
            {
                Bp18("Heavy Fleet", 50), Bp18("Heavy Fleet_2", 40),
                Bp18("Fleet", 100), Bp18("Fleet_2", 90), Bp18("Fleet_3", 80), Bp18("Fleet_4", 70), Bp18("Fleet_5", 60),
            };
            var large = GuidedCleanup.Build(fleet, null, new GuidedOptions { RowsPerScreen = 4 });
            var own = large.Step(2).Screens;
            Eq("v18 a real family over the cap gets its own screens", true, own.Count >= 2 && own.All(s => s.OwnFamily && s.FamilyName == "Fleet"));
            Eq("v18 the heavy variant stays whole on the first screen", "heavy", own[0].Blocks[0].Variants[0].Name);
            Eq("v18 the plain copies follow on the later screens, folded under Fleet", true, own[1].Blocks[0].Variants[0].Keepers[0].Name == "Fleet" && own[1].Blocks[0].Variants[0].Older.All(r => r.Folded && r.FoldUnder == "Fleet"));
            Eq("v18 the plain variant's second screen repeats Fleet", true, own.Count == 3 && own[2].Blocks[0].Variants[0].Keepers.Any(r => r.Repeated && r.Name == "Fleet"));
        }

        /// <summary>v18 R: skip and resume, saved progress, and a later run that shows only what is new.</summary>
        static void GuidedProgressTests()
        {
            Eq("v18 the guided cleanup opens on its own the first time", true, GuidedCleanup.OpenOnFirstRun(null));
            var progress = new GuidedProgress();
            Eq("v18 a new run starts at step 1", 1, GuidedCleanup.NextStep(progress));
            GuidedCleanup.MarkShown(progress);
            Eq("v18 opening it once clears the first-run flag", false, GuidedCleanup.OpenOnFirstRun(progress));

            GuidedCleanup.CompleteStep(progress, 1);
            Eq("v18 completing step 1 continues at step 2", 2, progress.CurrentStep);
            GuidedCleanup.SkipStep(progress, 2);
            Eq("v18 skipping step 2 continues at step 3 and remembers the skip", true, progress.CurrentStep == 3 && progress.SkippedSteps.Contains(2) && !progress.CompletedSteps.Contains(2));
            GuidedCleanup.ResumeStep(progress, 2);
            Eq("v18 resuming step 2 puts it back", true, progress.CurrentStep == 2 && !progress.SkippedSteps.Contains(2) && !progress.CompletedSteps.Contains(2));
            GuidedCleanup.SkipStep(progress, 3);
            GuidedCleanup.CompleteStep(progress, 2);
            Eq("v18 the next pending step skips over one that was skipped", 4, GuidedCleanup.NextStep(progress));

            var entries = new List<BpEntry> { Bp18("Pike", 2), Bp18("Pike_2", 1), Bp18("Mantis", 2), Bp18("Mantis_2", 1) };
            var first = GuidedCleanup.Build(entries);
            GuidedCleanup.FinishRun(progress, GuidedCleanup.ShownKeys(first));
            Eq("v18 finishing a run remembers the blueprints it showed", true, progress.Completed && progress.Shown && progress.RunsCompleted == 1 && progress.SeenKeys.Count >= 4);
            GuidedCleanup.BeginRun(progress, false);
            entries.Add(Bp18("Mantis_3", 3));
            var delta = GuidedCleanup.Build(entries, progress);
            Eq("v18 a later run is marked as only what is new", true, delta.OnlyNew && delta.Step(1).Meet.OnlyNew);
            Eq("v18 a later run hides the family that was already shown", "Mantis", BlockNames(delta.Step(2)));
            Eq("v18 a later run counts the new blueprints", true, delta.Step(1).Meet.Blueprints == 1 && delta.Step(1).Meet.LibraryBlueprints == 5);
            var full = GuidedCleanup.Build(entries, progress, new GuidedOptions { FullPass = true });
            Eq("v18 a full pass shows the families again", "Mantis, Pike", BlockNames(full.Step(2)));
            Eq("v18 a full pass is not a delta", false, full.OnlyNew);

            GuidedCleanup.LeaveAlone(progress, "family:mantis");
            var hidden = GuidedCleanup.Build(entries, progress);
            Eq("v18 a delta run also hides a family that was left alone", "", BlockNames(hidden.Step(2)));
            var again = GuidedCleanup.Build(entries, progress, new GuidedOptions { FullPass = true });
            Eq("v18 a full pass shows a family that was left alone", true, BlockNames(again.Step(2)).Contains("Mantis") && BlockNames(again.Step(2)).Contains("Pike"));
            Eq("v18 the full pass does not clear the saved leave-it-alone choice", true, progress.LeftAlone.Any(k => k.IndexOf("mantis", StringComparison.OrdinalIgnoreCase) >= 0));
            Eq("v18 the wrap-up of a full pass does not count those choices again", 0, again.Step(6).Wrap.LeftAlone);

            var skipped = new GuidedProgress();
            GuidedCleanup.SkipStep(skipped, 3);
            var held = GuidedCleanup.Build(new[] { Bp18("Pike", 2), Bp18("Pike_2", 1) }, skipped);
            Eq("v18 skipping the duplicate step leaves its copies out of the bin", true, held.Step(6).Wrap.CopiesBinned == 0 && held.Step(6).Wrap.Skipped >= 1 && held.Step(3).SafeKills == 1);

            var pike = new List<BpEntry> { Bp18("Pike", 2), Bp18("Pike_2", 1) };
            var skip3 = new GuidedProgress();
            GuidedCleanup.CompleteStep(skip3, 2);
            GuidedCleanup.SkipStep(skip3, 3);
            var shown3 = GuidedCleanup.Build(pike);
            GuidedCleanup.FinishRun(skip3, GuidedCleanup.ShownKeys(shown3, skip3));
            Eq("v18 a skipped step 3 does not mark the older copy as seen", false, skip3.SeenKeys.Any(k => k.IndexOf("pike_2", StringComparison.OrdinalIgnoreCase) >= 0));
            GuidedCleanup.BeginRun(skip3, false);
            Eq("v18 skipping step 3 leaves the older copy visible on the next delta run", "Pike_2", SafeNames(GuidedCleanup.Build(pike, skip3).Step(3)));

            var turret = new List<BpEntry> { Bp18("GAU Turret", 2), Bp18("GAU Turret_2", 1) };
            var skip4 = new GuidedProgress();
            GuidedCleanup.SkipStep(skip4, 4);
            var shown4 = GuidedCleanup.Build(turret);
            Eq("v18 the prefix pair is a round-2 item before the run finishes", "GAU Turret", BlockNames(shown4.Step(4)));
            GuidedCleanup.FinishRun(skip4, GuidedCleanup.ShownKeys(shown4, skip4));
            GuidedCleanup.BeginRun(skip4, false);
            Eq("v18 skipping step 4 leaves the round-2 family visible on the next delta run", "GAU Turret", BlockNames(GuidedCleanup.Build(turret, skip4).Step(4)));

            var dir = Path.Combine(Tmp, "v18-guided-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                var plain = Path.Combine(dir, "plain.json");
                new AppSettings().Save(plain);
                Eq("v18 settings without guided progress omit it", false, File.ReadAllText(plain).Contains("\"Guided\""));
                bool created;
                Eq("v18 an old settings file loads with no guided progress", null, AppSettings.Load(plain, out created).Guided);

                GuidedCleanup.SkipStep(progress, 3);
                progress.CurrentStep = 4;
                var settings = new AppSettings();
                settings.Guided = progress;
                var path = Path.Combine(dir, "settings.json");
                settings.Save(path);
                var back = AppSettings.Load(path, out created).Guided;
                Eq("v18 guided progress round-trips in settings.json", true, back != null && back.CurrentStep == 4 && back.Shown && back.RunsCompleted == 1 && back.SkippedSteps.Contains(3) && back.SeenKeys.Count >= 4 && back.LeftAlone.Any(k => k.IndexOf("mantis", StringComparison.OrdinalIgnoreCase) >= 0));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
