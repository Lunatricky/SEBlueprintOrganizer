using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        static void RecipeReviewTests()
        {
            var root = Path.Combine(Tmp, "recipe-review");
            Directory.CreateDirectory(root);

            var stopSrc = @"
void Setup() {
    var gyros = new List<IMyGyro>();
    GridTerminalSystem.GetBlocksOfType(gyros);
    if (gyros.Count == 0) { ErrorMissing(); return; }
    var cams = new List<IMyCameraBlock>();
    GridTerminalSystem.GetBlocksOfType(cams);
    if (cams.Count > 0) { UseCam(cams[0]); }
}
void ErrorMissing() { }
void UseCam(IMyCameraBlock c) { }
";
            var stopScan = RecipeScanner.ScanPacked(stopSrc);
            Check("zero gyros that return is required", stopScan.Findings.Any(f => f.Type == "Gyro" && f.Need == "required"));
            Check("camera used only when present is not marked required", stopScan.Findings.Any(f => f.Type == "Camera" && f.Need != "required"));
            Check("required decision names a reason and a line", stopScan.Findings.Any(f => f.Type == "Gyro" && !string.IsNullOrEmpty(f.NeedReason) && f.NeedLine > 0));

            var featSrc = @"
bool dockOn;
void Main() { if (dockOn) Dock(); }
void Dock() {
    var cons = new List<IMyShipConnector>();
    GridTerminalSystem.GetBlocksOfType(cons);
    if (cons.Count == 0) { ErrorMissing(); return; }
}
void ErrorMissing() { }
";
            var featScan = RecipeScanner.ScanPacked(featSrc);
            Check("optional feature guard does not make its blocks required", featScan.Findings.Any(f => f.Type == "ShipConnector" && f.Need != "required"));

            var cdSrc = @"
const string SEC = ""Hull"";
void Load() {
    var speed = ini.Get(SEC, ""Speed"").ToDouble(10);
    ini.Set(SEC, ""Speed"", speed);
}
";
            var cdScan = RecipeScanner.ScanPacked(cdSrc);
            Check("Custom Data with a default is optional", cdScan.Findings.Any(f => f.Kind == "customData" && f.Section == "Hull" && f.Need == "optional"));

            var tagSrc = @"
string mark = ""[Deck_ref]"";
IMyRemoteControl ctrl;
void Scan() {
    var list = new List<IMyRemoteControl>();
    GridTerminalSystem.GetBlocksOfType(list);
    foreach (var r in list) if (r.CustomName.Contains(mark)) ctrl = r;
    if (ctrl == null && list.Count > 0) ctrl = list[0];
    if (ctrl == null) { ErrorMissing(); return; }
}
void ErrorMissing() { }
";
            var tagScan = RecipeScanner.ScanPacked(tagSrc);
            Check("a tag with a fallback is optional", tagScan.Findings.Any(f => f.Tag == "[Deck_ref]" && f.Need == "optional"));
            Check("the remote itself can still be required", tagScan.Findings.Any(f => f.Type == "Remote" && f.Need == "required"));

            var proj = Path.Combine(root, "proj");
            Directory.CreateDirectory(proj);
            File.WriteAllText(Path.Combine(proj, "Program.cs"), stopSrc);
            var man = new Manifest { Code = "RV", Name = "Review", PbTag = "[RV]", Deploy = "Review" };
            man.Save(Path.Combine(proj, "blueprint-organizer.json"));
            RecipeApply.ApplyFolder(proj, man);
            var rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("generated recipe writes inferred required", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Gyro" && b.IsRequired));
            Check("generated recipe writes inferred optional", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Camera" && b.Required == false));

            var gyro = RecipeScanner.ScanProject(proj, man).Findings.First(f => f.Type == "Gyro");
            RecipeReview.Decide(proj, man, new[] { gyro.Key }, "optional", null, null);
            rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("user optional is written", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Gyro" && b.Required == false));

            File.WriteAllText(Path.Combine(proj, "Program.cs"), stopSrc + "\nvoid Extra() { var t = new List<IMyThrust>(); GridTerminalSystem.GetBlocksOfType(t); }\n");
            RecipeApply.ApplyFolder(proj, man);
            rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("user decision survives a rescan", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Gyro" && b.Required == false));
            var side = RecipeScanFile.Load(Path.Combine(proj, "recipe.scan.json"));
            Check("decision is stored beside the recipe", side != null && side.Decisions != null && side.Decisions.Any(d => d.Need == "optional"));

            side.InferVersion = 0;
            side.ScannerVersion = 0;
            side.Save(Path.Combine(proj, "recipe.scan.json"));
            RecipeApply.ApplyFolder(proj, man);
            rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("user decision survives a scanner upgrade", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Gyro" && b.Required == false));

            RecipeReview.Decide(proj, man, new[] { gyro.Key }, null, "Cockpit", "Deck");
            rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("user can correct type and group", rec.Setups["Scanned"].Blocks.Any(b => b.Type == "Cockpit" && b.Group == "Deck"));

            var oldRecipe = File.ReadAllText(Path.Combine(proj, "recipe.json"));
            Check("recipe.json stays loadable", Recipe.Load(Path.Combine(proj, "recipe.json")).Setups.Count > 0);
            Check("recipe.json has no decisions field", oldRecipe.IndexOf("\"decisions\"", StringComparison.Ordinal) < 0);

            File.WriteAllText(Path.Combine(proj, "Program.cs"), "void S() { var c = new List<IMyCameraBlock>(); GridTerminalSystem.GetBlocksOfType(c); if (c.Count > 0) { } }\n");
            var goneApply = RecipeApply.ApplyFolder(proj, man);
            Check("gone items are listed", goneApply.Gone > 0);
            var state = RecipeReview.Load(proj, man);
            var gone = state.Rows.FirstOrDefault(r => r.Gone);
            Check("review lists a gone item", gone != null);
            if (gone != null)
            {
                RecipeReview.Gone(proj, man, new[] { gone.Key }, false);
                rec = Recipe.Load(Path.Combine(proj, "recipe.json"));
                Check("keep leaves the gone item in recipe.json", rec.Setups["Scanned"].Blocks.Count > 0);
            }

            var hand = Path.Combine(root, "hand");
            Directory.CreateDirectory(hand);
            File.WriteAllText(Path.Combine(hand, "Program.cs"), stopSrc);
            var handRecipe = "{\n  \"code\": \"HD\",\n  \"name\": \"Hand\",\n  \"setups\": {\n    \"Minimal\": {\n      \"blocks\": [ { \"type\": \"Gyro\", \"note\": \"written by hand\" } ]\n    }\n  }\n}\n";
            File.WriteAllText(Path.Combine(hand, "recipe.json"), handRecipe);
            var handMan = new Manifest { Code = "HD", Name = "Hand", PbTag = "[HD]", Deploy = "Hand" };
            RecipeApply.ApplyFolder(hand, handMan);
            Check("hand-written recipe is not rewritten by inference", File.ReadAllText(Path.Combine(hand, "recipe.json")) == handRecipe);
            var handState = RecipeReview.Load(hand, handMan);
            Check("hand-written review lists differences", handState.Rows.Any(r => r.HandDiff));
            var extra = handState.Rows.FirstOrDefault(r => r.HandDiff && r.HandChange == "extra");
            if (extra != null)
            {
                RecipeReview.AcceptHand(hand, handMan, new[] { extra.Key });
                Check("accept writes only the chosen difference", File.ReadAllText(Path.Combine(hand, "recipe.json")) != handRecipe);
                Check("unaccepted hand items stay", Recipe.Load(Path.Combine(hand, "recipe.json")).Setups["Minimal"].Blocks.Any(b => b.Note == "written by hand"));
            }

            File.WriteAllText(Path.Combine(hand, "Program.cs"), stopSrc + "\nvoid Z() { var w = new List<IMyWarhead>(); GridTerminalSystem.GetBlocksOfType(w); }\n");
            var drifted = RecipeApply.ApplyFolder(hand, handMan);
            Check("later change flags drift", drifted.Drift);
            RecipeReview.AcceptDrift(hand, handMan);
            Check("accepting current state clears drift", !RecipeApply.HasDrift(hand));

            var generic = @"
T Pick<T>(IMyTerminalBlock b) where T : class { return b is T ? (T)b : null; }
void Scan() {
    var blocks = new List<IMyTerminalBlock>();
    GridTerminalSystem.GetBlocksOfType(blocks);
    foreach (var b in blocks) {
        if (Pick<IMyRemoteControl>(b) != null) { }
        if (Pick<IMyGyro>(b) != null) { }
    }
}
";
            var gen = RecipeScanner.ScanPacked(generic);
            Check("generic is T helper finds Remote", gen.Findings.Any(f => f.Type == "Remote"));
            Check("generic is T helper finds Gyro", gen.Findings.Any(f => f.Type == "Gyro"));
            var localTag = RecipeScanner.ScanPacked("string tag = \"[Deck_ref]\"; void Scan() { var remote = block.CustomName; if (remote.IndexOf(tag) >= 0) { } IMyRemoteControl block; }");
            Check("name copied from CustomName still finds the tag", localTag.Findings.Any(f => f.Tag == "[Deck_ref]"));

            var abortSrc = @"
IMyShipController ctrl;
List<IMyGyro> gyros = new List<IMyGyro>();
void Main() {
    var seats = new List<IMyShipController>();
    GridTerminalSystem.GetBlocksOfType(seats);
    if (seats.Count > 0) ctrl = seats[0];
    GridTerminalSystem.GetBlocksOfType(gyros);
    Fly();
}
void Fly() {
    if (ctrl == null) { SetState(Stopped); return; }
    for (int i = 0; i < gyros.Count; i++) gyros[i].GyroOverride = true;
}
void SetState(int s) { }
const int Stopped = 1;
";
            var abort = RecipeScanner.ScanPacked(abortSrc);
            Check("state machine stop marks the controller required", abort.Findings.Any(f => (f.Type == "Cockpit" || f.Type == "Remote") && f.Need == "required"));
            Check("gyro driven in the main loop is not called optional just because of a guard", abort.Findings.Any(f => f.Type == "Gyro" && f.Need != "optional"));

            var skipSrc = @"
List<IMyLargeTurretBase> turrets = new List<IMyLargeTurretBase>();
const string REF = ""AIM REFERENCE"";
void Reload() {
    GridTerminalSystem.GetBlocksOfType(turrets);
    for (int i = turrets.Count - 1; i >= 0; i--) {
        IMyLargeTurretBase turret = turrets[i];
        if (turret.CustomName == REF) { turrets.RemoveAt(i); continue; }
    }
}
void Main() {
    if (turrets.Count == 0) { Echo(""ERROR: not found""); return; }
}
void Echo(string s) { }
";
            var skip = RecipeScanner.ScanPacked(skipSrc);
            Check("skipping a collected block is not evidence the turret is optional", skip.Findings.Any(f => f.Type == "Turret" && f.Need != "optional"));
            Check("exact name uses the compared turret, not a nearby cockpit", skip.Findings.Any(f => f.Kind == "name" && f.Name == "AIM REFERENCE" && f.Type == "Turret"));

            var empty = RecipeScanner.ScanPacked("void Scan() { GridTerminalSystem.GetBlockGroupWithName(groupName); } string groupName;");
            Check("unresolved empty group is not a finding", !empty.Findings.Any(f => f.Kind == "group" && string.IsNullOrEmpty(f.Group)));

            var handReview = Path.Combine(root, "hand-review");
            Directory.CreateDirectory(handReview);
            File.WriteAllText(Path.Combine(handReview, "Program.cs"), "void Main() { var g = new List<IMyGyro>(); GridTerminalSystem.GetBlocksOfType(g); var b = new List<IMyBeacon>(); GridTerminalSystem.GetBlocksOfType(b); }");
            File.WriteAllText(Path.Combine(handReview, "blueprint-organizer.json"), "{ \"code\": \"HR\", \"name\": \"Hand\", \"pbTag\": \"[HR]\" }");
            File.WriteAllText(Path.Combine(handReview, "recipe.json"), "{ \"code\": \"HR\", \"name\": \"Hand\", \"setups\": { \"Minimal\": { \"blocks\": [ { \"type\": \"Gyro\", \"required\": true } ] } } }");
            var handReviewMan = Manifest.Load(Path.Combine(handReview, "blueprint-organizer.json"));
            RecipeApply.ApplyFolder(handReview, handReviewMan);
            var review = RecipeReview.Load(handReview, handReviewMan);
            Check("hand-written review keys are unique", review.Rows.Select(r => r.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == review.Rows.Count);
            Check("recipe decision for gyro is not asked again", !review.Rows.Any(r => r.Uncertain && (r.What ?? "").IndexOf("Gyro", StringComparison.OrdinalIgnoreCase) >= 0 && !r.HandDiff));
            Check("a found recipe item is not also gone", !review.Rows.Any(r => r.Gone && (r.What ?? "").IndexOf("Gyro", StringComparison.OrdinalIgnoreCase) >= 0));

            var iniSrc = @"
const string SecA = ""Dock"";
const string SecB = ""Transit"";
const string LegacySec = ""Old"";
double Cruise = 20;
double Hover = 5;
double IniD(MyIni ini, string sec, string key, double def) { return ini.Get(sec, key).ToDouble(def); }
void ReadA(string sec) { Hover = IniD(_ini, sec, ""Hover"", Hover); }
void ReadB(string sec) { Cruise = IniD(_ini, sec, ""Cruise"", Cruise); }
void Load(bool migrateLegacy) {
    if (migrateLegacy) ReadB(LegacySec);
    ReadA(SecA);
    ReadB(SecB);
}
MyIni _ini;
";
            var iniScan = RecipeScanner.ScanPacked(iniSrc);
            var dock = iniScan.Findings.FirstOrDefault(f => f.Kind == "customData" && f.Section == "Dock");
            var transit = iniScan.Findings.FirstOrDefault(f => f.Kind == "customData" && f.Section == "Transit");
            Check("dock section keeps its own key", dock != null && (dock.Text ?? "").IndexOf("Hover=5", StringComparison.Ordinal) >= 0 && (dock.Text ?? "").IndexOf("Cruise", StringComparison.Ordinal) < 0);
            Check("transit section keeps its own key and default", transit != null && (transit.Text ?? "").IndexOf("Cruise=20", StringComparison.Ordinal) >= 0);
            Check("legacy migration section is not written", !iniScan.Findings.Any(f => f.Kind == "customData" && f.Section == "Old"));
            Check("generated custom data has no blank values", !iniScan.Findings.Any(f => f.Kind == "customData" && (f.Text ?? "").Split('\n').Any(line => line.EndsWith("="))));
        }
    }
}
