using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        static void RecipeScanTests()
        {
            var root = Path.Combine(Tmp, "recipe-scan");
            Directory.CreateDirectory(root);

            // packed source: one terminal scan, then type checks, a name tag and an INI default
            var packed = @"
const string SEC = ""Demo"";
string lcdTag = ""[Demo_lcd]"";
void Load() {
    lcdTag = ini.Get(SEC, ""LcdTag"").ToString(""[Demo_lcd]"");
    ini.Set(SEC, ""LcdTag"", lcdTag);
    ini.Set(SEC, ""Speed"", 10);
}
void Scan() {
    var all = new List<IMyTerminalBlock>();
    GridTerminalSystem.GetBlocksOfType(all);
    foreach (var b in all) {
        if (b is IMyGyro) { }
        if (b is IMyRemoteControl && b.CustomName.Contains(lcdTag)) { }
        var lcd = b as IMyTextPanel;
        if (lcd != null && lcd.CustomName.Contains(""[Demo_lcd]"")) { }
    }
    var g = GridTerminalSystem.GetBlockGroupWithName(""Dock"");
}
void State() {
    ini.Get(""Command"", ""State"").ToString("""");
}
";
            var scan = RecipeScanner.ScanPacked(packed);
            Check("packed scan finds Gyro", scan.Confident.Any(f => f.Kind == "block" && f.Type == "Gyro"));
            Check("packed scan finds Remote", scan.Confident.Any(f => f.Kind == "block" && f.Type == "Remote"));
            Check("packed scan finds LCD tag", scan.Confident.Any(f => f.Kind == "tag" && f.Tag == "[Demo_lcd]" && f.TagIn == "name"));
            Check("packed scan finds group Dock", scan.Confident.Any(f => f.Kind == "group" && f.Group == "Dock"));
            Check("packed scan finds Demo section", scan.Confident.Any(f => f.Kind == "customData" && f.Section == "Demo"));
            Check("runtime Command section skipped", scan.SkippedSections.Any(s => s == "Command") && !scan.Findings.Any(f => f.Section == "Command"));

            // shared file compiled through the csproj
            var proj = Path.Combine(root, "proj");
            var shared = Path.Combine(root, "Shared");
            Directory.CreateDirectory(proj);
            Directory.CreateDirectory(shared);
            File.WriteAllText(Path.Combine(proj, "Demo.csproj"),
                "<Project><ItemGroup><Compile Include=\"Program.cs\" /><Compile Include=\"..\\Shared\\SeatHold.cs\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(proj, "Program.cs"),
                "const string SEC = \"Demo\";\nvoid Scan() { var gyros = new List<IMyGyro>(); GridTerminalSystem.GetBlocksOfType(gyros); }\n");
            File.WriteAllText(Path.Combine(shared, "SeatHold.cs"),
                "void Hold() { var seats = new List<IMyShipController>(); GridTerminalSystem.GetBlocksOfType(seats); }\n");
            var man = new Manifest { Code = "DM", Name = "Demo", PbTag = "[DM]", Deploy = "Demo", CustomData = new List<string> { "Demo" } };
            man.Save(Path.Combine(proj, "blueprint-organizer.json"));
            var fromProj = RecipeScanner.ScanProject(proj, man);
            Check("csproj shared file is scanned", fromProj.Files.Any(f => f.IndexOf("SeatHold", StringComparison.OrdinalIgnoreCase) >= 0));
            Check("shared scan finds Cockpit from IMyShipController", fromProj.Confident.Any(f => f.Type == "Cockpit"));
            Check("project scan finds Gyro from list type", fromProj.Confident.Any(f => f.Type == "Gyro"));
            Check("pbTag from manifest", fromProj.Confident.Any(f => f.Kind == "pbTag"));

            var first = RecipeApply.ApplyFolder(proj, man);
            Check("first apply writes recipe.json", File.Exists(Path.Combine(proj, "recipe.json")) && first.RecipeWritten);
            var recipe = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("generated setup is Scanned", recipe.Setups.ContainsKey("Scanned"));
            Check("generated items are optional", recipe.Setups["Scanned"].Blocks.All(b => b.Required == false));
            Check("generated notes name the source", recipe.Setups["Scanned"].Blocks.Any(b => b.Note != null && b.Note.StartsWith("Scan:")));
            Check("review sidecar exists", File.Exists(Path.Combine(proj, "recipe.scan.json")));
            var recipeText = File.ReadAllText(Path.Combine(proj, "recipe.json"));
            var scanText = File.ReadAllText(Path.Combine(proj, "recipe.scan.json"));
            var second = RecipeApply.ApplyFolder(proj, man);
            Check("rescan unchanged writes nothing", second.Unchanged && File.ReadAllText(Path.Combine(proj, "recipe.json")) == recipeText && File.ReadAllText(Path.Combine(proj, "recipe.scan.json")) == scanText);

            // user edits a generated note; a new finding is merged; the edit stays
            recipe = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("generated recipe has block items", recipe.Setups["Scanned"].Blocks.Count > 0);
            if (recipe.Setups["Scanned"].Blocks.Count > 0)
            {
                recipe.Setups["Scanned"].Blocks[0].Note = "user chose this note";
                recipe.Setups["Scanned"].Blocks[0].Required = true;
            }
            File.WriteAllText(Path.Combine(proj, "recipe.json"), recipe.ToJson());
            File.WriteAllText(Path.Combine(proj, "Program.cs"),
                "const string SEC = \"Demo\";\nvoid Scan() { var gyros = new List<IMyGyro>(); GridTerminalSystem.GetBlocksOfType(gyros); var cams = new List<IMyCameraBlock>(); GridTerminalSystem.GetBlocksOfType(cams); }\n");
            // mark as generated so merge runs
            var side = RecipeScanFile.Load(Path.Combine(proj, "recipe.scan.json"));
            side.Generated = true; side.UserOwned = false; side.SourceHash = "old"; side.Save(Path.Combine(proj, "recipe.scan.json"));
            RecipeApply.ApplyFolder(proj, man);
            var merged = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("merge keeps the user's note", merged.Setups["Scanned"].Blocks.Any(b => b.Note == "user chose this note"));
            Check("merge keeps the user's required choice", merged.Setups["Scanned"].Blocks.Any(b => b.Required == true));
            Check("merge adds the new Camera", merged.Setups["Scanned"].Blocks.Any(b => b.Type == "Camera"));

            // hand-written recipe is never rewritten
            var hand = Path.Combine(root, "hand");
            Directory.CreateDirectory(hand);
            File.WriteAllText(Path.Combine(hand, "Hand.csproj"), "<Project><ItemGroup><Compile Include=\"Program.cs\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(hand, "Program.cs"), "void Scan() { var gyros = new List<IMyGyro>(); GridTerminalSystem.GetBlocksOfType(gyros); }\n");
            var handRecipe = "{\n  \"code\": \"HD\",\n  \"name\": \"Hand\",\n  \"setups\": {\n    \"Minimal\": {\n      \"blocks\": [ { \"type\": \"Gyro\", \"note\": \"written by hand\" } ]\n    }\n  }\n}\n";
            File.WriteAllText(Path.Combine(hand, "recipe.json"), handRecipe);
            var handMan = new Manifest { Code = "HD", Name = "Hand", PbTag = "[HD]", Deploy = "Hand" };
            var handApply = RecipeApply.ApplyFolder(hand, handMan);
            Check("hand-written recipe bytes stay", File.ReadAllText(Path.Combine(hand, "recipe.json")) == handRecipe);
            Check("hand-written scan writes sidecar only", handApply.UserOwned && File.Exists(Path.Combine(hand, "recipe.scan.json")));

            // gone item is listed, not deleted
            File.WriteAllText(Path.Combine(proj, "Program.cs"),
                "const string SEC = \"Demo\";\nvoid Scan() { var cams = new List<IMyCameraBlock>(); GridTerminalSystem.GetBlocksOfType(cams); }\n");
            side = RecipeScanFile.Load(Path.Combine(proj, "recipe.scan.json"));
            side.Generated = true; side.UserOwned = false; side.SourceHash = "old2"; side.Save(Path.Combine(proj, "recipe.scan.json"));
            var goneApply = RecipeApply.ApplyFolder(proj, man);
            var afterGone = Recipe.Load(Path.Combine(proj, "recipe.json"));
            Check("gone Gyro stays in recipe.json", afterGone.Setups["Scanned"].Blocks.Any(b => b.Type == "Gyro"));
            Check("gone Gyro is listed", goneApply.Gone > 0);

            // HasExactLine -> customData line
            var cd = RecipeScanner.ScanPacked("void F() { StaticConnectorStamp.HasExactLine(c.CustomData, \"[FS_home]\"); }");
            Check("HasExactLine is customData line", cd.Findings.Any(f => f.Tag == "[FS_home]" && f.TagIn == "customData" && f.CdMatch == null));

            // CustomData.Contains -> contains
            var contains = RecipeScanner.ScanPacked("const string MSEC = \"Mother\"; void F() { p.CustomData.Contains(\"[\" + MSEC + \"]\"); }");
            Check("CustomData.Contains is customData contains", contains.Findings.Any(f => f.Tag == "[Mother]" && f.TagIn == "customData" && f.CdMatch == "contains"));

            // dry-run writes nothing
            var dryDir = Path.Combine(root, "dry");
            Directory.CreateDirectory(dryDir);
            File.WriteAllText(Path.Combine(dryDir, "Program.cs"), "void S() { var g = new List<IMyGyro>(); GridTerminalSystem.GetBlocksOfType(g); }");
            var dry = RecipeApply.ApplyFolder(dryDir, new Manifest { Code = "DY", Name = "Dry", Deploy = "Dry" }, true);
            Check("dry-run writes no recipe", !File.Exists(Path.Combine(dryDir, "recipe.json")) && dry.Message.IndexOf("dry run", StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
