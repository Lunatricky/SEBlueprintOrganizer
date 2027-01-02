# In-process window captures of the organizer for review, run against the bpo-selftest sandbox
# (run tools\bpo-selftest.ps1 first). Uses the sandbox settings only and never presses a button that writes.
# Expects a sandbox blueprint named Bushy carrying FS (the self-test creates it).
param([string]$App = "$env:TEMP\bpo-sandbox\app", [string]$Out = "$env:TEMP\bpo-shots")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$core = [Reflection.Assembly]::LoadFrom("$App\SEBlueprintOrganizer.Core.dll")
$exe = [Reflection.Assembly]::LoadFrom("$App\SEBlueprintOrganizer.exe")
$BF = [Reflection.BindingFlags]'Instance,Static,Public,NonPublic'
$prog = $exe.GetType('SEBlueprintOrganizer.Program')
$core.GetType('SEBlueprintOrganizer.Core.AppPaths').GetMethod('Init').Invoke($null, @($App, $null, $false)) | Out-Null   # data\ next to the exe
$core.GetType("SEBlueprintOrganizer.Core.Log").GetMethod("Init").Invoke($null, @("$App\data\bpo.log")) | Out-Null
$prog.GetField('ExeDir', $BF).SetValue($null, $App)
$prog.GetField('NoActivate', $BF).SetValue($null, $true)   # windows are shown without taking the focus (QuietForm)
$created = $false
$s = $core.GetType('SEBlueprintOrganizer.Core.AppSettings').GetMethod('Load').Invoke($null, @("$App\data\settings.json", $created))
[System.Windows.Forms.Application]::EnableVisualStyles()
$ft = $exe.GetType('SEBlueprintOrganizer.OrganizerForm')
$f = [Activator]::CreateInstance($ft, @($s))
function Pump($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 30 } }
function NA($d) { $d.StartPosition = 'Manual'; $d.Location = New-Object System.Drawing.Point -20000, 100; $d.ShowInTaskbar = $false; return $d }
# a left click at a client point. List boxes get the real mouse handlers (down, up, click). For a grid the hit test runs and the
# cell click is raised the way the grid raises it: Control.WmMouseUp only raises Click when WindowFromPoint is the control,
# which fails while another window covers the test window.
function ClickAt($ctl, $x, $y) {
  $ctl = $ctl.psobject.BaseObject
  $me = New-Object System.Windows.Forms.MouseEventArgs ([System.Windows.Forms.MouseButtons]::Left), 1, $x, $y, 0
  if ($ctl -is [System.Windows.Forms.DataGridView]) {
    $hit = $ctl.HitTest($x, $y)
    $ea = New-Object System.Windows.Forms.DataGridViewCellMouseEventArgs $hit.ColumnIndex, $hit.RowIndex, $hit.ColumnX, $hit.RowY, $me
    $arr = New-Object 'object[]' 1; $arr[0] = $ea.psobject.BaseObject
    [System.Windows.Forms.DataGridView].GetMethod('OnCellMouseClick', $BF).Invoke($ctl, $arr) | Out-Null
  } else {
    foreach ($n in 'OnMouseDown', 'OnMouseUp', 'OnMouseClick') {
      $arr = New-Object 'object[]' 1; $arr[0] = $me.psobject.BaseObject
      [System.Windows.Forms.Control].GetMethod($n, $BF).Invoke($ctl, $arr) | Out-Null
    }
  }
  Pump 500
}
# the colour a control shows at a point, read from a DrawToBitmap capture of the form (the check box fill is the accent blue)
$BackText = [string][char]0x2190 + ' Back to library'   # PowerShell 5.1 reads a BOM-less script as ANSI, so no literal arrow
function V8Check($name, [bool]$ok) { if (-not $ok) { throw "v8 check failed: $name" }; Write-Host "ok  $name" }
function PixelAt($form, $ctl, $pt) {
  $b = New-Object System.Drawing.Bitmap $form.Width, $form.Height; $form.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $form.Width, $form.Height))
  $c = $ctl.PointToScreen($pt)
  $px = $b.GetPixel([Math]::Max(0, [Math]::Min($b.Width - 1, $c.X - $form.Location.X)), [Math]::Max(0, [Math]::Min($b.Height - 1, $c.Y - $form.Location.Y)))
  $b.Dispose(); $px
}
function Off($pt) { New-Object System.Drawing.Point ($pt.X - 5), ($pt.Y - 5) }   # the blue fill beside the check mark
function IsAccent($c) { ($c.B -gt 200) -and ($c.R -lt 120) -and ($c.G -gt 130) }
function FindButton($root, $text) { foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button] -and $c.Text -eq $text) { return $c }; $r = FindButton $c $text; if ($r -ne $null) { return $r } }; $null }
function FindButtonStarts($root, $prefix) { foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button] -and $c.Text.StartsWith($prefix)) { return $c }; $r = FindButtonStarts $c $prefix; if ($r -ne $null) { return $r } }; $null }
# reads a field of the form without PowerShell unrolling a List into Object[]
function FieldRaw($o, $n) { , $o.psobject.BaseObject.GetType().GetField($n, $BF).GetValue($o.psobject.BaseObject) }
function Shot($form, $name) { $b = New-Object System.Drawing.Bitmap $form.Width, $form.Height; $form.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $form.Width, $form.Height)); $b.Save((Join-Path $Out "$name.png")); "shot $name" }
function Get($o, $n) { $o.GetType().GetField($n, $BF).GetValue($o) }
function Call($o, $n, $a) {
  # Pick the overload by argument count. GetMethod(name) throws "Ambiguous match found" once a second overload exists (DeleteBlueprints(list, note)).
  $o = $o.psobject.BaseObject
  $arr = New-Object 'object[]' $a.Count
  for ($i = 0; $i -lt $a.Count; $i++) { $x = $a[$i]; if ($x -is [psobject]) { $x = $x.psobject.BaseObject }; $arr[$i] = $x }
  $exact = $null; $fallback = $null
  foreach ($cand in $o.GetType().GetMethods($BF)) {
    if ($cand.Name -ne $n -or $cand.IsGenericMethodDefinition) { continue }
    if (@($cand.GetParameters()).Count -ne $arr.Length) { continue }
    if ($cand.DeclaringType -eq $o.GetType()) { $exact = $cand; break }
    if ($fallback -eq $null) { $fallback = $cand }
  }
  $m = if ($exact -ne $null) { $exact } else { $fallback }
  if ($m -eq $null) { throw "Call: no $n with $($arr.Length) argument(s) on $($o.GetType().FullName)" }
  return $m.Invoke($o, $arr)
}
# nothing here may take the focus from the user: windows are shown without activation and sit far off-screen; captures use DrawToBitmap
$f.StartPosition = 'Manual'; $f.Location = New-Object System.Drawing.Point -20000, 100; $f.ShowInTaskbar = $false
$f.Show(); Pump 4000
Shot $f '01-library'
$lb = Get $f '_scripts'
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; $f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null
Pump 800; Shot $f '02-script-view'
$entries = Get $f 'Entries'
$bushy = $null; foreach ($e in $entries) { if ($e.Name -eq 'Bushy' -and $bushy -eq $null) { $bushy = $e } }; $bushy = $bushy.psobject.BaseObject
Call $f 'ShowDetail' @($bushy); Pump 800; Shot $f '03-detail'
$list = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
$list.Add($bushy)
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $list, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 4000; Shot $d '04-update-dialog'; $d.Close(); $d.Dispose()
$fsAll = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
foreach ($e in $entries) { if ($e.Codes -contains 'FS') { $fsAll.Add($e.psobject.BaseObject) } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.UpdateDialog'), @($f, $fsAll, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '05-update-bulk'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TestsDialog'), @($f, $bushy, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 4000; Shot $d '06-tests-dialog'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('dup'); Pump 800; Shot $f '07-duplicates'
Call $f 'ShowTab' @('hist'); Pump 2500; Shot $f '08-history'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '09-publish'
# ---- v2 ----
function Find($name) { foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq $name) { return $e.psobject.BaseObject } }; $null }
Call $f 'ShowTab' @('lib'); Pump 500
$v2 = Find 'Bushy v2test'
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '10-detail-thumb-actions'
$fresh = Find 'Bushy fresh'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $fresh, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 3000; Shot $d '11-assign-script'; $d.Close(); $d.Dispose()
$c2 = Find 'Carrier 2'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectionsDialog'), @($f, $c2)); (NA $d) | Out-Null; $d.Show($f); Pump 2500; Shot $d '12-projections'; $d.Close(); $d.Dispose()
$survey = Find 'Survey Drone'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $survey, $null)); (NA $d) | Out-Null; $d.Show($f); Pump 3500; Shot $d '13-compare-same'; $d.Close(); $d.Dispose()
$chip = Find 'chip_1'
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $bushy, $chip, $null)); (NA $d) | Out-Null; $d.Show($f); Pump 3500; Shot $d '14-compare-different'; $d.Close(); $d.Dispose()
$carrier = Find 'Carrier'
$hs = Get $f 'H'; $snaps = $hs.GetType().GetMethod('List').Invoke($hs, [object[]]@($null))
$snap = $null; foreach ($sn in $snaps) { if ($sn.Trigger -like 'Before Clear projections*' -and $snap -eq $null) { $snap = $sn } }
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CompareDialog'), @($f, $carrier, $null, $snap.psobject.BaseObject)); (NA $d) | Out-Null; $d.Show($f); Pump 6000; Write-Host ("status: " + (Get $f '_status').Text); Write-Host ("compare snapshot: " + $(if ($snap) { $snap.Id } else { 'none' })); Shot $d '15-compare-snapshot'; $d.Close(); $d.Dispose()
Call $f 'CloseDetail' @(); Pump 300
Call $f 'ToggleThumbs' @($true); Pump 1500; Shot $f '16-library-thumbnails'
Call $f 'ToggleThumbs' @($false); Pump 300
Call $f 'ShowTab' @('hist'); Pump 2500; Shot $f '18-history-v2'
# ---- v3 ----
Call $f 'ShowTab' @('lib'); Pump 500
$gsType = $exe.GetType('SEBlueprintOrganizer.GridSort')
$libGrid = (Get $f '_grid').psobject.BaseObject
$gs = $gsType.GetMethod('Enable', [Reflection.BindingFlags]'Static,Public').Invoke($null, [object[]]@($libGrid, $null))
$gs.GetType().GetMethod('SortBy').Invoke($gs, [object[]]@('blocks', $false)) | Out-Null
Pump 800; Shot $f '19-library-sorted-blocks-desc'
$gs.GetType().GetMethod('SortBy').Invoke($gs, [object[]]@('name', $true)) | Out-Null
Call $f 'ShowTab' @('hist'); Pump 2000
$hg = (Get $f '_histGrid').psobject.BaseObject
$gs2 = $gsType.GetMethod('Enable', [Reflection.BindingFlags]'Static,Public').Invoke($null, [object[]]@($hg, $null))
$gs2.GetType().GetMethod('SortBy').Invoke($gs2, [object[]]@('family', $true)) | Out-Null
Pump 800; Shot $f '20-history-sorted-family'
$csBp = Find 'Bushy cs'
$coreTag = $core.GetType('SEBlueprintOrganizer.Core.PbTagging')
$S = Get $f 'S'; $projects = $S.Projects
$fsProj = $null; foreach ($p in $projects.psobject.BaseObject) { if ($p.Code -eq 'FS') { $fsProj = $p.psobject.BaseObject } }
$conf = $coreTag.GetMethod('Conflicts').Invoke($null, [object[]]@($csBp.Path, $fsProj, [int[]]@(0), $projects))
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.TagReplaceDialog'), @($csBp.Name, $fsProj, $conf)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '21-tag-replace-confirm'; $d.Close(); $d.Dispose()
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.AssignScriptDialog'), @($f, $csBp, 'FS')); (NA $d) | Out-Null; $d.Show($f); Pump 3000; Shot $d '22-assign-script-other-tag'; $d.Close(); $d.Dispose()
Call $f 'ShowTab' @('lib'); Pump 300
Call $f 'ShowDetail' @($v2); Pump 1000; Shot $f '23-detail-renamed-window'
Call $f 'ShowTab' @('work'); Pump 500; Shot $f '24-publish-preview-jpg'
# ---- v4: folder tree left, scripts right, header clicks, duplicates family box ----
function GetP($o, $n) { $o.GetType().GetProperty($n, $BF).GetValue($o, $null) }
function GridClick($grid, $col, $row, $x) {
  $me = New-Object System.Windows.Forms.MouseEventArgs ([System.Windows.Forms.MouseButtons]::Left), 1, $x, 8, 0
  $ea = New-Object System.Windows.Forms.DataGridViewCellMouseEventArgs $col, $row, $x, 8, $me
  $arr = New-Object 'object[]' 1; $arr[0] = $ea.psobject.BaseObject
  [System.Windows.Forms.DataGridView].GetMethod('OnCellMouseClick', $BF).Invoke($grid.psobject.BaseObject, $arr) | Out-Null
}
Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 300
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; $f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null
Pump 800; Shot $f '25-layout-script-selected'
Write-Host ("script selected: code=" + (GetP $f '_code') + " folder=" + (GetP $f '_folder'))
$tree = Get $f '_folders'
$target = $null
function Walk($nodes) { foreach ($n in $nodes) { if ($script:target -eq $null -and $n.Tag -ne '*' -and $n.Tag -ne '' -and $n.Tag -ne $null) { $script:target = $n }; Walk $n.Nodes } }
Walk $tree.Nodes
if ($target -eq $null) { foreach ($n in $tree.Nodes) { if ($n.Tag -eq '') { $target = $n } } }
Call $f 'SelectFolderNode' @($target); Pump 800
$codeAfter = GetP $f '_code'
Write-Host ("folder click while a script was selected: folder=" + (GetP $f '_folder') + " code=" + $(if ($codeAfter -eq $null) { '(none)' } else { $codeAfter }))
if ($codeAfter -ne $null) { throw "folder click did not clear the script filter" }
Shot $f '26-folder-click-navigates'
foreach ($n in $tree.Nodes) { if ($n.Tag -eq '*') { Call $f 'SelectFolderNode' @($n) } }; Pump 600
$famIdx = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'FamRow') { $famIdx = $i; break } }
$nameCol = $libGrid.Columns['name'].Index
$before = $libGrid.Rows.Count
GridClick $libGrid $nameCol $famIdx 150; Pump 300
$afterTitle = $libGrid.Rows.Count
Write-Host ("rows before=" + $before + " after title click=" + $afterTitle)
if ($afterTitle -ne $before) { throw "a click on a family title hid rows" }
GridClick $libGrid $nameCol $famIdx 8; Pump 300
$afterArrow = $libGrid.Rows.Count
Write-Host ("after arrow click=" + $afterArrow)
if ($afterArrow -ge $before) { throw "a click on the arrow did not collapse" }
$libGrid.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $famIdx - 2)
Pump 300; Shot $f '27-family-collapsed-by-arrow'
GridClick $libGrid $nameCol $famIdx 8; Pump 300
Write-Host ("after second arrow click=" + $libGrid.Rows.Count)
Call $f 'ShowTab' @('dup'); Pump 800
$dg = (Get $f '_dupGrid').psobject.BaseObject
$tickCol = $dg.Columns['tick'].Index
$gi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily') { $gi = $i; break } }
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after tick: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
Shot $f '28-dup-family-selected'
# v10: the baseline is never selected, so "mixed" comes from clearing one copy by hand
$mi = -1; for ($i = $gi + 1; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -eq $null -or $t.GetType().Name -ne 'DupRow') { break }; if ([string]$dg.Rows[$i].Cells['tick'].Value -eq 'Checked') { $mi = $i; break } }
if ($mi -ge 0) { GridClick $dg $tickCol $mi 10; Pump 300 }
Write-Host ("dup family box after clearing one copy by hand: " + $dg.Rows[$gi].Cells['tick'].Value)
Shot $f '29-dup-family-mixed'
GridClick $dg $tickCol $gi 10; Pump 200
GridClick $dg $tickCol $gi 10; Pump 300
Write-Host ("dup family box after two more clicks: " + $dg.Rows[$gi].Cells['tick'].Value + "  ticked=" + (Get $f '_dupTicked').Count)
$f.GetType().GetField('_dupTicked', $BF).GetValue($f).Clear(); Call $f 'RefreshDupTicks' @()
Call $f 'ShowTab' @('lib'); Pump 300
# ---- v5: select several scripts, AND filter, bulk confirm ----
$vw = Get $f '_view'
$tg = $f.GetType().GetMethod('ToggleScript', $BF)
$cl = $f.GetType().GetMethod('ClearScripts', $BF)
$cl.Invoke($f, @()) | Out-Null
$tg.Invoke($f, [object[]]@('FS')) | Out-Null; Pump 400
Shot $f '33-multi-one-script'
$tg.Invoke($f, [object[]]@('CS')) | Out-Null; Pump 800
Write-Host ("multi: codes=" + ($vw.Codes -join ',') + " matchAll=" + $vw.MatchAll + " rows=" + $libGrid.Rows.Count + " title=" + (Get $f '_libTitle').Text)
Shot $f '34-multi-fs-and-cs'
(Get $f '_matchAny').Checked = $true; Pump 800
Write-Host ("multi any: rows=" + $libGrid.Rows.Count + " title=" + (Get $f '_libTitle').Text)
Shot $f '35-multi-fs-or-cs'
$ticked = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
foreach ($e in $f.GetType().GetMethod('Ticked', $BF).Invoke($f, @())) { $ticked.Add($e.psobject.BaseObject) }
Write-Host ("bulk confirm targets (any mode): " + $ticked.Count)
$codesSel = New-Object 'System.Collections.Generic.List[string]'; foreach ($c in $vw.Codes) { [void]$codesSel.Add($c) }
$ctor = $exe.GetType('SEBlueprintOrganizer.UpdateDialog').GetConstructors() | Where-Object { $_.GetParameters()[2].ParameterType.Name -like 'List*' } | Select-Object -First 1
$d = $ctor.Invoke([object[]]@($f.psobject.BaseObject, $ticked.psobject.BaseObject, $codesSel.psobject.BaseObject)); (NA $d) | Out-Null; $d.Show($f); Pump 2500; Shot $d '36-bulk-confirm-fs-cs'; $d.Close(); $d.Dispose()
(Get $f '_matchAll').Checked = $true; Pump 500
foreach ($n in $tree.Nodes) { if ($n.Tag -eq '*') { Call $f 'SelectFolderNode' @($n) } }; Pump 500
Write-Host ("after folder click: codes=" + (@($vw.Codes).Count))
if (@($vw.Codes).Count -ne 0) { throw "folder click did not clear the multi-script filter" }
# ---- v6: missing/outdated .sbcB5 and the folder tree (sandbox copies only) ----
$cl.Invoke($f, @()) | Out-Null
$sbLocal = [Environment]::ExpandEnvironmentVariables((Get $s 'BlueprintsDir'))
function CopyBp($from, $to) { if (Test-Path $to) { Remove-Item $to -Recurse -Force }; New-Item -ItemType Directory $to -Force | Out-Null; Copy-Item "$from\*" $to -Recurse -Force }
$src = "$sbLocal\Ships\Bushy"
$nob5 = "$sbLocal\Ships\Bushy no b5"; CopyBp $src $nob5; Remove-Item "$nob5\bp.sbcB5" -Force -ErrorAction SilentlyContinue
$oldb5 = "$sbLocal\Drones\Survey old b5"; CopyBp "$sbLocal\Drones\Survey Drone" $oldb5
if (Test-Path "$oldb5\bp.sbcB5") { (Get-Item "$oldb5\bp.sbcB5").LastWriteTimeUtc = (Get-Item "$oldb5\bp.sbc").LastWriteTimeUtc.AddHours(-3) } else { Set-Content "$oldb5\bp.sbcB5" 'x'; (Get-Item "$oldb5\bp.sbcB5").LastWriteTimeUtc = (Get-Item "$oldb5\bp.sbc").LastWriteTimeUtc.AddHours(-3) }
foreach ($sub in 'Ships\Old\Bushy old', 'Ships\Old\Deep\Bushy deep', 'Weapons\Classic\chip classic') { $d = Join-Path $sbLocal $sub; CopyBp $src $d }
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
function TreeText($nodes, $depth) { foreach ($n in $nodes) { ("  " * $depth) + $n.Text; TreeText $n.Nodes ($depth + 1) } }
Write-Host "tree (top-level folders only; there is no subfolders toggle any more):"; TreeText $tree.Nodes 0
Shot $f '37-folder-tree-top-level'
$b5box = Get $f '_b5Only'
Write-Host ("B5 filter label: " + $b5box.Text)
$b5box.Checked = $true; Pump 1500
Shot $f '39-b5-filter'
$detNo = $null; $detOld = $null
foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq 'Bushy no b5') { $detNo = $e.psobject.BaseObject }; if ($e.Name -eq 'Survey old b5') { $detOld = $e.psobject.BaseObject } }
Call $f 'ShowDetail' @($detNo); Pump 1500; Shot $f '40-detail-no-b5'
Call $f 'ShowDetail' @($detOld); Pump 1500; Shot $f '41-detail-old-b5'
Call $f 'CloseDetail' @(); Pump 500
$b5box.Checked = $false; Pump 500
# ---- v6: workshop group, script filters and search, blueprint search, Find grids, project finder ----
$wsBp = "$sbLocal\Ws\Sorter ship"
if (Test-Path $wsBp) {
  $older = "$sbLocal\Ws\Sorter older"; CopyBp $wsBp $older
  $t = [IO.File]::ReadAllText("$older\bp.sbc"); [IO.File]::WriteAllText("$older\bp.sbc", $t.Replace('IsyCount', 'IsyCounter'))
  Remove-Item "$older\bpo-notes.json" -Force -ErrorAction SilentlyContinue
}
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
Call $f 'ClearScripts' @(); Pump 500
Shot $f '42-scripts-all-with-workshop'
$showWs = Get $f '_showWs'; $showAll = Get $f '_showAll'; $showLocal = Get $f '_showLocal'
$showWs.Checked = $true; Pump 1000; Shot $f '43-scripts-workshop-only'
$showLocal.Checked = $true; Pump 1000; Shot $f '44-scripts-local-only'
$showAll.Checked = $true; Pump 500
$ss = Get $f '_scriptSearch'; $ss.Text = 'sort'; Pump 1200; Shot $f '45-scripts-search'
$ss.Text = ''; Pump 800
$bs = Get $f '_searchBox'; $bs.Text = 'Sorter'; Pump 1500; Shot $f '46-blueprint-search'
$bs.Text = ''; Pump 1000
$wsType = $core.GetType('SEBlueprintOrganizer.Core.WorkshopScripts')
$st = Get-Content "$App\data\settings.json" -Raw | ConvertFrom-Json
$dirs = [Collections.Generic.List[string]]@($st.WorkshopContentDirs)
$scan = $wsType.GetMethod('Scan').Invoke($null, @($null, $dirs, $null))
$w9001 = $null; foreach ($w in $scan.Scripts) { if ($w.Id -eq '9001') { $w9001 = $w } }
$gf = $core.GetType('SEBlueprintOrganizer.Core.GridFinder')
$projects = $s.GetType().GetField('Projects').GetValue($s)
$entries = $f.GetType().GetField('Entries', $BF).GetValue($f)
function SInv($mi, $a) { $arr = New-Object 'object[]' $a.Count; for ($i = 0; $i -lt $a.Count; $i++) { $x = $a[$i]; if ($x -is [psobject]) { $x = $x.psobject.BaseObject }; $arr[$i] = $x }; $mi.Invoke($null, $arr) }
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
  Write-Host ("find ws:9001: " + $res.Summary)
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '47-find-grids-workshop'; $d.Close(); $d.Dispose()
}
$pusher = [Activator]::CreateInstance($core.GetType('SEBlueprintOrganizer.Core.Pusher'), @($s))
$fsP = $s.Find('FS')
$src = (SInv $gf.GetMethod('ForProject') @($pusher, $fsP, $null))
$res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
Write-Host ("find FS: " + $res.Summary)
$d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '48-find-grids-local'; $d.Close(); $d.Dispose()
$pd = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.ProjectFinderDialog'), @($s))
(Get $pd '_root').Text = (Split-Path $App)
(NA $pd) | Out-Null; $pd.Show($f); Pump 3000; Shot $pd '49-project-finder'
$pg = Get $pd '_g'; foreach ($row in $pg.Rows) { if (-not $row.Tag.Added) { $row.Cells['tick'].Value = $true } }; Call $pd 'Sync' @(); Pump 500; Shot $pd '50-project-finder-selected'
$pd.Close(); $pd.Dispose()
# ---- v7: workshop links recorded in the notes file ----
$wl = $core.GetType('SEBlueprintOrganizer.Core.WorkshopLinks')
$marked = "$sbLocal\Ws\Sorter marked"
if ((Test-Path $marked) -and $w9001 -ne $null) {
  $r = (SInv $wl.GetMethod('Link') @($marked, '9001', $w9001.Title, [int[]]@(0), 'marked', $false, $null))
  Write-Host ("mark Sorter marked: " + $r)
  $older = "$sbLocal\Ws\Sorter older"
  if (Test-Path $older) {
    $r = (SInv $wl.GetMethod('Link') @($older, '9001', $w9001.Title, [int[]]@(0), 'marked', $false, $null))
    Write-Host ("mark Sorter older: " + $r)
    $t = [IO.File]::ReadAllText("$older\bp.sbc"); [IO.File]::WriteAllText("$older\bp.sbc", $t.Replace('Isy sorting part', 'Isy sorted part'))
  }
}
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'Reload' @(); Pump 1500
$showWs.Checked = $true; Pump 1000
Shot $f '51-scripts-workshop-linked-count'
$showAll.Checked = $true; Pump 800
$entries = $f.GetType().GetField('Entries', $BF).GetValue($f)
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @($entries, $src, $projects, 0.3))
  Write-Host ("find ws:9001 with links: " + $res.Summary)
  foreach ($mm in $res.Matches) { Write-Host ("  " + $mm.E.RelPath + " #" + $mm.Pb + " " + $mm.Match.Text + " | " + $(if ($mm.Linked -ne $null) { $mm.Linked.StateText } else { "-" })) }
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500; Shot $d '52-find-blueprints-workshop-links'
  # v8: select none, then Select all likely and Select all: the row check boxes must show it, not only the count
  $fg = Get $d '_g'; $fgCount = $fg.Rows.Count
  (FindButton $d 'Select none').PerformClick(); Pump 600; Shot $d 'v8-10-find-blueprints-before-select-all'
  $none = 0; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $none++ } }
  V8Check 'Find blueprints: select none leaves no row checked' ($none -eq 0)
  $r0 = $fg.GetCellDisplayRectangle(0, 0, $false); $mid0 = New-Object System.Drawing.Point ([int]($r0.X + $r0.Width / 2)), ([int]($r0.Y + $r0.Height / 2))
  V8Check 'Find blueprints: an unchecked box is not painted blue' (-not (IsAccent (PixelAt $d $fg (Off $mid0))))
  (FindButton $d 'Select all likely').PerformClick(); Pump 600; Shot $d 'v8-11-find-blueprints-after-select-all-likely'
  $likely = 0; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $likely++ } }
  Write-Host ("Find blueprints: select all likely checked $likely of $fgCount rows; update button: " + (Get $d '_ok').Text)
  V8Check 'Find blueprints: select all likely checks rows' ($likely -gt 0)
  $firstOn = -1; for ($i = 0; $i -lt $fg.Rows.Count; $i++) { if ($fg.Rows[$i].Cells['tick'].Value -eq $true) { $firstOn = $i; break } }
  $rr = $fg.GetCellDisplayRectangle(0, $firstOn, $false); $midOn = New-Object System.Drawing.Point ([int]($rr.X + $rr.Width / 2)), ([int]($rr.Y + $rr.Height / 2))
  V8Check 'Find blueprints: a checked row is painted blue' (IsAccent (PixelAt $d $fg (Off $midOn)))
  # a real click on the box toggles it and repaints
  ClickAt $fg $midOn.X $midOn.Y
  V8Check 'Find blueprints: clicking a checked box unchecks it' ($fg.Rows[$firstOn].Cells['tick'].Value -eq $false)
  V8Check 'Find blueprints: and it is painted unchecked' (-not (IsAccent (PixelAt $d $fg (Off $midOn))))
  ClickAt $fg $midOn.X $midOn.Y
  V8Check 'Find blueprints: clicking again checks it' ($fg.Rows[$firstOn].Cells['tick'].Value -eq $true)
  (FindButton $d 'Select all').PerformClick(); Pump 600; Shot $d 'v8-12-find-blueprints-after-select-all'
  # Backspace goes back (closes), Esc too; the back button is the primary button
  $bk = FindButton $d $BackText
  V8Check 'Find blueprints has the primary Back to library button' ($bk -ne $null -and $bk.BackColor.B -gt 200)
  $d.Close(); $d.Dispose()
}
# ---- v8: Publish tab, Blueprint notes, Workshop filter selected, the search clear button ----
Call $f 'ClearScripts' @(); Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 800
$showAll.Checked = $true; Pump 500
Shot $f 'v8-01-main-window'
$bushy8 = Find 'Bushy'
Call $f 'ShowDetail' @($bushy8); Pump 1200; Shot $f 'v8-02-details-blueprint-notes'
Call $f 'CloseDetail' @(); Pump 300
# Workshop script selected: the library is filtered by the links in the notes files
$showWs.Checked = $true; Pump 800
Call $f 'ToggleWorkshopScript' @('9001'); Pump 1500
$cnt = ((Get $f '_libSub').Text)
Write-Host ("library sub line with the Workshop filter: " + $cnt)
Shot $f 'v8-03-scripts-workshop-filter-selected'
Call $f 'ToggleWorkshopScript' @('9001'); Pump 500
$showAll.Checked = $true; Pump 500
Call $f 'ShowTab' @('work'); Pump 600; Shot $f 'v8-04-publish-tab'
Call $f 'ShowTab' @('lib'); Pump 600
# the shared search box: the X shows only with text, clears, keeps the focus, Esc clears too
$sb1 = Get $f '_searchBox'; $sb2 = Get $f '_scriptSearch'
V8Check 'X hidden while the blueprint search is empty' (-not $sb1.ClearVisible)
$sb1.Text = 'Bushy'; $sb2.Text = 'FS'; Pump 1200
V8Check 'X visible with text (blueprint search)' $sb1.ClearVisible
V8Check 'X visible with text (scripts search)' $sb2.ClearVisible
$vis = $libGrid.Rows.Count
Shot $f 'v8-05-search-clear-button'
$sb1.ClearAndFocus(); Pump 1200
V8Check 'clicking X empties the blueprint search' ($sb1.Text -eq '' -and -not $sb1.ClearVisible)
V8Check 'focus is back in the box' ($f.ActiveControl -eq $sb1)
V8Check 'the filter was re-applied (more rows again)' ($libGrid.Rows.Count -gt $vis)
$sb2.Text = ''; Pump 500
# ---- v8: check boxes in the library and the scripts panel, row click vs box click, Back to library ----
Call $f 'ClearScripts' @(); $showAll.Checked = $true; Pump 600
$lbx = (Get $f '_scripts').psobject.BaseObject
$fsIdx = -1; for ($i = 0; $i -lt $lbx.Items.Count; $i++) { if ($lbx.Items[$i].Code -eq 'FS') { $fsIdx = $i } }
V8Check 'the FS row exists in the scripts panel' ($fsIdx -ge 0)
$vw = Get $f '_view'
$ir = $lbx.GetItemRectangle($fsIdx)
ClickAt $lbx ($ir.X + 120) ($ir.Y + 14)
V8Check 'a click on the row text only highlights it (no filter)' (($lbx.SelectedIndex -eq $fsIdx) -and -not $vw.IsSelected('FS'))
ClickAt $lbx ($ir.X + 16) ($ir.Y + 20)
V8Check 'a click on the check box turns the filter on' $vw.IsSelected('FS')
$lbx = (Get $f '_scripts').psobject.BaseObject
$ir = $lbx.GetItemRectangle($fsIdx)
ClickAt $lbx ($ir.X + 120) ($ir.Y + 14)
V8Check 'a click on the row text does not turn it off' $vw.IsSelected('FS')
Shot $f 'v8-06-library-and-scripts-checked-boxes'
$tc = $libGrid.Columns['tick'].Index
$rowIdx = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $rowIdx = $i; break } }
$rc = $libGrid.GetCellDisplayRectangle($tc, $rowIdx, $false); $rmid = New-Object System.Drawing.Point ([int]($rc.X + $rc.Width / 2)), ([int]($rc.Y + $rc.Height / 2))
V8Check 'library: a selected blueprint row is painted with a blue box' (IsAccent (PixelAt $f $libGrid (Off $rmid)))
ClickAt $libGrid $rmid.X $rmid.Y
V8Check 'library: clicking the box unchecks the row' ($libGrid.Rows[$rowIdx].Cells['tick'].Value -eq $false)
V8Check 'library: and the box is painted empty' (-not (IsAccent (PixelAt $f $libGrid (Off $rmid))))
Shot $f 'v8-07-library-box-unchecked'
ClickAt $libGrid $rmid.X $rmid.Y
V8Check 'library: clicking again checks it' ($libGrid.Rows[$rowIdx].Cells['tick'].Value -eq $true)
# Back to library: Esc and Backspace leave the details unless a text box has text
Call $f 'ClearScripts' @(); Pump 400
$bushy9 = Find 'Bushy'
Call $f 'ShowDetail' @($bushy9); Pump 1200
$bkb = FindButton $f $BackText
V8Check 'details: Back to library is a primary (blue) button' ($bkb -ne $null -and $bkb.BackColor.B -gt 200 -and $bkb.ForeColor.B -lt 80)
Shot $f 'v8-08-details-back-button'
$pm = $f.GetType().GetMethod('ProcessCmdKey', $BF)
$msg = [System.Windows.Forms.Message]::Empty
$sbx = Get $f '_searchBox'
# v10: the search box moved above the folder tree (library page only), so it cannot have the focus while the details page is open;
# the rule itself is checked on the function the key handler uses
$sbx.Text = 'abc'; Pump 400
$bkRule = $ft.GetMethod('BackKeyApplies', $BF)
V8Check 'Backspace does not leave the details while a search box has text' (-not $bkRule.Invoke($null, [object[]]@([System.Windows.Forms.Keys]::Back, $sbx.psobject.BaseObject)))
$sbx.Text = ''; Pump 400
V8Check 'Backspace leaves the details when the search box is empty' ($bkRule.Invoke($null, [object[]]@([System.Windows.Forms.Keys]::Back, $sbx.psobject.BaseObject)))
$f.ActiveControl = $null; Pump 100
$ar = [object[]]@($msg, [System.Windows.Forms.Keys]::Escape); [void]$pm.Invoke($f, $ar)
Pump 400
V8Check 'Esc goes back from the details' ((Get $f '_detailEntry') -eq $null)
Call $f 'ShowDetail' @($bushy9); Pump 800
$ar = [object[]]@($msg, [System.Windows.Forms.Keys]::Back); [void]$pm.Invoke($f, $ar)
Pump 400
V8Check 'Backspace goes back from the details' ((Get $f '_detailEntry') -eq $null)
Call $f 'ToggleScript' @('FS'); Pump 800
# ---- v9: search X inside the border, Workshop buttons, script sort, Projections tab, Find blueprints for all Workshop scripts ----
Call $f 'ClearScripts' @(); Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); $showAll.Checked = $true; Pump 600
# 1. the X sits inside the text box: Inset px from the right edge, top and bottom, so the right border stays visible
$sbx9 = Get $f '_searchBox'; $sbx9.Text = 'Bushy'; Pump 800
$cb = $sbx9.ClearBounds
V8Check 'X: right edge is at least the inset away from the box border' (($sbx9.ClientSize.Width - ($cb.X + $cb.Width)) -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null)))
V8Check 'X: top and bottom are inside the border' (($cb.Y -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null))) -and ($sbx9.ClientSize.Height - ($cb.Y + $cb.Height) -ge ($exe.GetType('SEBlueprintOrganizer.SearchBox').GetField('Inset').GetValue($null))))
Shot $f '63-search-x-inside-border'
$sbx9.Text = ''; Pump 400
# 2. the Workshop list-wide actions are buttons above Add project (v10), not in the item menus
$tb = FindButton $f 'Update titles from Workshop'; $rb2 = FindButton $f 'Rescan Workshop folder'
V8Check 'Workshop buttons exist: Update titles from Workshop / Rescan Workshop folder' (($tb -ne $null) -and ($rb2 -ne $null))
$addBtn = FindButtonStarts $f 'Add project'
V8Check 'Add project is below the Workshop buttons (v10)' (($addBtn -ne $null) -and ($addBtn.Parent.PointToScreen($addBtn.Location).Y -gt $tb.Parent.PointToScreen($tb.Location).Y))
$showWs.Checked = $true; Pump 500
V8Check 'the Workshop buttons are enabled with the Workshop group shown' ($tb.Enabled -and $rb2.Enabled)
$lb9 = (Get $f '_scripts').psobject.BaseObject
$menus = @(); foreach ($mi in $lb9.ContextMenuStrip.Items) { $menus += $mi.Text }
V8Check 'the script item menu has no list-wide Workshop items' (-not ($menus | Where-Object { $_ -match 'Update titles|Rescan Workshop' }))
$showAll.Checked = $true; Pump 400
# 3. sort combo
$sc = Get $f '_scriptSort'
V8Check 'sort combo: Name / Blueprints using it / Date' (($sc.Items.Count -eq 3) -and ($sc.Items[1] -eq 'Blueprints using it'))
$sc.SelectedIndex = 1; Pump 700
Shot $f '64-scripts-sorted-by-blueprints'
$sc.SelectedIndex = 2; Pump 700; Shot $f '65-scripts-sorted-by-date'
$sc.SelectedIndex = 0; Pump 700
V8Check 'the sort choice is kept in settings' ((Get $f 'S').ScriptsSort -eq $null -or (Get $f 'S').ScriptsSort -eq 'name')
# the self-test cleans the nested projections of the sandbox, so put one synthetic blueprint with a nested projection back (sandbox only)
$nestDir = Join-Path $sbLocal 'Synthetic\Carrier nested'
if (-not (Test-Path "$nestDir\bp.sbc")) {
  New-Item -ItemType Directory $nestDir -Force | Out-Null
  $blk9 = { param($t, $s, $x) "<MyObjectBuilder_CubeBlock xsi:type=`"$t`"><SubtypeName>$s</SubtypeName><Min x=`"$x`" y=`"0`" z=`"0`" /><BlockOrientation Forward=`"Forward`" Up=`"Up`" /><ColorMaskHSV x=`"0`" y=`"0`" z=`"0`" /></MyObjectBuilder_CubeBlock>" }
  $grid9 = { param($tag, $name, $blocks) "<$tag><SubtypeName /><EntityId>1</EntityId><GridSizeEnum>Small</GridSizeEnum><CubeBlocks>$blocks</CubeBlocks><DisplayName>$name</DisplayName></$tag>" }
  $proj9 = { param($name, $x, $inner) "<MyObjectBuilder_CubeBlock xsi:type=`"MyObjectBuilder_Projector`"><SubtypeName>LargeProjector</SubtypeName><Min x=`"$x`" y=`"1`" z=`"0`" /><CustomName>$name</CustomName><ProjectedGrids>$inner</ProjectedGrids><KeepProjection>true</KeepProjection></MyObjectBuilder_CubeBlock>" }
  $bomblet9 = & $grid9 'MyObjectBuilder_CubeGrid' 'Bomblet' ((& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 1))
  $missile9 = & $grid9 'MyObjectBuilder_CubeGrid' 'Missile' ((& $blk9 'MyObjectBuilder_CubeBlock' 'SmallBlockArmorBlock' 0) + (& $proj9 'Inner printer' 1 $bomblet9))
  $carrier9 = & $grid9 'CubeGrid' 'Carrier' ((& $blk9 'MyObjectBuilder_CubeBlock' 'LargeBlockArmorBlock' 0) + (& $proj9 'Printer' 2 $missile9))
  $xml9 = "<?xml version=`"1.0`"?>`n<Definitions xmlns:xsd=`"http://www.w3.org/2001/XMLSchema`" xmlns:xsi=`"http://www.w3.org/2001/XMLSchema-instance`"><ShipBlueprints><ShipBlueprint xsi:type=`"MyObjectBuilder_ShipBlueprintDefinition`"><Id Type=`"MyObjectBuilder_ShipBlueprintDefinition`" Subtype=`"Carrier`" /><DisplayName>SampleShip</DisplayName><CubeGrids>$carrier9</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>"
  [IO.File]::WriteAllText("$nestDir\bp.sbc", $xml9, (New-Object Text.UTF8Encoding $false))
  Call $f 'RefreshIndex' @(); Pump 6000; Call $f 'Reload' @(); Pump 1500
}
# 5. Projections tab
$pt = (Get $f '_tabButtons')['proj']
V8Check 'Projections nav item exists, right after Duplicates' (($pt -ne $null) -and ($pt.Text -match 'Projections') -and ($pt.Parent.Controls.GetChildIndex($pt) -eq $pt.Parent.Controls.GetChildIndex((Get $f '_tabButtons')['dup']) + 1 -or $pt.Parent.Controls.GetChildIndex($pt) -eq $pt.Parent.Controls.GetChildIndex((Get $f '_tabButtons')['dup']) - 1))
Call $f 'ShowTab' @('proj'); Pump 1500; Shot $f '66-projections-tab'
$pg = (Get $f '_projGrid').psobject.BaseObject
V8Check 'Projections grid has check box, name, folder, count, blocks, size, file size, changed columns' ($pg.Columns['tick'] -and $pg.Columns['name'] -and $pg.Columns['count'] -and $pg.Columns['size'])
V8Check 'Projections: Select all / Select none / Clear nested projections / search are there' ((FindButton $f 'Select all') -ne $null -and (FindButton $f 'Select none') -ne $null -and ((Get $f '_projClean').Text -match '^Clear nested projections \(\d+\)$') -and (Get $f '_projSearch') -ne $null)
$allP = FindButton (Get $f '_projPanel') 'Select all'
if ($pg.Rows.Count -gt 0) {
  $allP.PerformClick(); Pump 400
  V8Check 'Select all checks every shown row (button shows the count)' ((Get $f '_projClean').Text -eq ('Clear nested projections (' + $pg.Rows.Count + ')'))
  (FindButton (Get $f '_projPanel') 'Select none').PerformClick(); Pump 300
  V8Check 'Select none empties the selection' ((Get $f '_projClean').Text -eq 'Clear nested projections (0)')
  $pg.Sort($pg.Columns['count'], [System.ComponentModel.ListSortDirection]::Descending); Pump 300
  V8Check 'column sorting works (count descending)' ($pg.Rows.Count -lt 2 -or ([int]($pg.Rows[0].Cells['count'].Value -replace '\D', '') -ge [int]($pg.Rows[1].Cells['count'].Value -replace '\D', '')))
}
# NOTE: do not press Clear nested projections against the real library; use the sandbox copy.
# 7. Find blueprints for all Workshop scripts: the button, the advice dialog, the grouped window
# the scripts panel (right) belongs to the Library tab, so go back there before looking for its buttons
Call $f 'ShowTab' @('lib'); Pump 600
$fa = FindButtonStarts $f 'Find blueprints for all Workshop scripts'
$fu = FindButtonStarts $f 'Find blueprints using it'
V8Check 'the button "Find blueprints for all Workshop scripts" exists next to Find blueprints using it' (($fa -ne $null) -and ($fu -ne $null) -and ($fa.Parent -eq $fu.Parent))
V8Check 'the right panel is wide enough to show the whole label' ($fa -ne $null -and $fa.Width -ge [System.Windows.Forms.TextRenderer]::MeasureText($fa.Text, $fa.Font).Width)
Call $f 'ShowTab' @('lib'); Pump 400
Shot $f '67-workshop-buttons-and-find-all'
# advice dialog: built from the library counts, shown off-screen without activation, closed with Esc (nothing started)
$advT = $core.GetType('SEBlueprintOrganizer.Core.CleanupAdvice')
$argsA = New-Object 'object[]' 2; $argsA[0] = FieldRaw $f 'Entries'; $argsA[1] = FieldRaw $f 'Dups'
$adv = $advT.GetMethod('For', [Reflection.BindingFlags]'Static,Public').Invoke($null, $argsA)
Write-Host ("advice: any=" + $adv.Any + " text=" + $adv.Message)
V8Check 'advice: the sandbox has duplicates, so the advice is offered' $adv.Any
V8Check 'advice text names duplicates and says to clean up first' ($adv.Message -match 'duplicate' -and $adv.Message -match 'Cleaning up first')
$ad = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CleanupAdviceDialog'), [object[]]@($adv.psobject.BaseObject)); (NA $ad) | Out-Null; $ad.Show($f); Pump 1200
V8Check 'advice dialog has Clean up first and Continue anyway' ((FindButton $ad 'Clean up first') -ne $null -and (FindButton $ad 'Continue anyway') -ne $null)
Shot $ad '68-cleanup-advice-dialog'
$ad.Close(); $ad.Dispose(); Pump 300
# grouped results window for every workshop script
$bw = $core.GetType('SEBlueprintOrganizer.Core.BulkWorkshop')
$wsAll = (Get $f '_ws')
$argsB = New-Object 'object[]' 4; $argsB[0] = FieldRaw $f 'Entries'; $argsB[1] = FieldRaw $wsAll 'Scripts'; $argsB[2] = FieldRaw $s 'Projects'; $argsB[3] = $null
$bulk = $bw.GetMethod('FindAll', [Reflection.BindingFlags]'Static,Public').Invoke($null, $argsB)
Write-Host ("find-all: " + $bulk.Summary + "  groups: " + $bulk.Results.Count)
$fd = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindAllDialog'), @($f, $bulk.psobject.BaseObject)); (NA $fd) | Out-Null; $fd.Show($f); Pump 1500
$fg9 = (Get $fd '_g').psobject.BaseObject
$hdr = 0; foreach ($row in $fg9.Rows) { if ($row.Tag -ne $null -and $row.Tag.GetType().Name -eq 'FindResult') { $hdr++ } }
V8Check 'Find-all window: one header row per workshop script with matches' ($hdr -ge 2)
$sel = 0; $exactSel = 0
for ($i = 0; $i -lt $fg9.Rows.Count; $i++) { $m = $fg9.Rows[$i].Tag; if ($m -ne $null -and $m.GetType().Name -eq 'GridMatch' -and $fg9.Rows[$i].Cells['tick'].Value -eq $true) { $sel++; if ($m.Current) { $exactSel++ } } }
Write-Host ("find-all: $sel rows selected by default, $exactSel of them exact")
Shot $fd '69-find-all-workshop-grouped-by-script'
$fd.Close(); $fd.Dispose(); Pump 300
# single Find blueprints window after "Select all": exact matches are selected too
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @((FieldRaw $f 'Entries'), $src, $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $g9 = (Get $d '_g').psobject.BaseObject
  (FindButton $d 'Select none').PerformClick(); Pump 500
  (FindButton $d 'Select all').PerformClick(); Pump 600
  $ex = 0; $exOn = 0; $all = 0; $on = 0
  for ($i = 0; $i -lt $g9.Rows.Count; $i++) {
    $m = $g9.Rows[$i].Tag
    if ($m -eq $null -or $m.GetType().Name -ne 'GridMatch') { continue }
    $all++; $isOn = $g9.Rows[$i].Cells['tick'].Value -eq $true; if ($isOn) { $on++ }
    if ($m.Current) { $ex++; if ($isOn) { $exOn++ } }
    Write-Host ("  row " + $m.E.RelPath + " #" + $m.Pb + " " + $m.Match.Text + " current=" + $m.Current + " selected=" + $isOn)
  }
  Write-Host ("single find ws:9001: $on of $all rows selected after Select all, exact rows $exOn of $ex")
  V8Check 'single Find window: Select all selects every shown row' ($all -gt 0 -and $on -eq $all)
  V8Check 'single Find window: Select all selects the exact matches' ($ex -gt 0 -and $exOn -eq $ex)
  Shot $d '70-find-blueprints-after-select-all-exact-selected'
  $d.Close(); $d.Dispose(); Pump 300
}
# Duplicates tab with the new near groups
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ([string]$dg.Rows[$i].Cells[6].Value -like 'Near*') { $dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $i - 1); break } }
Pump 800
Shot $f '71-duplicates-new-near-groups'
$dups = Get $f 'Dups'
Write-Host ("duplicates tab: " + @($dups | Where-Object Exact).Count + " exact groups, " + @($dups | Where-Object { -not $_.Exact }).Count + " near groups")
foreach ($g in $dups) { Write-Host ("  " + $(if ($g.Exact) { 'EXACT ' } else { 'NEAR  ' }) + $g.Title + ": " + (($g.Members | ForEach-Object { $_.E.RelPath }) -join ' | ')) }
Call $f 'ShowTab' @('lib'); Pump 300

# ============ v10: shared button gap, family-based Duplicates tab, multi-select, panel buttons, search bar, Workshop remove ============
# (run with Daniel's OK only: it shows the window, off-screen at -20000, without activation)
function V10Check($name, [bool]$ok) { if (-not $ok) { throw "v10 check failed: $name" }; Write-Host "ok  $name" }
Add-Type -Namespace Bpo -Name Win -MemberDefinition '[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t); [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t); [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);'
# presses a button of the next message box with this title (the box is off-screen, centred on the off-screen window)
# all buttons inside a form (also used by AutoAnswer, which can fire early, so keep it above)
function ButtonsOf($root) { $res = @(); foreach ($c in $root.Controls) { if ($c -is [System.Windows.Forms.Button]) { $res += $c }; $res += ButtonsOf $c }; $res }
function AutoAnswer($title, $button) {
  $script:ans = @{ T = $title; B = $button; N = 0 }
  $script:ansTimer = New-Object System.Windows.Forms.Timer; $script:ansTimer.Interval = 250
  $script:ansTimer.Add_Tick({
    $script:ans.N++
    $h = [Bpo.Win]::FindWindow('#32770', $script:ans.T)
    if ($h -eq [IntPtr]::Zero) {
      # v12: choice prompts are ChoiceDialog forms, not message boxes
      $cd = @([System.Windows.Forms.Application]::OpenForms | ? { $_.Text -eq $script:ans.T -and $_.GetType().Name -eq 'ChoiceDialog' })
      if ($cd.Count -gt 0) {
        $want = $script:ans.B
        $btn = @(ButtonsOf $cd[0] | ? { $_.Text -eq $want -or ($want -eq 'OK' -and $_.Text -ne 'Cancel') }) | select -First 1
        if ($btn -ne $null) { $btn.PerformClick(); $script:ansTimer.Stop(); return }
      }
    }
    if ($h -ne [IntPtr]::Zero) { $b = [Bpo.Win]::FindWindowEx($h, [IntPtr]::Zero, 'Button', $script:ans.B); if ($b -ne [IntPtr]::Zero) { [Bpo.Win]::SendMessage($b, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; $script:ansTimer.Stop() } }
    if ($script:ans.N -gt 60) { $script:ansTimer.Stop() }
  })
  $script:ansTimer.Start()
}
function ScreenRect($c) { $c = $c.psobject.BaseObject; if ($c.Parent -ne $null) { $c.Parent.RectangleToScreen($c.Bounds) } else { $c.Bounds } }
# px of free space between the bottom of a button and the top of the table below it
function GapPx($btn, $grid) { (ScreenRect $grid).Top - (ScreenRect $btn).Bottom }
function Lowest($panel) { $m = -99999; foreach ($c in $panel.Controls) { if ($c.Visible) { $b = (ScreenRect $c).Bottom; if ($b -gt $m) { $m = $b } } }; $m }

Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 500
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 500
$libGrid = (Get $f '_grid').psobject.BaseObject
# --- item 7: the search bar sits above the folder tree, under the explanation text; not in the top bar
$sbox = (Get $f '_searchBox').psobject.BaseObject
$tree = (Get $f '_folders').psobject.BaseObject
$hint = $null; foreach ($c in $tree.Parent.Controls) { if ($c -is [System.Windows.Forms.Label] -and $c.Text -like 'Click a folder to list it*') { $hint = $c } }
$foldersHead = (Get $f '_foldersHead').psobject.BaseObject
V10Check 'item 7: the search box is in the same panel as the folder tree' ($sbox.Parent.Parent -eq $tree.Parent)
V10Check 'item 7: it is above the folder tree' ((ScreenRect $sbox).Bottom -le (ScreenRect $tree).Top)
V10Check 'item 7: the folder hint is gone; the Folders caption is above the search' ($hint -eq $null -and $foldersHead -ne $null -and (ScreenRect $sbox).Top -ge (ScreenRect $foldersHead).Bottom)
V10Check 'item 7: and directly above the tree (under 20 px between)' (((ScreenRect $tree).Top - (ScreenRect $sbox).Bottom) -lt 20)
$nav = (Get $f '_tabs').psobject.BaseObject
$hasSearch = $false; foreach ($c in $nav.Controls) { if ($c.GetType().Name -eq 'SearchBox') { $hasSearch = $true } }
V10Check 'item 7: the left nav holds no search box' (-not $hasSearch)
$n0 = $libGrid.Rows.Count
$sbox.Text = 'Bushy'; Pump 900
V10Check 'item 7: typing in the moved box still filters the library' ($libGrid.Rows.Count -gt 0 -and $libGrid.Rows.Count -lt $n0)
$sbox.Text = ''; Pump 900
V10Check 'item 7: clearing it brings the rows back' ($libGrid.Rows.Count -eq $n0)
# --- item 5: Add project / Remove from list are the lowest buttons of the scripts panel, under Rescan Workshop folder
$rescan = FindButton $f 'Rescan Workshop folder'; $addP = FindButtonStarts $f 'Add project'; $rem = FindButton $f 'Remove from list'; $upT = FindButton $f 'Update titles from Workshop'
V10Check 'item 5: the buttons exist and are visible' ($rescan -ne $null -and $addP -ne $null -and $rem -ne $null -and $rescan.Visible -and $addP.Visible)
V10Check 'item 5: Add project is under Rescan Workshop folder' ((ScreenRect $addP).Top -ge (ScreenRect $rescan).Bottom)
V10Check 'item 5: Remove from list is on the same row, also under it' ((ScreenRect $rem).Top -ge (ScreenRect $rescan).Bottom -and [Math]::Abs((ScreenRect $rem).Top - (ScreenRect $addP).Top) -le 2)
V10Check 'item 5: Update titles stays above Rescan' ((ScreenRect $upT).Bottom -le (ScreenRect $rescan).Top)
$rightPanel = $addP.Parent.Parent
V10Check 'item 5: nothing sits below them in the panel' ((Lowest $rightPanel) -eq (ScreenRect $addP.Parent).Bottom)
# --- item 1: the gap between the lowest control of a head and the table
$libHead = (Get $f '_libHead').psobject.BaseObject
V10Check 'item 1: Library head (no script selected): gap >= 12 px' (((ScreenRect $libGrid).Top - (Lowest $libHead)) -ge 12)
Shot $f '72-library-search-above-tree-buttons-at-bottom'
$f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null; Pump 800
$updAll = FindButtonStarts $libHead 'Update all selected'
V10Check 'item 1: Library head with the script buttons: gap >= 12 px below the buttons' ((GapPx $updAll $libGrid) -ge 12)
Write-Host ("  library gap with script buttons: " + (GapPx $updAll $libGrid) + " px")
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 600

# --- item 4: Duplicates tab = library families, only those with copies
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject
$fams = FieldRaw $f '_dupFams'
V10Check 'item 4: some families are listed' ($fams.Count -gt 0)
$allOk = $true; $baseSet = @{}; $copySet = @{}; $exactSet = @{}
foreach ($fm in $fams) { $hasCopy = $false; foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Part' -or $k -eq 'Docked') { $hasCopy = $true }
  if ($k -eq 'Exact' -or $k -eq 'Near') { $hasCopy = $true; $copySet[$r.E.Path] = 1; if ($k -eq 'Exact') { $exactSet[$r.E.Path] = 1 } }; if ($k -eq 'Baseline') { $baseSet[$r.E.Path] = 1 } }; if (-not $hasCopy) { $allOk = $false } }
V10Check 'item 4: every listed family holds an exact or near copy (v12: or a part / docked)' $allOk
$heads = 0; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily') { $heads++ } }
V10Check 'item 4: one family row per family (the same rows as the Library table)' ($heads -eq $fams.Count)
$dupPanel = (Get $f '_dupPanel').psobject.BaseObject
foreach ($cn in 'Blueprint', 'Folder', 'Blocks', 'vs baseline', 'Changed', 'Duplicate', 'Why') { $has = $false; foreach ($c in $dg.Columns) { if ($c.HeaderText -eq $cn) { $has = $true } }; V10Check ("item 4: column " + $cn) $has }
$selAll = FindButton $dupPanel 'Select all duplicates'; $selFam = FindButton $dupPanel 'Select duplicates in this family'
V10Check 'item 4: both select buttons exist' ($selAll -ne $null -and $selFam -ne $null)
V10Check 'item 1: Duplicates tab: gap >= 12 px between the buttons and the table (was ~1 px)' ((GapPx $selAll $dg) -ge 12)
Write-Host ("  duplicates gap: " + (GapPx $selAll $dg) + " px")
Shot $f '73-duplicates-families'
$selAll.PerformClick(); Pump 500
$ticked = FieldRaw $f '_dupTicked'
V10Check 'item 4: Select all duplicates selects every copy' ($ticked.Count -eq $copySet.Count)
$bad = $false; foreach ($p in $ticked) { if ($baseSet.ContainsKey($p) -and -not $copySet.ContainsKey($p)) { $bad = $true } }
V10Check 'item 4: no baseline is selected' (-not $bad)
$tc = $dg.Columns['tick'].Index; $okHead = $true
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { if ($dg.Rows[$i].Tag -ne $null -and $dg.Rows[$i].Tag.GetType().Name -eq 'DupFamily' -and @($dg.Rows[$i].Tag.Duplicates).Count -gt 0 -and [string]$dg.Rows[$i].Cells[$tc].Value -ne 'Checked') { $okHead = $false } }
V10Check 'item 4: every family box shows all selected' $okHead
Shot $f '74-duplicates-select-all'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 400
V10Check 'item 4: Select none clears' ((FieldRaw $f '_dupTicked').Count -eq 0)
# one family: the highlighted row's family only
$row1 = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and ($t.Kind.ToString() -eq 'Exact' -or $t.Kind.ToString() -eq 'Near')) { $row1 = $i; break } }
$dg.CurrentCell = $dg.Rows[$row1].Cells['name']; Pump 300
$myFam = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.E.Path -eq $dg.Rows[$row1].Tag.E.Path) { $myFam = $fm } } }
$expect = 0; foreach ($r in $myFam.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Exact' -or $k -eq 'Near') { $expect++ } }
$selFam.PerformClick(); Pump 500
V10Check ('item 4: Select duplicates in this family selects that family only (' + $expect + ' of ' + $copySet.Count + ')') ((FieldRaw $f '_dupTicked').Count -eq $expect)
Shot $f '75-duplicates-select-in-family'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
# a near match under another name sits in the baseline's family, with the why
$nearRow = $null; $nearFam = $null
foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Kind.ToString() -eq 'Near' -and $r.Why -like '*own family:*') { $nearRow = $r; $nearFam = $fm } } }
if ($nearRow -ne $null) {
  V10Check 'item 4: a near match with another family name is listed under the baseline family' ($nearRow.E.Family -ne $nearFam.Name -and $nearRow.Family -eq $nearFam.Name)
  for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupFamily' -and $t.Name -eq $nearFam.Name) { $dg.FirstDisplayedScrollingRowIndex = $i; break } }
  Pump 500; Shot $f '76-duplicates-near-under-baseline-family'
} else { Write-Host '  (no near match across family names in this sandbox)' }
# the baseline cannot be selected by a click on its box
$bi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.Kind.ToString() -eq 'Baseline') { $bi = $i; break } }
GridClick $dg $tc $bi 10; Pump 300
V10Check 'item 4: a click on the baseline row selects nothing' ((FieldRaw $f '_dupTicked').Count -eq 0)

# --- item 1 on the other tabs
Call $f 'ShowTab' @('proj'); Pump 1200
$projP = (Get $f '_projPanel').psobject.BaseObject; $pg = (Get $f '_projGrid').psobject.BaseObject
V10Check 'item 1: Projections tab: gap >= 12 px' ((GapPx (FindButton $projP 'Select none') $pg) -ge 12)
Write-Host ("  projections gap: " + (GapPx (FindButton $projP 'Select none') $pg) + " px")
Shot $f '77-projections-gap'
Call $f 'ShowTab' @('hist'); Pump 2500
$histP = (Get $f '_histPanel').psobject.BaseObject; $hg = (Get $f '_histGrid').psobject.BaseObject
V10Check 'item 1: History tab: gap >= 12 px' ((GapPx (FindButton $histP 'Refresh') $hg) -ge 12)
Write-Host ("  history gap: " + (GapPx (FindButton $histP 'Refresh') $hg) + " px")
Shot $f '78-history-gap'
Call $f 'ShowTab' @('lib'); Pump 500
if ($w9001 -ne $null) {
  $src = (SInv $gf.GetMethod('ForWorkshop') @($w9001))
  $res = (SInv $gf.GetMethod('Find') @((FieldRaw $f 'Entries'), $src, $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $res)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $dgrid = (Get $d '_g').psobject.BaseObject
  V10Check 'item 1: Find blueprints dialog: gap >= 12 px' ((GapPx (FindButton $d 'Select none') $dgrid) -ge 12)
  Write-Host ("  find dialog gap: " + (GapPx (FindButton $d 'Select none') $dgrid) + " px")
  Shot $d '79-find-blueprints-gap'
  $d.Close(); $d.Dispose(); Pump 300
}

# --- item 3: several rows in the library table
V10Check 'item 3: the table allows several rows (full-row, multi-select)' ($libGrid.MultiSelect -and $libGrid.SelectionMode.ToString() -eq 'FullRowSelect')
$idx = @(); for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $idx += $i } }
$libGrid.ClearSelection()
$libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[2]].Selected = $true     # Ctrl-click: two apart
Pump 300
$sel = (Call $f 'SelectedEntries' @())
V10Check 'item 3: Ctrl-click style selection of two rows' ($sel.Count -eq 2)
V10Check 'item 3: the subtitle says how many are selected' ((Get $f '_libSub').Text -like '*2 selected*')
$libGrid.ClearSelection(); for ($k = $idx[1]; $k -le $idx[1] + 3 -and $k -lt $libGrid.Rows.Count; $k++) { $libGrid.Rows[$k].Selected = $true }   # Shift-range, header rows inside it
Pump 300
$sel = (Call $f 'SelectedEntries' @())
V10Check 'item 3: Shift-range selection: each blueprint once, family rows expand to their versions' ($sel.Count -ge 2 -and (@($sel | ForEach-Object { $_.Path } | Select-Object -Unique)).Count -eq $sel.Count)
$libGrid.Focus() | Out-Null; $libGrid.ClearSelection(); $libGrid.CurrentCell = $libGrid.Rows[$idx[0]].Cells['name']
$ka = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'A, Control')
$arr = New-Object 'object[]' 1; $arr[0] = $ka.psobject.BaseObject
$handled = $libGrid.GetType().GetMethod('ProcessDataGridViewKey', $BF).Invoke($libGrid, $arr)
Pump 400
V10Check 'item 3: Ctrl+A selects every row' ($handled -and $libGrid.SelectedRows.Count -eq $libGrid.Rows.Count)
$sel = (Call $f 'SelectedEntries' @())
$vis = 0; foreach ($i in $idx) { $vis++ }
V10Check 'item 3: Ctrl+A stands for every blueprint listed' ($sel.Count -eq $vis)
# the row menu acts on the selection
$ms = $libGrid.ContextMenuStrip
$ce = New-Object System.ComponentModel.CancelEventArgs; $arr = New-Object 'object[]' 1; $arr[0] = $ce.psobject.BaseObject
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
function MenuItem($text) { foreach ($it in $ms.Items) { if ($it.Text -like $text) { return $it } }; $null }
V10Check 'item 3: menu with several selected: Update / Snapshot / Delete name the count' ((MenuItem 'Update scripts*selected)') -ne $null -and (MenuItem 'Snapshot now (*selected)') -ne $null -and (MenuItem ('Kill' + [char]0x2026 + '*selected)')) -ne $null)
V10Check 'item 3: single-blueprint actions are hidden' (-not (MenuItem 'Open details').Available -and -not (MenuItem 'Move to folder*').Available -and -not (MenuItem 'Assign script*').Available)
$libGrid.CurrentCell = $libGrid.Rows[$idx[1]].Cells['name']; $libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[1]].Selected = $true; Pump 300
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
V10Check 'item 3: exactly two selected: Compare the two selected' ((MenuItem 'Compare the two selected*') -ne $null -and (MenuItem 'Compare the two selected*').Available)
$libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.CurrentCell = $libGrid.Rows[$idx[0]].Cells['name']; Pump 300
$ms.GetType().GetMethod('OnOpening', $BF).Invoke($ms, $arr) | Out-Null
V10Check 'item 3: one selected: the full menu' ((MenuItem 'Open details').Available -and (MenuItem 'Move to folder*').Available -and (MenuItem 'Compare with*').Available)
$libGrid.ClearSelection(); $libGrid.Rows[$idx[0]].Selected = $true; $libGrid.Rows[$idx[1]].Selected = $true; $libGrid.Rows[$idx[2]].Selected = $true; Pump 500
Shot $f '80-library-multi-select'
# the check box column and the script filter still work with several rows selected
$f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null; Pump 900
$tcl = $libGrid.Columns['tick'].Index; $brow = -1; for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) { if ($libGrid.Rows[$i].Tag -ne $null -and $libGrid.Rows[$i].Tag.GetType().Name -eq 'BpEntry') { $brow = $i; break } }
V10Check 'item 3: the script filter still lists blueprints' ($brow -ge 0 -and $libGrid.Columns['tick'].Visible)
$before = [string]$libGrid.Rows[$brow].Cells[$tcl].Value
GridClick $libGrid $tcl $brow 10; Pump 300
V10Check 'item 3: the check box column still toggles a row' ([string]$libGrid.Rows[$brow].Cells[$tcl].Value -ne $before)
GridClick $libGrid $tcl $brow 10; Pump 300
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 600

# --- item 6: Remove from list for a Workshop script
$items = (Get $f '_scripts').psobject.BaseObject
$wi = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi = $i; break } }
V10Check 'item 6: the Workshop script is in the list' ($wi -ge 0)
$items.SelectedIndex = $wi; Pump 400
V10Check 'item 6: Remove from list is enabled for a Workshop script' $rem.Enabled
$cnt0 = $items.Items.Count
$S = Get $f 'S'
AutoAnswer 'Remove from list' 'OK'
$rem.PerformClick(); Pump 600
$wi2 = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi2 = $i } }
V10Check 'item 6: the Workshop script left the list' ($wi2 -eq -1 -and $items.Items.Count -lt $cnt0)
V10Check 'item 6: it is remembered in settings (HiddenWorkshop)' ($S.IsWorkshopHidden('9001') -and ((Get-Content "$App\data\settings.json" -Raw) -match 'HiddenWorkshop'))
V10Check 'item 6: the Workshop folder and the scripts still exist' ($wsAll.Scripts.Count -ge 1)
Shot $f '81-workshop-script-removed-from-list'
Call $f 'ShowHiddenWorkshop' @(); Pump 600
$wi3 = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Ws -ne $null -and $it.Ws.Id -eq '9001') { $wi3 = $i } }
V10Check 'item 6: Tools > Show hidden Workshop scripts brings it back' ($wi3 -ge 0 -and -not $S.IsWorkshopHidden('9001'))
# a Remove from list on a local project is unchanged: it asks, Cancel keeps it
$li = -1; for ($i = 0; $i -lt $items.Items.Count; $i++) { $it = $items.Items[$i]; if ($it.Code -eq 'FS') { $li = $i; break } }
$items.SelectedIndex = $li; Pump 300
AutoAnswer 'Remove from list' 'Cancel'
$projN = $S.Projects.Count
$rem.PerformClick(); Pump 600
V10Check 'item 6: a local project: Cancel keeps it' ($S.Projects.Count -eq $projN)

# ============ v11: family by grid identity in both tables, older versions, multi-select in Duplicates / Projections, hint above the buttons ============
function V11Check($name, [bool]$ok) { if (-not $ok) { throw "v11 check failed: $name" }; Write-Host "ok  $name" }
function CtrlA($grid) {
  $grid.Focus() | Out-Null
  $ka = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'A, Control'); $a1 = New-Object 'object[]' 1; $a1[0] = $ka.psobject.BaseObject
  $grid.GetType().GetMethod('ProcessDataGridViewKey', $BF).Invoke($grid, $a1)
}
function OpenMenu($grid) { $m = $grid.ContextMenuStrip; $ce = New-Object System.ComponentModel.CancelEventArgs; $a2 = New-Object 'object[]' 1; $a2[0] = $ce.psobject.BaseObject; $m.GetType().GetMethod('OnOpening', $BF).Invoke($m, $a2) | Out-Null; $m }
function MenuHas($m, $text) { foreach ($it in $m.Items) { if ($it.Text -like $text) { return $true } }; $false }
Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 500
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 500

# --- C3: the hint is above the find / Workshop buttons
$hintL = (Get $f '_scriptsHint').psobject.BaseObject
$findG = FindButtonStarts $f 'Find blueprints using it'; $findA = FindButtonStarts $f 'Find blueprints for all Workshop'; $updT = FindButton $f 'Update titles from Workshop'
V11Check 'C3: the hint is above Find blueprints using it' ($hintL.Visible -and (ScreenRect $hintL).Bottom -le (ScreenRect $findG).Top)
V11Check 'C3: and above Find blueprints for all Workshop scripts and Update titles' ((ScreenRect $hintL).Bottom -le (ScreenRect $findA).Top -and (ScreenRect $hintL).Bottom -le (ScreenRect $updT).Top)
V11Check 'C3: nothing sits between Find for all Workshop scripts and Update titles any more (under 16 px)' (((ScreenRect $updT).Top - (ScreenRect $findA).Bottom) -lt 16)
Shot $f '82-scripts-hint-above-buttons'

# --- B: a grid identified in another family sits in that family in BOTH tables
$place = FieldRaw $f 'FamPlace'
$moved = @(); foreach ($pl in $place.Values) { if ($pl.ByGrid) { $moved += $pl } }
V11Check 'B: some blueprints sit in a family by grid identity (copies under other names)' ($moved.Count -gt 0)
$mv = $moved[0]
Write-Host ("  moved: " + $moved.Count + "; e.g. '" + $mv.E.Name + "' (own family '" + $mv.Own + "') sits in '" + $mv.Family + "'")
V11Check 'B: its original name is not changed' ($mv.E.Name -ne $mv.Family -and $mv.Note -like '*grid identity*')
$cur = $null; $found = $null; $foundRow = -1; $heads = 0
for ($i = 0; $i -lt $libGrid.Rows.Count; $i++) {
  $t = $libGrid.Rows[$i].Tag
  if ($t -ne $null -and $t.GetType().Name -eq 'FamRow') { $cur = $t.Family; $heads++ }
  elseif ($t -ne $null -and $t.GetType().Name -eq 'BpEntry' -and $t.Path -eq $mv.E.Path) { $found = $cur; $foundRow = $i }
}
V11Check 'B: Library table: the blueprint is listed under that family' ($foundRow -ge 0 -and $found -eq $mv.Family)
V11Check 'B: Library table: the name cell still shows the original name' ([string]$libGrid.Rows[$foundRow].Cells['name'].Value -like ('*' + $mv.E.Name))
V11Check 'B: Library table: the status says it was grouped by grid, with its own family' ([string]$libGrid.Rows[$foundRow].Cells['status'].Value -like '*by grid (own: *')
V11Check 'B: Library table: the name cell has the note as tooltip' ([string]$libGrid.Rows[$foundRow].Cells['name'].ToolTipText -like '*grid identity*')
$subFam = [int]([regex]::Match((Get $f '_libSub').Text, 'in (\d+) famil').Groups[1].Value)
V11Check 'B: Library table: the family count in the subtitle is the number of family rows' ($subFam -eq $heads)
$libGrid.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $foundRow - 3); Pump 400
$libGrid.ClearSelection(); $libGrid.Rows[$foundRow].Selected = $true; Pump 300
Shot $f '83-library-family-by-grid-identity'
$libGrid.ClearSelection()
Call $f 'ShowTab' @('dup'); Pump 1500
$dg = (Get $f '_dupGrid').psobject.BaseObject; $dupPanel = (Get $f '_dupPanel').psobject.BaseObject
$fams = FieldRaw $f '_dupFams'
$dupRow = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.E.Path -eq $mv.E.Path) { $dupRow = $r } } }
V11Check 'B: Duplicates tab: the same blueprint is listed, in the same family as the Library table' ($dupRow -ne $null -and $dupRow.Family -eq $found)
V11Check 'B: Duplicates tab: its why says it was grouped by grid identity' ($dupRow.Why -like '*grouped by grid identity*own family: *')
$sameAll = $true; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Companion) { continue }   # v12b: the full blueprint listed alongside a docked one stays in its own family
  $pl = $place[$r.E.Path]; if ($pl -eq $null -or $pl.Family -ne $r.Family) { $sameAll = $false } } }
V11Check 'B: every Duplicates row sits in the family the Library resolution gives it' $sameAll

# --- C2: older versions
$oldRows = @(); $keptOk = $true
foreach ($fm in $fams) { $nw = $fm.Newest.Path; foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Older') { $oldRows += $r; if ($r.E.Path -eq $nw -or $r.E.Canonical) { $keptOk = $false } } } }
V11Check 'C2: the sandbox has plain older versions in the families listed' ($oldRows.Count -gt 0)
V11Check 'C2: an older version is never the family newest or a canonical one' $keptOk
$oi = -1; for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.Kind.ToString() -eq 'Older') { $oi = $i; break } }
V11Check 'C2: the older row says "Older version" with a why' ([string]$dg.Rows[$oi].Cells['dup'].Value -eq 'Older version' -and [string]$dg.Rows[$oi].Cells['why'].Value -like 'older than*')
$dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $oi - 4); Pump 400
Shot $f '84-duplicates-older-versions-grey'
$tc = $dg.Columns['tick'].Index
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
GridClick $dg $tc $oi 10; Pump 300
V11Check 'C2: an older version can be selected with its check box' ((FieldRaw $f '_dupTicked').Contains($dg.Rows[$oi].Tag.E.Path))
GridClick $dg $tc $oi 10; Pump 300
V11Check 'C2: and cleared again' ((FieldRaw $f '_dupTicked').Count -eq 0)
$copyN = 0; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { $k = $r.Kind.ToString(); if ($k -eq 'Exact' -or $k -eq 'Near') { $copyN++ } } }
(FindButton $dupPanel 'Select all duplicates').PerformClick(); Pump 400
V11Check 'C2: Select all duplicates does not select older versions' ((FieldRaw $f '_dupTicked').Count -eq $copyN)
$olderBtn = FindButton $dupPanel 'Also select older versions'
V11Check 'C2: the button "Also select older versions" exists and is enabled' ($olderBtn -ne $null -and $olderBtn.Enabled)
V11Check 'C2: Duplicates head: gap >= 12 px with the extra button' ((GapPx $olderBtn $dg) -ge 12)
$olderBtn.PerformClick(); Pump 500
$tk = FieldRaw $f '_dupTicked'; Write-Host ("  group rows: " + (@($wg.Rows | % { $_.E.Name + $(if ($_.CanSelect) { '[sel]' } else { '' }) }) -join ', '))
V11Check ('C2: Also select older versions adds every older version (' + $copyN + ' + ' + $oldRows.Count + ')') ($tk.Count -eq $copyN + $oldRows.Count)
$protectedSel = $false; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if (($r.Kind.ToString() -eq 'Baseline' -or $r.E.Path -eq $fm.Newest.Path -or $r.E.Canonical) -and $tk.Contains($r.E.Path)) { $protectedSel = $true } } }
V11Check 'C2: never the baseline, the family newest or a canonical version' (-not $protectedSel)
$del = Call $f 'DupDeletable' @(,$tk)
V11Check 'C2: Kill would act on exactly the selected ones (snapshot first is the same path as before)' ($del.Count -eq $tk.Count)
$delBtn = FindButtonStarts $dupPanel 'Kill selected'
V11Check 'C2: the delete button counts them' ($delBtn.Text -like ('*(' + $tk.Count + ')*'))
Shot $f '85-duplicates-also-select-older-versions'
(FindButton $dupPanel 'Select none').PerformClick(); Pump 300
$bln = $null; foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Kind.ToString() -eq 'Baseline' -and $r.Why -like '*newer version*') { $bln = $r } } }
if ($bln -ne $null) { V11Check 'C2: a baseline that is not the family newest says so (not plain "newest (kept)")' ($bln.Why -like 'newest of its*(kept)*' -and $bln.Why -notlike 'newest (kept)') } else { Write-Host '  (no baseline with a newer plain version in this sandbox)' }

# --- C1: multi-select in the Duplicates table
V11Check 'C1: Duplicates table allows several rows (full-row, multi-select)' ($dg.MultiSelect -and $dg.SelectionMode.ToString() -eq 'FullRowSelect')
$sel3 = @(); for ($i = 0; $i -lt $dg.Rows.Count -and $sel3.Count -lt 3; $i++) { $t = $dg.Rows[$i].Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.CanSelect) { $sel3 += $i } }
$dg.ClearSelection(); foreach ($i in $sel3) { $dg.Rows[$i].Selected = $true }; $dg.CurrentCell = $dg.Rows[$sel3[0]].Cells['name']; foreach ($i in $sel3) { $dg.Rows[$i].Selected = $true }; Pump 400
V11Check 'C1: Ctrl-click style selection of three rows' ($dg.SelectedRows.Count -eq 3)
V11Check 'C1: the title says how many are highlighted' ((Get $f '_dupTitle').Text -like '*3 highlighted*')
$hi = Call $f 'DupHighlighted' @($true)
V11Check 'C1: the highlighted rows stand for three blueprints' ($hi.Count -eq 3)
$m = OpenMenu $dg
V11Check 'C1: the right-click menu names the count' ((MenuHas $m 'Select the highlighted (3)') -and (MenuHas $m 'Kill the highlighted (3)*'))
$sp = New-Object System.Windows.Forms.KeyEventArgs ([System.Windows.Forms.Keys]'Space'); $a3 = New-Object 'object[]' 1; $a3[0] = $sp.psobject.BaseObject
$dg.GetType().GetMethod('OnKeyDown', $BF).Invoke($dg, $a3) | Out-Null; Pump 300
V11Check 'C1: Space selects the three highlighted' ((FieldRaw $f '_dupTicked').Count -eq 3)
Shot $f '86-duplicates-multi-select'
$dg.GetType().GetMethod('OnKeyDown', $BF).Invoke($dg, $a3) | Out-Null; Pump 300
V11Check 'C1: Space again clears them' ((FieldRaw $f '_dupTicked').Count -eq 0)
$handled = CtrlA $dg; Pump 400
V11Check 'C1: Ctrl+A highlights every row' ($handled -and $dg.SelectedRows.Count -eq $dg.Rows.Count)
$hiAll = Call $f 'DupHighlighted' @($true)
$selSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.CanSelect) { [void]$selSet.Add([string]$r.E.Path) } } }
foreach ($pp in $core.GetType('SEBlueprintOrganizer.Core.PossibleCopies').GetMethod('AllSelectable').Invoke($null, @(, (FieldRaw $f '_possible')))) { [void]$selSet.Add([string]$pp) }   # v13: selectable Possible copies rows, counted once
$rootN = 0
$roots = FieldRaw $f '_rootDups'
if ($roots -ne $null) { foreach ($g in $roots) { if ($g -eq $null -or $g.Older -eq $null) { continue }; foreach ($r in $g.Older) { if ($r -ne $null -and $r.E -ne $null -and $r.E.Path) { if ($selSet.Add([string]$r.E.Path)) { $rootN++ } } } } }   # v18: Ctrl+A highlights these possible-duplicate rows too
$hiSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($p in $hiAll) { if ($p) { [void]$hiSet.Add([string]$p) } }
$extra = 0; foreach ($p in $hiSet) { if (-not $selSet.Contains($p)) { $extra++ } }
$missing = 0; foreach ($p in $selSet) { if (-not $hiSet.Contains($p)) { $missing++ } }
$baseHit = $false
foreach ($fm in $fams) { foreach ($r in $fm.Rows) { if ($r.Kind.ToString() -eq 'Baseline' -and -not $r.CanSelect -and $hiSet.Contains([string]$r.E.Path) -and -not $selSet.Contains([string]$r.E.Path)) { $baseHit = $true } } }
Write-Host ("  highlighted " + $hiSet.Count + ", selectable " + $selSet.Count + ", possible groups " + @(FieldRaw $f '_possible').Count + ", new possible-duplicate paths " + $rootN)
V11Check 'C1: Ctrl+A then stands for every duplicate, older version, selectable possible copy and possible duplicate, never a baseline' ($extra -eq 0 -and $missing -eq 0 -and -not $baseHit)
$dg.ClearSelection(); $dg.CurrentCell = $dg.Rows[$sel3[0]].Cells['name']; Pump 200
# a click on a check box still toggles that one row only
GridClick $dg $tc $sel3[1] 10; Pump 300
V11Check 'C1: the check box column still toggles one row' ((FieldRaw $f '_dupTicked').Count -eq 1)
GridClick $dg $tc $sel3[1] 10; Pump 300

# --- C1: multi-select in the Projections table
Call $f 'ShowTab' @('proj'); Pump 1200
$projP = (Get $f '_projPanel').psobject.BaseObject; $pg = (Get $f '_projGrid').psobject.BaseObject
V11Check 'C1: Projections table allows several rows (full-row, multi-select)' ($pg.MultiSelect -and $pg.SelectionMode.ToString() -eq 'FullRowSelect')
$handled = CtrlA $pg; Pump 300
V11Check 'C1: Projections: Ctrl+A highlights every row' ($handled -and $pg.SelectedRows.Count -eq $pg.Rows.Count)
$m = OpenMenu $pg
V11Check 'C1: Projections: the right-click menu acts on the highlighted' ((MenuHas $m 'Select the highlighted (*') -and (MenuHas $m 'Clear nested projections in the highlighted (*'))
Shot $f '87-projections-multi-select'
Call $f 'ShowTab' @('lib'); Pump 500

# v12b: remove the Abort copies an earlier run left in the sandbox (they are copies of the full turret and would become its "whole")
$sbLocal0 = [Environment]::ExpandEnvironmentVariables((Get $s 'BlueprintsDir'))
if ((Test-Path (Join-Path $sbLocal0 'AbortShot')) -and ((Resolve-Path $sbLocal0).Path -like "$env:TEMP\*")) { Remove-Item (Join-Path $sbLocal0 'AbortShot') -Recurse -Force; Call $f 'RefreshIndex' @(); Pump 4000 }

# ============ v12: subgrid parts, search on Duplicates / History / Projections, abort, Cancel on every dialog (prepared, not run this round) ============
function V12Check($name, [bool]$ok) { if (-not $ok) { throw "v12 check failed: $name" }; Write-Host "ok  $name" }

# --- 1: subgrid part in the Duplicates tab
Call $f 'ShowTab' @('dup'); Pump 1200
$dg = (Get $f '_dupGrid').psobject.BaseObject
$partRows = @($dg.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' -and $_.Tag.Kind.ToString() -eq 'Part' })
V12Check 'v12: the Duplicates tab has a "Part of" row (the newer hinge part)' ($partRows.Count -ge 1)
V12Check 'v12: the part row says "Part of Turret 4 railgun"' (@($partRows | ? { $_.Cells['dup'].Value -eq 'Part of Turret 4 railgun' }).Count -ge 1)
V12Check 'v12: the part row says "only the subgrid of ..." in Why' (@($partRows | ? { $_.Cells['why'].Value -like 'only the subgrid*1 of 3 grids*' }).Count -ge 1)
V12Check 'v12: the part is not selectable' (@($partRows | ? { $_.Tag.CanSelect }).Count -eq 0)
$fullRow = @($dg.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' -and $_.Tag.E.Name -eq 'Turret 4 railgun' })
V12Check 'v12: the full (older) turret is the baseline' ($fullRow.Count -ge 1 -and $fullRow[0].Tag.Kind.ToString() -eq 'Baseline')
Shot $f '88-duplicates-part-of-full-turret'

# --- 2: search boxes on Duplicates, History, Projections
$dupPanel = (Get $f '_dupPanel').psobject.BaseObject
$ds = (Get $f '_dupSearch').psobject.BaseObject
V12Check 'v12: Duplicates tab has the shared SearchBox' ($ds -ne $null -and $ds.GetType().Name -eq 'SearchBox')
$rowsBefore = $dg.Rows.Count
$ds.Text = 'turret'; Pump 800
V12Check 'v12: Duplicates search narrows the rows' ($dg.Rows.Count -lt $rowsBefore)
V12Check 'v12: the ✕ shows while there is text' ($ds.ClearVisible)
Shot $f '89-duplicates-search'
$ds.ClearAndFocus(); Pump 800
V12Check 'v12: the ✕ clears the search and all rows are back' ($dg.Rows.Count -eq $rowsBefore)
Call $f 'ShowTab' @('hist'); Call $f 'LoadHistory' @(); Pump 1500
$hs = (Get $f '_histSearch').psobject.BaseObject; $hg = (Get $f '_histGrid').psobject.BaseObject
V12Check 'v12: History tab has the shared SearchBox' ($hs -ne $null -and $hs.GetType().Name -eq 'SearchBox')
$hb = $hg.Rows.Count; $hs.Text = 'delete'; Pump 800
V12Check 'v12: History search (action text) narrows the rows' ($hg.Rows.Count -le $hb)
Shot $f '90-history-search'
$hs.ClearAndFocus(); Pump 600
Call $f 'ShowTab' @('proj'); Pump 1000
$ps = (Get $f '_projSearch').psobject.BaseObject
V12Check 'v12: Projections search box is the shared SearchBox' ($ps.GetType().Name -eq 'SearchBox')

# --- abort: the button is in the status strip and hidden while no batch runs
$ab = (Get $f '_abortBtn').psobject.BaseObject
V12Check 'v12: an Abort button exists and is hidden while no batch runs' ($ab -ne $null -and -not $ab.Available)

# --- Cancel on every dialog that offers actions
$dialogs = @()
$dialogs += [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.CleanupAdviceDialog'), $BF, $null, @([Activator]::CreateInstance($core.GetType('SEBlueprintOrganizer.Core.CleanupAdvice'))), $null)
$audit = $exe.GetType('SEBlueprintOrganizer.DialogAudit')
foreach ($d in $dialogs) {
  $prob = $audit.GetMethod('Problem', $BF).Invoke($null, @($d.psobject.BaseObject))
  V12Check ('v12: Clean up first? dialog has a Cancel button and Esc/✕ = Cancel' + $(if ($prob) { " ($prob)" } else { '' })) ($prob -eq $null)
  $bs = @(ButtonsOf $d.psobject.BaseObject | % { $_.Text })
  V12Check 'v12: Clean up first? dialog buttons: Cancel, Clean up first, Continue anyway' (($bs -contains 'Cancel') -and ($bs -contains 'Clean up first') -and ($bs -contains 'Continue anyway'))
  $d.psobject.BaseObject.StartPosition = 'Manual'; $d.psobject.BaseObject.Location = New-Object System.Drawing.Point -20000, 100
  $d.psobject.BaseObject.Show(); Pump 400
  Shot $d.psobject.BaseObject '91-cleanup-advice-cancel'
  $d.psobject.BaseObject.Close()
}

# ============ v12b: docked, filters, Abort mid-batch, end summary, Cancel dialogs ============
function DupRows($g) { @($g.Rows | ? { $_.Tag -ne $null -and $_.Tag.GetType().Name -eq 'DupRow' }) }
function AllCtl($c) { foreach ($x in $c.Controls) { $x; AllCtl $x } }   # v15: every control under $c (dialog texts sit in a scrolling area)
function ChipLabels($bar) { @($bar.Controls | ? { $_ -is [System.Windows.Forms.Label] -and $_.AccessibleName -like 'Filter *' }) }
function GapCheck($name, $head, $grid) {
  # HeadLayout is internal, so measure on screen: the top of the table minus the lowest visible control in the head
  $gap = (ScreenRect $grid.psobject.BaseObject).Top - (Lowest $head.psobject.BaseObject)
  V12Check ("v12b: $name head gap is at least 12 px (was $gap)") ($gap -ge 12)
}

# --- docked
Call $f 'ShowTab' @('dup'); Pump 1200
$dg = (Get $f '_dupGrid').psobject.BaseObject
$docked = @(DupRows $dg | ? { $_.Tag.Kind.ToString() -eq 'Docked' })
V12Check 'v12b: the Duplicates tab has a "Docked in" row (Tiny miner)' (@($docked | ? { $_.Cells['dup'].Value -eq 'Docked in Big base carrier' }).Count -ge 1)
V12Check 'v12b: the docked row is not selectable' (@($docked | ? { $_.Tag.CanSelect }).Count -eq 0)
$comp = @(DupRows $dg | ? { $_.Tag.Companion -and $_.Tag.E.Name -eq 'Big base carrier' })
V12Check 'v12b: the full blueprint (Big base carrier) is listed alongside the docked one' ($comp.Count -ge 1)
$turretPart = @(DupRows $dg | ? { $_.Tag.Kind.ToString() -eq 'Part' -and $_.Tag.E.Name -eq 'Turret 4 railgun hinge part' })
V12Check 'v12b: the same-family hinge part is still "Part of Turret 4 railgun"' (@($turretPart | ? { $_.Cells['dup'].Value -eq 'Part of Turret 4 railgun' }).Count -ge 1)
if ($docked.Count -ge 1) { $dg.FirstDisplayedScrollingRowIndex = [Math]::Max(0, $docked[0].Index - 1); Pump 600 }   # show the docked row and its full blueprint in the shot
Shot $f '92-duplicates-docked-in-with-full-blueprint'

# --- filters on Duplicates
$fb = (Get $f '_dupFilterBar').psobject.BaseObject
$fbtn = $fb.Button
$bar = $fbtn.Parent
$ds = (Get $f '_dupSearch').psobject.BaseObject
V12Check 'v12b: Duplicates has a "Filters…" button right after the search box' ($fbtn.Text -eq 'Filters…' -and $bar.Controls.IndexOf($fbtn) -eq $bar.Controls.IndexOf($ds) + 1)
$all = $dg.Rows.Count
$flt = (Get $f '_dupFilters').psobject.BaseObject
$flt.Type.Selected.Add('docked in') | Out-Null
$fb.Refresh(); Pump 800
$chips = @(ChipLabels $bar)
V12Check 'v12b: the active filter shows as a removable label "Type: docked in"' ($chips.Count -eq 1 -and $chips[0].Text -like 'Type: docked in*')
$rows = @(DupRows $dg)
V12Check 'v12b: the type filter "docked in" shows the docked row' (@($rows | ? { $_.Tag.Kind.ToString() -eq 'Docked' }).Count -ge 1)
V12Check 'v12b: the type filter "docked in" hides parts and duplicates' (@($rows | ? { $_.Tag.Kind.ToString() -eq 'Part' -or $_.Tag.Kind.ToString() -eq 'Near' -or $_.Tag.Kind.ToString() -eq 'Exact' }).Count -eq 0)
V12Check 'v12b: the full blueprint stays next to the docked row under the filter' (@($rows | ? { $_.Tag.Companion }).Count -ge 1)
GapCheck 'Duplicates (filter label)' $bar.Parent $dg
Shot $f '93-duplicates-filter-docked-label'
$ds.Text = 'turret'; Pump 900
V12Check 'v12b: search "turret" plus filter "docked in" shows nothing (they combine)' (@(DupRows $dg).Count -eq 0)
Shot $f '94-duplicates-filter-and-search'
$ds.ClearAndFocus(); Pump 800
$chips[0].GetType().GetMethod('OnClick', $BF).Invoke($chips[0], @([EventArgs]::Empty)) | Out-Null
Pump 800
V12Check 'v12b: clicking the label removes the filter and all rows are back' ($dg.Rows.Count -eq $all -and @(ChipLabels $bar).Count -eq 0)
$fb.GetType().GetMethod('ShowDropDown', $BF).Invoke($fb, @()) | Out-Null
Pump 600
$drop = $fb.GetType().GetField('_drop', $BF).GetValue($fb)
Shot $drop '95-duplicates-filters-dropdown'
$drop.Close(); Pump 300

# --- filters on History and Projections
Call $f 'ShowTab' @('hist'); Call $f 'LoadHistory' @(); Pump 1500
$hfb = (Get $f '_histFilterBar').psobject.BaseObject
$hbar = $hfb.Button.Parent
$hs = (Get $f '_histSearch').psobject.BaseObject
$hg = (Get $f '_histGrid').psobject.BaseObject
V12Check 'v12b: History has a "Filters…" button right after the search box' ($hbar.Controls.IndexOf($hfb.Button) -eq $hbar.Controls.IndexOf($hs) + 1)
$hf = (Get $f '_histFilters').psobject.BaseObject
$hbefore = $hg.Rows.Count
$hf.Action.Selected.Add('delete') | Out-Null
$hfb.Refresh(); Pump 800
V12Check 'v12b: History action filter "delete" shows a label and only delete snapshots' (@(ChipLabels $hbar).Count -eq 1 -and $hg.Rows.Count -le $hbefore -and @($hg.Rows | ? { $_.Tag -ne $null -and $_.Tag.Trigger -notmatch 'delete' }).Count -eq 0)
GapCheck 'History (filter label)' $hbar.Parent $hg
Shot $f '96-history-filter-action-delete'
$hf.Clear(); $hfb.Refresh(); Pump 500

Call $f 'ShowTab' @('proj'); Pump 1200
$pfb = (Get $f '_projFilterBar').psobject.BaseObject
$pbar = $pfb.Button.Parent
$ps = (Get $f '_projSearch').psobject.BaseObject
V12Check 'v12b: Projections has a "Filters…" button right after the search box' ($pbar.Controls.IndexOf($pfb.Button) -eq $pbar.Controls.IndexOf($ps) + 1)
$pfb.GetType().GetMethod('ShowDropDown', $BF).Invoke($pfb, @()) | Out-Null
Pump 600
$pdrop = $pfb.GetType().GetField('_drop', $BF).GetValue($pfb)
Shot $pdrop '97-projections-filters-dropdown'
$pdrop.Close(); Pump 300

# --- Abort mid-batch and the end summary (sandbox only)
$env:BPO_NO_PROMPT = '1'; $env:BPO_BATCH_DELAY_MS = '2500'
$abortBps = @()
foreach ($n in 'Abort shot 1', 'Abort shot 2', 'Abort shot 3') {
  $d = Join-Path $sbLocal "AbortShot\$n"
  if (Test-Path $d) { Remove-Item $d -Recurse -Force }
  Copy-Item (Join-Path $sbLocal 'TurretTest\Turret 4 railgun') $d -Recurse
  $abortBps += $d
}
Call $f 'RefreshIndex' @(); Pump 5000
$list = New-Object System.Collections.Generic.List[SEBlueprintOrganizer.Core.BpEntry]
foreach ($e in (FieldRaw $f 'Entries')) { if ($e.RelPath -like 'AbortShot/*') { $list.Add($e) } }
V12Check 'v12b: three sandbox blueprints for the abort shot' ($list.Count -eq 3)
Call $f 'ShowTab' @('dup'); Pump 800
Call $f 'DeleteBlueprints' @(, $list)
$ab = (Get $f '_abortBtn').psobject.BaseObject
$t0 = [DateTime]::Now
while (-not $ab.Available -and ([DateTime]::Now - $t0).TotalSeconds -lt 10) { Pump 200 }
V12Check 'v12b: the Abort button is shown while the batch delete runs' ($ab.Available)
Pump 1500
$status = (Get $f '_status').psobject.BaseObject
V12Check ('v12b/v13: the status shows the progress "Killing n of m" (' + $status.Text + ')') ($status.Text -match 'Killing \d of \d')
Shot $f '98-abort-button-mid-batch-delete'
$ab.PerformClick(); Pump 300
V12Check 'v12b: after Abort the button says it is stopping' ($ab.Text -like 'Stopping*')
$t0 = [DateTime]::Now
while ($ab.Available -and ([DateTime]::Now - $t0).TotalSeconds -lt 30) { Pump 300 }
Pump 800
$sum = @([System.Windows.Forms.Application]::OpenForms | ? { $_.GetType().Name -eq 'BatchSummaryDialog' })
V12Check 'v12b: the end summary is shown' ($sum.Count -ge 1)
$left = @($abortBps | ? { Test-Path $_ }).Count
V12Check ("v12b: the batch stopped after the current blueprint (left: $left of 3)") ($left -ge 1 -and $left -lt 3)
if ($sum.Count -ge 1) {
  $txt = (@(AllCtl $sum[0] | ? { $_ -is [System.Windows.Forms.Label] }) | % { $_.Text }) -join ' '   # v15: the text sits in a scrolling area
  V12Check ('v12b: the summary says "Stopped after k of 3: … not started" (' + ($txt -replace '\s+', ' ') + ')') ($txt -match 'Stopped after \d of 3:.*not started')
  $sum[0].Location = New-Object System.Drawing.Point -20000, 100
  Shot $sum[0] '99-end-summary-stopped'
  $sum[0].Close()
}
Remove-Item Env:\BPO_BATCH_DELAY_MS
foreach ($d in $abortBps) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }   # sandbox only: don't leave turret copies behind
if (Test-Path (Join-Path $sbLocal 'AbortShot')) { Remove-Item (Join-Path $sbLocal 'AbortShot') -Recurse -Force }
Call $f 'RefreshIndex' @(); Pump 4000

# --- Cancel dialogs
function ShotDialog($d, $name, $expect, [bool]$destructive = $false) {
  $d = $d.psobject.BaseObject
  $prob = $audit.GetMethod('Check', $BF).Invoke($null, @('', $d, $destructive, $false)).Problem   # destructive: Cancel may be the default
  V12Check ("v12b: $name has a Cancel button and Esc/✕ = Cancel" + $(if ($prob) { " ($prob)" } else { '' })) ($prob -eq $null)
  $bs = @(ButtonsOf $d | % { $_.Text })
  foreach ($x in $expect) { V12Check "v12b: $name has the button '$x'" ($bs -contains $x) }
  $d.StartPosition = 'Manual'; $d.Location = New-Object System.Drawing.Point -20000, 100
  $d.Show(); Pump 400
  Shot $d $name
  $d.Close(); Pump 200
}
$mk = $exe.GetType('SEBlueprintOrganizer.ChoiceDialog').GetConstructors($BF)[0]
$pairT = [System.Collections.Generic.KeyValuePair[string, System.Windows.Forms.DialogResult]]
$acts = [Array]::CreateInstance($pairT, 1)
$acts.SetValue((New-Object $pairT ('Snapshot and delete', [System.Windows.Forms.DialogResult]::Yes)), 0)
$cd1 = $mk.Invoke(@('Snapshot and delete?', "Snapshot and delete 3 blueprints?`n`nEach one is snapshotted to .history first.", $true, $acts))
ShotDialog $cd1 '100-choice-dialog-destructive-cancel-default' @('Cancel', 'Snapshot and delete') $true
$acts2 = [Array]::CreateInstance($pairT, 2)
$acts2.SetValue((New-Object $pairT ('Replace', [System.Windows.Forms.DialogResult]::Yes)), 0)
$acts2.SetValue((New-Object $pairT ('Leave those PBs out', [System.Windows.Forms.DialogResult]::No)), 1)
$cd2 = $mk.Invoke(@('Replace tags?', 'Some PBs carry another project''s tag.', $false, $acts2))
ShotDialog $cd2 '101-choice-dialog-three-choices' @('Cancel', 'Replace', 'Leave those PBs out')

# ============ v13: copies / possible copies rows, Add to column, Add to family and Mark as copies dialogs (border), Kill confirm, recycle bin in History, head-row gaps ============
function V13Check($name, [bool]$ok) { if (-not $ok) { throw "v13 check failed: $name" }; Write-Host "ok  $name" }
function NewEntryList { , [Activator]::CreateInstance([Collections.Generic.List[object]].GetGenericTypeDefinition().MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry'))) }
$tpl = [IO.File]::ReadAllText((Join-Path $sbLocal 'Near\Rover\bp.sbc'))
$k = 0
foreach ($nm in 'Warthog', 'Warthog II', 'Warthog III', 'Warthog IV') {
  $k++
  $dir = Join-Path $sbLocal "Possible\$nm"; New-Item -ItemType Directory -Force $dir | Out-Null
  $x = [regex]::Replace($tpl, '<EntityId>(\d+)</EntityId>', { param($m) '<EntityId>' + ([long]$m.Groups[1].Value + 900000 * $k) + '</EntityId>' })
  $x = [regex]::Replace($x, '<Min x="(\d+)"', { param($m) '<Min x="' + ([int]$m.Groups[1].Value + 100 * $k) + '"' })
  [IO.File]::WriteAllText("$dir\bp.sbc", $x, (New-Object Text.UTF8Encoding $false)); Start-Sleep -Milliseconds 60
}
[IO.File]::WriteAllText((Join-Path $sbLocal 'Possible\Warthog\bpo-notes.json'), '{"userFamily":"Warthog line"}', (New-Object Text.UTF8Encoding $false))
Call $f 'RefreshIndex' @(); Pump 5000
Call $f 'ShowTab' @('dup'); Pump 800
$t0 = [DateTime]::Now; while (@(FieldRaw $f '_possible').Count -eq 0 -and ([DateTime]::Now - $t0).TotalSeconds -lt 30) { Pump 300 }
$poss = FieldRaw $f '_possible'
$wg = $null; foreach ($g in $poss) { foreach ($r in $g.Rows) { if ($r.E.Name -eq 'Warthog IV') { $wg = $g } } }
V13Check ('possible copies: the Warthog group is listed (' + @($poss).Count + ' groups)') ($wg -ne $null)
$dg = Get $f '_dupGrid'
V13Check 'Duplicates: the check box column is headed "Select"' ($dg.Columns['tick'].HeaderText -eq 'Select')
V13Check 'Duplicates: the "Add to" column sits just before Why' ($dg.Columns['addto'] -ne $null -and $dg.Columns['addto'].DisplayIndex -lt $dg.Columns['why'].DisplayIndex -and $dg.Columns['addto'].DisplayIndex -gt $dg.Columns['dup'].DisplayIndex)
$hdr = -1; $rowsW = @{}
for ($i = 0; $i -lt $dg.Rows.Count; $i++) { $t = $dg.Rows[$i].Tag; if ($t -eq $null) { continue }; $tn = $t.GetType().Name
  if ($tn -eq 'SuggestGroup' -and [object]::ReferenceEquals($t.G, $wg)) { $hdr = $i }
  if ($tn -eq 'SuggestRow' -and $t.E.Name -like 'Warthog*' -and $hdr -ge 0) { $rowsW[$t.E.Name] = $i } }
V13Check ('possible copies: header row and 4 rows in the grid (' + $rowsW.Count + ')') ($hdr -ge 0 -and $rowsW.Count -eq 4)
$cIV = $dg.Rows[$rowsW['Warthog IV']].Tag.R; $cW = $dg.Rows[$rowsW['Warthog']].Tag.R; $cII = $dg.Rows[$rowsW['Warthog II']].Tag.R
V13Check 'possible copies: the newest full blueprint (Warthog IV) and the family member (Warthog) cannot be selected; the others can' (-not $cIV.CanSelect -and -not $cW.CanSelect -and $cII.CanSelect -and $dg.Rows[$rowsW['Warthog III']].Tag.R.CanSelect)
$cell = $dg.Rows[$rowsW['Warthog II']].Cells['addto']
V13Check ('Add to: a dropdown cell whose default is the best family (' + $cell.Value + ')') ($cell -is [System.Windows.Forms.DataGridViewComboBoxCell] -and [string]$cell.Value -like 'Warthog line * %')
$dg.FirstDisplayedScrollingRowIndex = $hdr; Pump 300
$bmA = New-Object System.Drawing.Bitmap $dg.Width, $dg.Height; $dg.DrawToBitmap($bmA, (New-Object System.Drawing.Rectangle 0, 0, $dg.Width, $dg.Height))
$rcA = $dg.GetCellDisplayRectangle($cell.ColumnIndex, $cell.RowIndex, $false); $light = 0
foreach ($dx in 3, 6, 13, 15) { foreach ($dy in 4, 15) { $px = $bmA.GetPixel($rcA.Right - 18 + $dx, $rcA.Top + $dy); if ($px.GetBrightness() -gt 0.6) { $light++ } } }; $bmA.Dispose()
V13Check ('Add to: the drop-down button is dark on the dark theme (' + $light + ' light points)') ($rcA.Width -gt 0 -and $light -eq 0)
V13Check 'Add to: New family... and Keep separate are offered' (@($cell.Items) -contains ('New family' + [char]0x2026) -and @($cell.Items) -contains 'Keep separate')
$dg.FirstDisplayedScrollingRowIndex = $hdr; Pump 300
(FieldRaw $f '_dupTicked').Clear(); Call $f 'RefreshDupTicks' @()
$hr = $dg.GetCellDisplayRectangle($dg.Columns['tick'].Index, $hdr, $false)
$hit = $dg.HitTest($hr.X + 10, $hr.Y + 5); Write-Host ("  header row " + $hdr + ", hit row " + $hit.RowIndex + " col " + $hit.ColumnIndex + ", rect " + $hr)
$meH = New-Object System.Windows.Forms.MouseEventArgs ([System.Windows.Forms.MouseButtons]::Left), 1, 10, 5, 0; $eaH = New-Object System.Windows.Forms.DataGridViewCellMouseEventArgs $dg.Columns['tick'].Index, $hdr, 10, 5, $meH; $arrH = New-Object 'object[]' 1; $arrH[0] = $eaH.psobject.BaseObject; [System.Windows.Forms.DataGridView].GetMethod('OnCellMouseClick', $BF).Invoke($dg.psobject.BaseObject, $arrH) | Out-Null; Pump 400   # the header row's box, by row index
$tk = FieldRaw $f '_dupTicked'; Write-Host ("  group rows: " + (@($wg.Rows | % { $_.E.Name + $(if ($_.CanSelect) { '[sel]' } else { '' }) }) -join ', '))
V13Check ('group header box: selects the selectable rows only (' + $tk.Count + ')') ($tk.Count -eq @($wg.Selectable).Count -and $tk.Count -ge 2 -and $tk.Contains($cII.E.Path) -and -not $tk.Contains($cIV.E.Path) -and -not $tk.Contains($cW.E.Path))
V13Check 'group header box: shows all selected' ([string]$dg.Rows[$hdr].Cells['tick'].Value -eq 'Checked')
$dupPanel = Get $f '_dupPanel'
$kill = FindButtonStarts $dupPanel 'Kill selected'
V13Check ('the Kill button counts them (' + $kill.Text + ')') ($kill -ne $null -and $kill.Text -like ('*(' + $tk.Count + ')*'))
Shot $f '110-possible-copies-rows-selected'
$tk.Clear(); Call $f 'RefreshDupTicks' @()
$pa = FindButton $dupPanel 'Select all possible copies'
$pa.PerformClick(); Pump 300
$expect = $core.GetType('SEBlueprintOrganizer.Core.PossibleCopies').GetMethod('AllSelectable').Invoke($null, @(, $poss)).Count
V13Check ("Select all possible copies selects every selectable row ($expect)") ((FieldRaw $f '_dupTicked').Count -eq $expect -and $expect -ge 2 -and -not (FieldRaw $f '_dupTicked').Contains($cIV.E.Path))
Shot $f '111-select-all-possible-copies'
(FieldRaw $f '_dupTicked').Clear(); Call $f 'RefreshDupTicks' @()
$dg.CurrentCell = $cell; Pump 100
$began = $dg.BeginEdit($true); Pump 300
$ec = $dg.EditingControl
V13Check 'Add to: the cell opens a dark dropdown editor (a list, nothing to type in)' ($began -and $ec -is [System.Windows.Forms.ComboBox] -and $ec.DropDownStyle -eq 'DropDownList' -and $ec.BackColor.ToArgb() -ne [System.Drawing.Color]::White.ToArgb())
Shot $f '112-add-to-dropdown-editing'
$dg.EndEdit() | Out-Null; $dg.CurrentCell = $dg.Rows[$hdr].Cells['name']; Pump 200
$frameT = $exe.GetType('SEBlueprintOrganizer.ComboFrame'); $themeT = $exe.GetType('SEBlueprintOrganizer.Theme')
$lineMember = $themeT.GetMember('BtnLine', $BF)[0]; $line = if ($lineMember -is [Reflection.FieldInfo]) { $lineMember.GetValue($null) } else { $lineMember.GetValue($null, $null) }
$names = New-Object 'System.Collections.Generic.List[string]'; $names.Add('Warthog line'); $names.Add('Pike line')
$wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
function ScreenShot($d, $name) { $b = New-Object System.Drawing.Bitmap $d.Width, $d.Height; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($d.Location, [System.Drawing.Point]::Empty, $d.Size); $g.Dispose(); $b.Save((Join-Path $Out "$name.png")); Write-Host "shot $name"; return $b }
function BorderHits($b, $fx, $y) { $n = 0; foreach ($xx in 40, 120, 240, 360) { $px = $b.GetPixel($fx + $xx, $y); if ([Math]::Abs($px.R - $line.R) -lt 24 -and [Math]::Abs($px.G - $line.G) -lt 24 -and [Math]::Abs($px.B - $line.B) -lt 24) { $n++ } }; $n }
function ComboDialogShot($title, $ok, $field, $name) {
  $ma = New-Object 'object[]' 8; $ma[6] = $null; $ma[7] = 0; $ma[0] = [string]$title; $ma[1] = 'Add 2 blueprints to one family: related but different builds you want to keep.'; $ma[2] = $names.psobject.BaseObject; $ma[3] = 'Warthog'; $ma[4] = [string]$ok; $ma[5] = [string]$field
  $md = $ft.GetMethod('MergeDialog', $BF).Invoke($null, $ma)
  $probs = $frameT.GetMethod('Problems').Invoke($null, @($md))
  V13Check ("$title dialog: the editable combo is framed and nothing covers the frame" + $(if ($probs.Count) { ' (' + ($probs -join '; ') + ')' } else { '' })) ($probs.Count -eq 0)
  (NA $md) | Out-Null   # off-screen; DrawToBitmap prints the frame border (ComboFrame handles WM_PRINT)
  $md.Show(); Pump 700
  $fr = $null; foreach ($c in $md.Controls) { if ($c.GetType().Name -eq 'ComboFrame') { $fr = $c } }
  $top = $fr.PointToScreen([System.Drawing.Point]::Empty)
  $fx = $top.X - $md.Location.X; $y = $top.Y - $md.Location.Y - 1   # the border row is 1 px above the frame's client area
  Shot $md $name | Out-Null; $b = New-Object System.Drawing.Bitmap $md.Width, $md.Height; $md.DrawToBitmap($b, (New-Object System.Drawing.Rectangle 0, 0, $md.Width, $md.Height)); $fx = $top.X - $md.PointToScreen([System.Drawing.Point]::Empty).X + ($md.Width - $md.ClientSize.Width) / 2; $y = $top.Y - $md.PointToScreen([System.Drawing.Point]::Empty).Y + ($md.Height - $md.ClientSize.Height - ($md.Width - $md.ClientSize.Width) / 2) - 1; $hits = BorderHits $b $fx $y; $b.Dispose()
  V13Check ("$title dialog: the combo's top border is drawn across its width ($hits of 4 points)") ($hits -eq 4)
  $md.Close(); $md.Dispose(); Pump 200
}
ComboDialogShot 'Add to family' 'Add to family' 'Family (pick one or type a new name):' '113-add-to-family-dialog'
ComboDialogShot 'Mark as copies of' 'Mark as copies' 'Copies group (pick one or type a new name):' '114-mark-as-copies-dialog'
$oldNp = [Environment]::GetEnvironmentVariable('BPO_NO_PROMPT'); [Environment]::SetEnvironmentVariable('BPO_NO_PROMPT', $null)
$script:killText = $null
$tm = New-Object System.Windows.Forms.Timer; $tm.Interval = 300
$tm.add_Tick({ foreach ($of in @([System.Windows.Forms.Application]::OpenForms)) { if ($of.GetType().Name -eq 'ChoiceDialog') { $tm.Stop(); $of.Location = New-Object System.Drawing.Point -20000, 100; [System.Windows.Forms.Application]::DoEvents()
  $script:killText = (@(ButtonsOf $of | % { $_.Text }) -join '|') + '##' + ((@(AllCtl $of | ? { $_ -is [System.Windows.Forms.Label] }) | % { $_.Text }) -join ' ')
  Shot $of '115-kill-confirm' | Out-Null
  (ButtonsOf $of | ? { $_.Text -eq 'Cancel' } | Select -First 1).PerformClick() } } })
$kl = NewEntryList
foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq 'Warthog III') { $kl.Add($e.psobject.BaseObject) } }
$tm.Start(); Call $f 'DeleteBlueprints' @(, $kl); $tm.Stop(); Pump 500
$kt = [string]$script:killText
V13Check ("Kill confirm: the button says Kill and the text says the files are deleted (" + (($kt -replace '\s+', ' ') + '').Substring(0, [Math]::Min(170, $kt.Length)) + ")") ($kt -match '(^|\|)Kill(\||#)' -and $kt -match "Kill 1 blueprint\? They'll be deleted" -and $kt -match 'recycle bin')
V13Check 'Kill confirm: Cancel kills nothing' (Test-Path (Join-Path $sbLocal 'Possible\Warthog III\bp.sbc'))
[Environment]::SetEnvironmentVariable('BPO_NO_PROMPT', '1')
Call $f 'DeleteBlueprints' @(, $kl); $t0 = [DateTime]::Now
while ((Test-Path (Join-Path $sbLocal 'Possible\Warthog III')) -and ([DateTime]::Now - $t0).TotalSeconds -lt 30) { Pump 300 }
Pump 1500; foreach ($of in @([System.Windows.Forms.Application]::OpenForms)) { if ($of.GetType().Name -eq 'BatchSummaryDialog') { $of.Close() } }
[Environment]::SetEnvironmentVariable('BPO_NO_PROMPT', $oldNp)
V13Check 'Kill: the sandbox blueprint is gone and is in .history\.bin' (-not (Test-Path (Join-Path $sbLocal 'Possible\Warthog III')) -and @(Get-ChildItem (Join-Path (Split-Path $sbLocal) '.history\.bin') -Filter *.json -EA SilentlyContinue).Count -ge 1)
Call $f 'ShowTab' @('hist'); Pump 2500
$hc = Get $f '_histFamily'
$bi = -1; for ($i = 0; $i -lt $hc.Items.Count; $i++) { if ([string]$hc.Items[$i] -like 'Recycle bin (*') { $bi = $i } }
V13Check ('History: the family list offers "Recycle bin (n)" (' + $(if ($bi -ge 0) { $hc.Items[$bi] } else { 'missing' }) + ')') ($bi -ge 0)
Shot $f '116-history-all'
$hc.SelectedIndex = $bi; Pump 2500
$hg = Get $f '_histGrid'
$binRows = @($hg.Rows | ? { $_.Tag -ne $null })
V13Check ('History: the recycle bin view lists only killed blueprints with their purge date (' + $binRows.Count + ' rows)') ($binRows.Count -ge 1 -and @($binRows | ? { -not $_.Tag.InBin }).Count -eq 0 -and @($binRows | ? { [string]$_.Cells['trigger'].Value -like 'Killed (recycle bin, purged after 20*' }).Count -eq $binRows.Count)
V13Check 'History: Warthog III is in the recycle bin' (@($binRows | ? { [string]$_.Cells['bp'].Value -like '*Warthog III*' }).Count -ge 1)
Shot $f '117-history-recycle-bin'
$hc.SelectedIndex = 0; Pump 1500
$sz = $f.Size; $loc = $f.Location
$bad = $audit.GetMethod('HeadRowCheck', $BF).Invoke($null, @($f))
$f.Size = $sz; $f.Location = $loc; Pump 500
V13Check "head rows (Duplicates, History, Projections; wide and narrow; with filter labels): 8 px gaps, 0 break the rule ($bad)" ($bad -eq 0)
Call $f 'ShowTab' @('dup'); Pump 1500; Shot $f '118-duplicates-head-row'

# ---- v13: Update scripts dialog: blueprint picker (all selected), one tab per tagged PB, mouse wheel on the tabs, editable Result
$udCtor = $exe.GetType('SEBlueprintOrganizer.UpdateDialog').GetConstructors() | Where-Object { $_.GetParameters()[2].ParameterType.Name -like 'List*' } | Select-Object -First 1
# a sandbox blueprint with two FS PBs (a copy of Bushy whose FS PB is cloned as "Nav [FS]") so the PB tabs show
$twin = "$sbLocal\Ships\Twin FS"; CopyBp "$sbLocal\Ships\Bushy" $twin; Remove-Item "$twin\bp.sbcB5" -Force -ErrorAction SilentlyContinue
$tx = New-Object System.Xml.XmlDocument; $tx.PreserveWhitespace = $true; $tx.Load("$twin\bp.sbc")
$fsPb = @($tx.SelectNodes("//*[local-name()='MyObjectBuilder_CubeBlock']") | Where-Object { $cn = $_.SelectSingleNode("*[local-name()='CustomName']"); $cn -ne $null -and $cn.InnerText -match '\[FS\]' }) | Select-Object -First 1
if ($fsPb -ne $null) {
  $cl2 = $fsPb.CloneNode($true); $cl2.SelectSingleNode("*[local-name()='CustomName']").InnerText = 'Nav [FS]'
  $eid = $cl2.SelectSingleNode("*[local-name()='EntityId']"); if ($eid -ne $null) { $eid.InnerText = '9' + $eid.InnerText.Substring(1) }
  $mn = $cl2.SelectSingleNode("*[local-name()='Min']"); if ($mn -ne $null -and $mn.Attributes['x'] -ne $null) { $mn.Attributes['x'].Value = [string]([int]$mn.Attributes['x'].Value + 97) }
  [void]$fsPb.ParentNode.InsertAfter($cl2, $fsPb); $tx.Save("$twin\bp.sbc")
}
$parse = $core.GetType('SEBlueprintOrganizer.Core.BlueprintIndex').GetMethods() | Where-Object { $_.Name -eq 'Parse' -and $_.IsStatic -and $_.GetParameters().Count -eq 1 } | Select-Object -First 1
$tw = $parse.Invoke($null, @($twin)); $tw.RelPath = 'Ships/Twin FS'; $tw.Codes = New-Object 'System.Collections.Generic.List[string]'; $tw.Codes.Add('FS')
$udList = [Activator]::CreateInstance(([Collections.Generic.List[object]]).GetGenericTypeDefinition().MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry')))
$udList.Add($tw); foreach ($e in $fsAll) { if ($e.Path -ne $tw.Path) { $udList.Add($e) } }
$ud = $udCtor.Invoke(@($f, $udList, $null)); (NA $ud) | Out-Null; $ud.Show($f); Pump 5000
$pk = FieldRaw $ud '_picker'; $udOk = FieldRaw $ud '_ok'; $udTabs = FieldRaw $ud '_tabs'; $mg = FieldRaw $ud '_merge'
V13Check ('Update dialog: the picker lists every blueprint with a Select box, all selected (' + $pk.Rows.Count + ')') ($pk.Rows.Count -eq $udList.Count -and $pk.Columns['tick'].HeaderText -eq 'Select' -and @($pk.Rows | Where-Object { $_.Cells['tick'].Value -ne $true }).Count -eq 0)
V13Check ('Update dialog: the update button counts the selected blueprints (' + $udOk.Text + ')') ($udOk.Enabled -and $udOk.Text -match ('^Snapshot and update ' + $udList.Count + ' blueprints'))
Shot $ud '120-update-picker'
# a blueprint with two or more tagged PBs gets tabs; find one
$multi = -1
for ($i = 0; $i -lt $pk.Rows.Count -and $multi -lt 0; $i++) { $pk.CurrentCell = $pk.Rows[$i].Cells['bp']; Pump 4000; if ($udTabs.Visible) { $multi = $i } }
if ($multi -ge 0) {
  V13Check ('Update dialog: one tab per tagged PB, titled "<PB> [CODE] (n filled)" (' + ($udTabs.Titles -join ' | ') + ')') (@($udTabs.Titles | Where-Object { $_ -match '\[\w+\].*\(\d+ filled' }).Count -eq $udTabs.Titles.Count -and $udTabs.Titles.Count -ge 2)
  $s0 = $udTabs.SelectedIndex
  $wheel = $udTabs.GetType().GetMethod('OnMouseWheel', $BF)
  $wheel.Invoke($udTabs, [object[]]@([System.Windows.Forms.MouseEventArgs]::new([System.Windows.Forms.MouseButtons]::None, 0, 10, 10, -120))); Pump 300
  V13Check 'Update dialog: the mouse wheel over the tabs moves to the next tab' ($udTabs.SelectedIndex -eq $s0 + 1)
  $wheel.Invoke($udTabs, [object[]]@([System.Windows.Forms.MouseEventArgs]::new([System.Windows.Forms.MouseButtons]::None, 0, 10, 10, 120))); Pump 300
  V13Check 'Update dialog: and back to the previous tab' ($udTabs.SelectedIndex -eq $s0)
  $ord = @($mg.Rows | Where-Object { $_.Tag -ne $null } | ForEach-Object { $_.Tag.Ordinal } | Select-Object -Unique)
  V13Check ('Update dialog: a tab shows only its own PB''s rows (' + ($ord -join ',') + ')') ($ord.Count -eq 1)
  Shot $ud '121-update-pb-tabs'
  $oldW = $ud.Width; $ud.Width = 700; Pump 500
  $tw0 = 0; foreach ($tt in $udTabs.Titles) { $tw0 += [System.Windows.Forms.TextRenderer]::MeasureText($tt, $udTabs.Font).Width + 24 + 8 }
  V13Check ('Update dialog: narrow window: the arrow buttons show exactly when the tabs do not fit (' + $udTabs.Width + ' px for ' + $tw0 + ' px of tabs, overflow ' + $udTabs.Overflow + ')') ($udTabs.Overflow -eq ($tw0 - 8 -gt $udTabs.Width))
  Shot $ud '122-update-tabs-overflow'
  $ud.Width = $oldW; Pump 500
} else { Write-Host '  (no sandbox blueprint in this update has two tagged PBs: tab checks skipped)' }
# edit a numeric value: invalid blocks the update, a number is highlighted, putting the planned value back removes the edit
$numRow = @($mg.Rows | Where-Object { $_.Tag -ne $null -and $_.Tag.Default -match '^-?\d+(\.\d+)?$' }) | Select-Object -First 1
if ($numRow -ne $null) {
  $dirShown = $ud.GetType().GetField('_shownDir', $BF).GetValue($ud)
  $numRow.Cells['res'].Value = 'fast'; Pump 300
  $udEd = FieldRaw $ud 'Edits'; $udInv = $udEd.Invalid([string[]]@($udList | ForEach-Object { $_.Path })).Count
  V13Check ('Update dialog: a word where the default is a number is marked invalid and blocks the update (' + $numRow.Tag.Key + ' default ' + $numRow.Tag.Default + ', cell ' + $numRow.Cells['res'].Value + ', invalid ' + $udInv + ', edits ' + $udEd.Count($dirShown) + ', button enabled ' + $udOk.Enabled + ')') (-not $udOk.Enabled -and $udInv -eq 1)
  V13Check 'Update dialog: the blocked update button looks disabled (no accent background)' ($udOk.BackColor.ToArgb() -ne [System.Drawing.ColorTranslator]::FromHtml('#4da3ff').ToArgb())
  $mg.FirstDisplayedScrollingRowIndex = $numRow.Index; Pump 200
  Shot $ud '123-update-invalid-edit'
  $numRow.Cells['res'].Value = '12345'; Pump 300
  V13Check 'Update dialog: a valid number is kept as an edit and the update is possible' ($udOk.Enabled -and (FieldRaw $ud 'Edits').IsEdited($dirShown, $numRow.Tag))
  $mg.CurrentCell = $numRow.Cells['res']; Pump 200
  Shot $ud '124-update-edited-value'
  $ud.GetType().GetMethod('SetResult', $BF).Invoke($ud, [object[]]@($numRow.psobject.BaseObject, [string]$numRow.Tag.Value)); Pump 300
  V13Check 'Update dialog: putting the planned value back removes the edit (right-click Use current / Use default)' (-not (FieldRaw $ud 'Edits').IsEdited($dirShown, $numRow.Tag))
} else { Write-Host '  (no numeric Custom Data key in the preview: edit checks skipped)' }
$boolRow = @($mg.Rows | Where-Object { $_.Tag -ne $null -and $_.Tag.Default -match '^(true|false)$' }) | Select-Object -First 1
if ($boolRow -ne $null) { V13Check 'Update dialog: a true / false key is a dark drop-down (true, false)' ($boolRow.Cells['res'] -is [System.Windows.Forms.DataGridViewComboBoxCell] -and @($boolRow.Cells['res'].Items).Count -eq 2 -and @($boolRow.Cells['res'].Items | ForEach-Object { ([string]$_).ToLowerInvariant() }) -contains 'true' -and @($boolRow.Cells['res'].Items | ForEach-Object { ([string]$_).ToLowerInvariant() }) -contains 'false') }
# leave one blueprint out
if ($pk.Rows.Count -ge 2) {
  $ud.GetType().GetMethod('ToggleBlueprint', $BF).Invoke($ud, [object[]]@([int]1)); Pump 300
  V13Check ('Update dialog: a blueprint left out is not counted (' + $udOk.Text + ')') ($udOk.Text -match ('^Snapshot and update ' + ($udList.Count - 1) + ' blueprint') -and -not (FieldRaw $ud 'Edits').IsSelected($udList[1].Path))
  Shot $ud '125-update-one-left-out'
}
$ud.Close(); $ud.Dispose(); Pump 300


# ---- v14: Update scripts for untagged PBs (content match), live and projected; nested projections stripped first; projected PBs under their script
function V14Check($name, [bool]$ok) { if (-not $ok) { throw "v14 check failed: $name" }; Write-Host "ok  $name" }
# a copy of Bushy: its FS PB untagged ("Flight computer"), a missile bay projecting the whole ship (main grid copy + a missile with the FS
# program and a nested printer); the main grid copy's FS PB is listed, not selected; the missile's is selected; the nested projection is stripped
$nauD = "$sbLocal\Ships\Nau mini"; CopyBp "$sbLocal\Ships\Bushy" $nauD; Remove-Item "$nauD\bp.sbcB5" -Force -ErrorAction SilentlyContinue
$nx = New-Object System.Xml.XmlDocument; $nx.PreserveWhitespace = $true; $nx.Load("$nauD\bp.sbc")
$xsi = 'http://www.w3.org/2001/XMLSchema-instance'
$mainG = $nx.SelectSingleNode("//*[local-name()='CubeGrids']/*[local-name()='CubeGrid']"); $gns = $mainG.NamespaceURI
$mainName = $mainG.SelectSingleNode("*[local-name()='DisplayName']").InnerText
$fsPb2 = @($nx.SelectNodes("//*[local-name()='MyObjectBuilder_CubeBlock']") | Where-Object { $cn = $_.SelectSingleNode("*[local-name()='CustomName']"); $cn -ne $null -and $cn.InnerText -match '\[FS\]' }) | Select-Object -First 1
function NEl($n, $text) { $e = $nx.CreateElement($n, $gns); if ($text -ne $null) { $e.InnerText = $text }; $e }
function PbCopy($name) { $c = $fsPb2.CloneNode($true); $c.SelectSingleNode("*[local-name()='CustomName']").InnerText = $name; $c }
function ProjGrid($name, $blocks) { $g = NEl 'MyObjectBuilder_CubeGrid'; [void]$g.AppendChild((NEl 'DisplayName' $name)); $cb = NEl 'CubeBlocks'; foreach ($b in $blocks) { [void]$cb.AppendChild($b) }; [void]$g.AppendChild($cb); $g }
function ProjBlock($name, $x, $grids) { $p = $fsPb2.CloneNode($false); [void]$p.SetAttribute('type', $xsi, 'MyObjectBuilder_Projector'); [void]$p.AppendChild((NEl 'SubtypeName' 'LargeProjector')); $mn = NEl 'Min'; $mn.SetAttribute('x', [string]$x); $mn.SetAttribute('y', '5'); $mn.SetAttribute('z', '0'); [void]$p.AppendChild($mn); [void]$p.AppendChild((NEl 'CustomName' $name)); $pg = NEl 'ProjectedGrids'; foreach ($g in $grids) { [void]$pg.AppendChild($g) }; [void]$p.AppendChild($pg); [void]$p.AppendChild((NEl 'KeepProjection' 'true')); $p }
$nauOk = $fsPb2 -ne $null
if ($nauOk) {
  $fsPb2.SelectSingleNode("*[local-name()='CustomName']").InnerText = 'Flight computer'
  $inner = ProjBlock 'Inner printer' 91 @((ProjGrid 'Bomblet' @((PbCopy 'Deep PB'))))
  $bay = ProjBlock 'Missile bay' 93 @((ProjGrid $mainName @((PbCopy 'Flight computer'))), (ProjGrid 'Missile 1' @((PbCopy 'Missile computer'), $inner)))
  [void]$fsPb2.ParentNode.AppendChild($bay); $nx.Save("$nauD\bp.sbc")
  $nm = $parse.Invoke($null, @($nauD)); $nm.RelPath = 'Ships/Nau mini'; $nm.Codes = New-Object 'System.Collections.Generic.List[string]'; $nm.Codes.Add('FS')
  $nmList = [Activator]::CreateInstance(([Collections.Generic.List[object]]).GetGenericTypeDefinition().MakeGenericType($core.GetType('SEBlueprintOrganizer.Core.BpEntry'))); $nmList.Add($nm)
  $ud = $udCtor.Invoke(@($f, $nmList, $null)); (NA $ud) | Out-Null; $ud.Show($f); Pump 7000
  $pbg = FieldRaw $ud '_pbs'; $pbNote = FieldRaw $ud '_pbNote'; $udTabs = FieldRaw $ud '_tabs'; $mg = FieldRaw $ud '_merge'
  $rows = @($pbg.Rows | Where-Object { $_.Tag -ne $null })
  $desc = ($rows | ForEach-Object { [string]$_.Cells['tick'].Value + ' ' + $_.Cells['pb'].Value + ' / ' + $_.Cells['where'].Value + ' / ' + $_.Cells['match'].Value + ' / ' + $_.Cells['note'].Value }) -join ' | '
  $live = $rows | Where-Object { $_.Tag.Name -eq 'Flight computer' -and -not $_.Tag.Projected } | Select-Object -First 1
  $copy = $rows | Where-Object { $_.Tag.Name -eq 'Flight computer' -and $_.Tag.Projected } | Select-Object -First 1
  $mis = $rows | Where-Object { $_.Tag.Name -eq 'Missile computer' } | Select-Object -First 1
  V14Check ('Update dialog: the untagged FS PB is listed and selected, with its reason and % (' + $desc + ')') ($live -ne $null -and $live.Cells['tick'].Value -eq $true -and ([string]$live.Cells['match'].Value) -match '(exact|likely|stamp)')
  V14Check 'Update dialog: the projected missile PB is selected, under FS, "in Projector Missile bay"' ($mis -ne $null -and $mis.Cells['tick'].Value -eq $true -and $mis.Cells['where'].Value -eq 'in Projector Missile bay' -and $mis.Cells['code'].Value -eq 'FS')
  V14Check 'Update dialog: the copy on the projected main grid is listed, not selected, and says why' ($copy -ne $null -and $copy.Cells['tick'].Value -ne $true -and ([string]$copy.Cells['note'].Value) -match 'main grid')
  V14Check 'Update dialog: a PB inside the nested projection is not listed' (@($rows | Where-Object { $_.Tag.Name -eq 'Deep PB' }).Count -eq 0)
  V14Check ('Update dialog: says how many nested projections will be stripped (' + $pbNote.Text + ')') ($pbNote.Text -match 'will strip 1 nested projection')
  V14Check ('Update dialog: no tab per projector (' + ($udTabs.Titles -join ' | ') + ')') (@($udTabs.Titles | Where-Object { $_ -cmatch 'Projector' }).Count -eq 0)
  $projRows = @($mg.Rows | Where-Object { $_.Tag -ne $null -and $_.Tag.Projected })
  if ($udTabs.Visible) { for ($i = 0; $i -lt $udTabs.Titles.Count; $i++) { if ($udTabs.Titles[$i] -match 'in projectors') { $udTabs.SelectedIndex = $i; Pump 400 } }; $projRows = @($mg.Rows | Where-Object { $_.Tag -ne $null -and $_.Tag.Projected }) }
  V14Check ('Update dialog: the projected PB''s Custom Data rows are under the script, labelled in Projector (' + (@($projRows | ForEach-Object { $_.Cells['block'].Value } | Select-Object -Unique) -join ', ') + ')') ($projRows.Count -gt 0 -and @($projRows | Where-Object { ([string]$_.Cells['block'].Value) -notmatch 'in Projector Missile bay$' }).Count -eq 0)
  Shot $ud '126-update-projected-pbs'
  if ($udTabs.Visible) { Shot $ud '127-update-projected-in-script-tab' }
  $ix = $copy.Index
  $ud.GetType().GetMethod('TogglePb', $BF).Invoke($ud, [object[]]@([int]$ix)); Pump 7000
  $copy2 = @($pbg.Rows | Where-Object { $_.Tag -ne $null -and $_.Tag.Name -eq 'Flight computer' -and $_.Tag.Projected }) | Select-Object -First 1
  $edits = FieldRaw $ud 'Edits'
  V14Check ('Update dialog: selecting the main grid copy keeps it selected after the preview is read again (' + $copy2.Cells['note'].Value + ')') ($copy2 -ne $null -and $copy2.Cells['tick'].Value -eq $true -and ([string]$copy2.Cells['note'].Value) -match 'selected by you' -and $edits.HasPbPicks($nauD))
  Shot $ud '128-update-pb-selected-by-you'
  $ud.Close(); $ud.Dispose(); Pump 300
  # Find blueprints: Tag selected only (local projects)
  $fsrc = (SInv $gf.GetMethod('ForProject') @($pusher, $s.Find('FS'), $null))
  $fres = (SInv $gf.GetMethod('Find') @($nmList, $fsrc, $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $fres)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $tagB = FieldRaw $d '_tag'
  V14Check ('Find blueprints: a local project has "Tag selected only" (' + $tagB.Text + ')') ($tagB -ne $null -and $tagB.Visible -and $tagB.Enabled -and $tagB.Text -match '^Tag \d+ PBs? only')
  Shot $d '129-find-blueprints-tag-only'
  $d.Close(); $d.Dispose(); Pump 300
} else { Write-Host '  (no FS PB in the Bushy copy: v14 checks skipped)' }

# ---- v15: resizable dialogs (maximize, minimum size), dark splitters between stacked tables, remembered size / splitters, capped mouse wheel
function V15Check($name, [bool]$ok) { if (-not $ok) { throw "v15 check failed: $name" }; Write-Host "ok  $name" }
$DL = $exe.GetType('SEBlueprintOrganizer.DialogLayout'); $UR = $core.GetType('SEBlueprintOrganizer.Core.UiRules')
# maximized windows stay off-screen too (Form.MaximizedBounds), so the pass never shows anything on the monitor
function MaxOff($d) { [System.Windows.Forms.Form].GetProperty('MaximizedBounds', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($d, (New-Object System.Drawing.Rectangle -20000, 100, 2400, 1400), $null) }
if ($nauOk) {
  $ud = $udCtor.Invoke(@($f, $nmList, $null)); (NA $ud) | Out-Null; $ud.Show($f); Pump 7000
  $pbg = FieldRaw $ud '_pbs'; $mg = FieldRaw $ud '_merge'
  $spTop = $ud.Controls.Find('updateTop', $true)[0]; $spLow = $ud.Controls.Find('updatePbsMerge', $true)[0]
  V15Check ('Update dialog: sizable border, maximize box, minimum size (' + $ud.MinimumSize + ')') ($ud.FormBorderStyle -eq 'Sizable' -and $ud.MaximizeBox -and -not $ud.MinimumSize.IsEmpty)
  V15Check ('Update dialog: two dark 8 px splitters between the three tables (' + $spTop.SplitterWidth + ' px)') ($spTop -ne $null -and $spLow -ne $null -and $spTop.SplitterWidth -eq 8 -and $spLow.SplitterWidth -eq 8 -and $spLow.BackColor.ToArgb() -eq $ud.BackColor.ToArgb())
  $h0p = $pbg.Height; $h0m = $mg.Height; $w0 = $pbg.Width; $size0 = $ud.Size
  $ud.Size = New-Object System.Drawing.Size(($size0.Width + 200), ($size0.Height + 160)); Pump 600
  V15Check ('Update dialog: resizing the window grows the tables (PBs ' + $h0p + ' -> ' + $pbg.Height + ', merge ' + $h0m + ' -> ' + $mg.Height + ', width ' + $w0 + ' -> ' + $pbg.Width + ')') ($pbg.Height -gt $h0p -and $mg.Height -gt $h0m -and $pbg.Width -ge $w0 + 150)
  Shot $ud '130-update-resized'
  $h1m = $mg.Height
  MaxOff $ud; $ud.WindowState = 'Maximized'; Pump 900
  V15Check ('Update dialog: maximized, the tables follow (merge ' + $h1m + ' -> ' + $mg.Height + ')') ($ud.WindowState -eq 'Maximized' -and $mg.Height -gt $h1m)
  Shot $ud '131-update-maximized'
  $ud.WindowState = 'Normal'; Pump 600
  $h2p = $pbg.Height; $h2m = $mg.Height
  $spLow.SplitterDistance = $spLow.SplitterDistance + 120; Pump 400
  V15Check ('Update dialog: dragging the splitter gives the PB list the room (PBs ' + $h2p + ' -> ' + $pbg.Height + ', merge ' + $h2m + ' -> ' + $mg.Height + ')') ($pbg.Height -ge $h2p + 100 -and $mg.Height -le $h2m - 100)
  Shot $ud '132-update-splitter-dragged'
  # capped wheel: one notch on the merge grid scrolls (visible full rows - 1), never more than the Windows setting
  $mgB = $mg.psobject.BaseObject; $pbB = $pbg.psobject.BaseObject
  $vis = [int]$DL.GetMethod('VisibleFullRows').Invoke($null, [object[]]@($mgB)); $lines = [System.Windows.Forms.SystemInformation]::MouseWheelScrollLines
  $step = [int]$UR.GetMethod('WheelStep').Invoke($null, [object[]]@([int]$vis, [int]$lines))
  $first0 = [Math]::Max(0, $mg.FirstDisplayedScrollingRowIndex)
  $onWheel = [System.Windows.Forms.DataGridView].GetMethod('OnMouseWheel', [Reflection.BindingFlags]'NonPublic,Instance')
  $wa = New-Object System.Windows.Forms.HandledMouseEventArgs([System.Windows.Forms.MouseButtons]::None, 0, 20, 60, -120)
  $onWheel.Invoke($mgB, [object[]]@($wa.psobject.BaseObject)); Pump 300
  $want = [Math]::Min($first0 + $step, [Math]::Max(0, $mg.Rows.Count - $vis))
  V15Check ('Wheel: one notch on the merge grid moves ' + $step + ' row(s) with ' + $vis + ' fully visible (Windows ' + $lines + ' lines): first row ' + $first0 + ' -> ' + $mg.FirstDisplayedScrollingRowIndex + ', expected ' + $want + ')') ($wa.Handled -and $mg.FirstDisplayedScrollingRowIndex -eq $want -and $step -le [Math]::Max(1, $vis - 1))
  $spLow.SplitterDistance = 60; Pump 400
  $vis2 = [int]$DL.GetMethod('VisibleFullRows').Invoke($null, [object[]]@($pbB)); $pf = [Math]::Max(0, $pbg.FirstDisplayedScrollingRowIndex)
  $wb = New-Object System.Windows.Forms.HandledMouseEventArgs([System.Windows.Forms.MouseButtons]::None, 0, 20, 30, -120); $onWheel.Invoke($pbB, [object[]]@($wb.psobject.BaseObject)); Pump 300
  V15Check ('Wheel: with ' + $vis2 + ' PB row(s) visible a notch moves at most ' + [Math]::Max(1, $vis2 - 1) + ' (first row ' + $pf + ' -> ' + $pbg.FirstDisplayedScrollingRowIndex + ')') ($pbg.FirstDisplayedScrollingRowIndex - $pf -le [Math]::Max(1, $vis2 - 1))
  Shot $ud '133-update-wheel-small-pb-list'
  $spLow.SplitterDistance = $h2p + 140; Pump 300
  $share = $spLow.Share; $shareTop = $spTop.Share; $sizeK = $ud.Size
  $ud.Close(); $ud.Dispose(); Pump 400
  $ud = $udCtor.Invoke(@($f, $nmList, $null)); (NA $ud) | Out-Null; $ud.Show($f); Pump 7000
  $spLow = $ud.Controls.Find('updatePbsMerge', $true)[0]; $spTop = $ud.Controls.Find('updateTop', $true)[0]
  V15Check ('Update dialog: size and splitters remembered per dialog type (size ' + $sizeK + ' -> ' + $ud.Size + ', splitter ' + $share + ' -> ' + $spLow.Share + ' permille)') ($ud.Size -eq $sizeK -and [Math]::Abs($spLow.Share - $share) -le 15 -and [Math]::Abs($spTop.Share - $shareTop) -le 15)
  $stored = @($s.DialogPlaces | Where-Object { $_.Key -eq 'UpdateDialog' })
  V15Check ('Update dialog: the place is in the sandbox settings (' + $stored.Count + ' entry, ' + @($stored[0].Splits).Count + ' splitters)') ($stored.Count -eq 1 -and @($stored[0].Splits).Count -eq 2)
  $ud.Size = $size0; $ud.Close(); $ud.Dispose(); Pump 300
  # Find blueprints follows maximize too
  $fres2 = (SInv $gf.GetMethod('Find') @($nmList, (SInv $gf.GetMethod('ForProject') @($pusher, $s.Find('FS'), $null)), $projects, 0.3))
  $d = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.FindGridsDialog'), @($f, $fres2)); (NA $d) | Out-Null; $d.Show($f); Pump 1500
  $fg = FieldRaw $d '_g'; $fh = $fg.Height; $fw = $fg.Width
  MaxOff $d; $d.WindowState = 'Maximized'; Pump 800
  V15Check ('Find blueprints: maximized, its table grows (' + $fw + 'x' + $fh + ' -> ' + $fg.Width + 'x' + $fg.Height + ')') ($d.MaximizeBox -and $fg.Height -gt $fh -and $fg.Width -gt $fw)
  Shot $d '134-find-blueprints-maximized'
  $d.WindowState = 'Normal'; $d.Close(); $d.Dispose(); Pump 300
}
# Kill confirm with many names: resizable, at most 70 % of the screen high, the text scrolls
$cdT = $exe.GetType('SEBlueprintOrganizer.ChoiceDialog')
$kv = $cdT.GetMethod('Action').Invoke($null, [object[]]@('Kill', [System.Windows.Forms.DialogResult]::Yes))
$acts = [Array]::CreateInstance($kv.GetType(), 1); $acts[0] = $kv
$names = (1..60 | ForEach-Object { 'Ships/Blueprint ' + $_ }) -join [Environment]::NewLine
$kd = [Activator]::CreateInstance($cdT, [Reflection.BindingFlags]'NonPublic,Instance', $null, [object[]]@('Kill', ('Kill 60 blueprints?' + [Environment]::NewLine + [Environment]::NewLine + $names), $true, $acts), $null)
(NA $kd) | Out-Null; $kd.Show($f); Pump 800
$area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$ta = @($kd.Controls | Where-Object { $_ -is [System.Windows.Forms.Panel] -and $_.AutoScroll }) | Select-Object -First 1
V15Check ('Kill confirm: resizable, fits the screen (' + $kd.Height + ' of ' + $area.Height + ' px), the names scroll') ($kd.FormBorderStyle -eq 'Sizable' -and $kd.MaximizeBox -and $kd.Height -le $area.Height * 0.8 -and $ta -ne $null -and $ta.VerticalScroll.Visible)
Shot $kd '135-kill-confirm-long'
$kd.Close(); $kd.Dispose(); Pump 300
# Check / apply setup: a dark splitter between the item list and the Will write box
$sf = [Activator]::CreateInstance($exe.GetType('SEBlueprintOrganizer.SetupForm'), @($pusher, "$sbLocal\Ships\Bushy", $null)); (NA $sf) | Out-Null; $sf.Show($f); Pump 2000
$ssp = $sf.Controls.Find('setupWrites', $true)[0]; $wr = FieldRaw $sf '_writes'; $wh = $wr.Height
if ($ssp -ne $null) { $ssp.SplitterDistance = $ssp.SplitterDistance - 100; Pump 400 }
V15Check ('Check / apply setup: dragging the splitter gives the Will write box the room (' + $wh + ' -> ' + $wr.Height + ' px)') ($ssp -ne $null -and $ssp.SplitterWidth -eq 8 -and $wr.Height -ge $wh + 80)
Shot $sf '136-setup-splitter'
$sf.Close(); $sf.Dispose(); Pump 300

# ---- v16: the Clear button stays level after Select all, a popup over a minimized window, the busy cursor after a cleanup ----
# Everything stays invisible: the main window is at -20000 (or fully transparent while it is minimized), dialogs are transparent, captures use DrawToBitmap.
function V16Check($name, [bool]$ok) { if (-not $ok) { throw "v16 check failed: $name" }; Write-Host "ok  $name" }
$env:BPO_NO_PROMPT = '1'; $env:BPO_BATCH_DELAY_MS = '2500'
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'ShowTab' @('proj'); Pump 1500
$pg = (Get $f '_projGrid').psobject.BaseObject; $pnl = (Get $f '_projPanel').psobject.BaseObject
$allP = FindButton $pnl 'Select all'; $noneP = FindButton $pnl 'Select none'; $clr = (Get $f '_projClean').psobject.BaseObject
V16Check ('Projections lists the sandbox blueprint with a nested projection (' + $pg.Rows.Count + ' row(s))') ($pg.Rows.Count -ge 1 -and $pg.Rows[0].Tag -ne $null)
function LevelText { $a = ScreenRect $allP; $n = ScreenRect $noneP; $c = ScreenRect $clr; 'Select all top ' + $a.Top + ' h ' + $a.Height + ' | Select none top ' + $n.Top + ' h ' + $n.Height + " | '" + $clr.Text + "' top " + $c.Top + ' h ' + $c.Height }
function IsLevel { $a = ScreenRect $allP; $n = ScreenRect $noneP; $c = ScreenRect $clr; ($c.Top -eq $a.Top) -and ($c.Top -eq $n.Top) -and ($c.Height -eq $a.Height) -and ($c.Height -eq $n.Height) }
V16Check ('Clear nested projections is level with Select all / Select none before selecting (' + (LevelText) + ')') (IsLevel)
$allP.PerformClick(); Pump 600
V16Check ('after Select all the Clear button shows the count and stays level (' + (LevelText) + ')') ($clr.Text -match '^Clear nested projections \([1-9]\d*\)$' -and (IsLevel))
Shot $f '137-projections-select-all-level'
$noneP.PerformClick(); Pump 400; $allP.PerformClick(); Pump 600
V16Check ('still level after Select none and Select all again (' + (LevelText) + ')') (IsLevel)
# --- the cleanup, with the tab switched away while it runs ---
AutoAnswer 'Clear nested projections' 'Clear nested projections'
$clr.PerformClick(); Pump 900
V16Check 'the busy cursor is on while the cleanup runs' ($f.UseWaitCursor -and (Get $f '_projBusy') -gt 0)
Call $f 'ShowTab' @('dup'); Pump 500
$t = 0; while ((Get $f '_projBusy') -gt 0 -and $t -lt 160) { Pump 500; $t++ }
Pump 1500
V16Check ('the cleanup finished (' + $t + ' x 0.5 s)') ((Get $f '_projBusy') -eq 0)
$sum = @([System.Windows.Forms.Application]::OpenForms | Where-Object { $_.GetType().Name -eq 'BatchSummaryDialog' }) | Select-Object -First 1
V16Check 'the batch summary opened' ($sum -ne $null)
if ($sum -ne $null) { Shot $sum '138-batch-summary-after-cleanup' }
$wait = [System.Windows.Forms.Cursors]::WaitCursor
function StuckList { $res = @(); if ($f.UseWaitCursor -or $f.Cursor -eq $wait) { $res += 'main window' }
  foreach ($pn in '_libPanel', '_detailPanel', '_dupPanel', '_projPanel', '_histPanel', '_workPanel') { $p = Get $f $pn; if ($p -eq $null) { continue }; $p = $p.psobject.BaseObject
    foreach ($c in (@($p) + @(AllCtl $p))) { if ($c.UseWaitCursor -or $c.Cursor -eq $wait) { $res += ($pn + ': ' + $c.GetType().Name) } } }
  if ($sum -ne $null -and ($sum.UseWaitCursor -or $sum.Cursor -eq $wait)) { $res += 'summary dialog' }
  $res }
$stuck = @(StuckList)
V16Check ('busy cursor gone on the window, every tab (also the one switched away) and the summary (' + $stuck.Count + ' control(s) still busy' + $(if ($stuck.Count) { ': ' + ($stuck -join ', ') } else { '' }) + ')') ($stuck.Count -eq 0)
Call $f 'ShowTab' @('proj'); Pump 1200
$stuck = @(StuckList)
V16Check ('busy cursor still gone after switching back to Projections (' + $stuck.Count + ' busy)') ($stuck.Count -eq 0)
V16Check ('the cleanup result is shown (' + (Get $f '_projSummary').Text + ')') ((Get $f '_projSummary').Text -match 'Finished: [1-9]\d* cleared')
Shot $f '139-projections-after-cleanup'
if ($sum -ne $null) { $sum.Close(); $sum.Dispose(); Pump 300 }
# --- a popup while the main window is minimized ---
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class V16Flash { [StructLayout(LayoutKind.Sequential)] public struct FW { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; } [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FW p); public static void Stop(IntPtr h) { var fw = new FW { cbSize = (uint)Marshal.SizeOf(typeof(FW)), hwnd = h, dwFlags = 0, uCount = 0, dwTimeout = 0 }; FlashWindowEx(ref fw); } }' -ErrorAction SilentlyContinue
$bsT = @($exe.GetTypes() | Where-Object { $_.Name -eq 'BatchSummaryDialog' })[0]; $sl = New-Object 'System.Collections.Generic.List[string]'
$saveBounds = $f.Bounds
$f.Opacity = 0; $f.Location = New-Object System.Drawing.Point 500, 150; Pump 600
$f.WindowState = 'Minimized'; Pump 900
V16Check 'the main window is minimized' ($f.WindowState -eq 'Minimized')
$rb = $f.RestoreBounds; $wa = [System.Windows.Forms.Screen]::FromRectangle($rb).WorkingArea
function WantAt($d) { $x = $rb.X + [int][Math]::Floor(($rb.Width - $d.Width) / 2); $y = $rb.Y + [int][Math]::Floor(($rb.Height - $d.Height) / 2)
  $x = [Math]::Max($wa.X, [Math]::Min($x, $wa.X + $wa.Width - $d.Width)); $y = [Math]::Max($wa.Y, [Math]::Min($y, $wa.Y + $wa.Height - $d.Height)); New-Object System.Drawing.Point $x, $y }
$d1 = [Activator]::CreateInstance($bsT, [Reflection.BindingFlags]'Public,NonPublic,Instance', $null, [object[]]@('Clear nested projections', 'Clear nested projections: 92 cleared', $sl.psobject.BaseObject), $null); $d1.Opacity = 0; $d1.Show($f); Pump 1000
$w1 = WantAt $d1
V16Check ('batch summary over a minimized window: at ' + $d1.Location + ', centred on the restore position ' + $rb + ' (want ' + $w1 + ')') ([Math]::Abs($d1.Left - $w1.X) -le 1 -and [Math]::Abs($d1.Top - $w1.Y) -le 1 -and -not ($d1.Left -eq 0 -and $d1.Top -eq 0))
$kd2 = [Activator]::CreateInstance($cdT, [Reflection.BindingFlags]'NonPublic,Instance', $null, [object[]]@('Kill', 'Kill 2 blueprints?', $true, $acts), $null); $kd2.Opacity = 0; $kd2.Show($f); Pump 1000
$w2 = WantAt $kd2
V16Check ('Kill confirm over a minimized window: at ' + $kd2.Location + ' (want ' + $w2 + ')') ([Math]::Abs($kd2.Left - $w2.X) -le 1 -and [Math]::Abs($kd2.Top - $w2.Y) -le 1)
$tfT = $exe.GetType('SEBlueprintOrganizer.TaskbarFlash'); $nd = $tfT.GetMethod('Needed', $BF)
$n1 = $nd.Invoke($null, [object[]]@($f.psobject.BaseObject, [long]6000)); $n2 = $nd.Invoke($null, [object[]]@($f.psobject.BaseObject, [long]1000))
V16Check ('taskbar flash: a 6 s job that ends with the window minimized flashes (' + $n1 + '), a 1 s job does not (' + $n2 + ')') ($n1 -eq $true -and $n2 -eq $false)
$tfT.GetMethod('JobEnded', $BF).Invoke($null, [object[]]@($f.psobject.BaseObject, [long]6000))   # FlashWindowEx runs; stopped again below
[V16Flash]::Stop($f.Handle)
$f.WindowState = 'Normal'; Pump 1200
$fb = $f.Bounds
V16Check ('after restoring the main window the dialogs are over it (window ' + $fb + ', summary ' + $d1.Bounds + ', Kill confirm ' + $kd2.Bounds + ')') ($fb.Contains($d1.Bounds) -and $fb.Contains($kd2.Bounds))
$cx = [Math]::Abs((($d1.Left + $d1.Width / 2) - ($fb.Left + $fb.Width / 2))); $cy = [Math]::Abs((($d1.Top + $d1.Height / 2) - ($fb.Top + $fb.Height / 2)))
V16Check ('the summary is centred over the restored window (off by ' + [int]$cx + ' / ' + [int]$cy + ' px)') ($cx -le 3 -and $cy -le 3)
$bm = New-Object System.Drawing.Bitmap $f.Width, $f.Height; $f.DrawToBitmap($bm, (New-Object System.Drawing.Rectangle 0, 0, $f.Width, $f.Height))
foreach ($dd in $d1, $kd2) { $b2 = New-Object System.Drawing.Bitmap $dd.Width, $dd.Height; $dd.DrawToBitmap($b2, (New-Object System.Drawing.Rectangle 0, 0, $dd.Width, $dd.Height)); $g2 = [System.Drawing.Graphics]::FromImage($bm); $g2.DrawImage($b2, ($dd.Left - $f.Left), ($dd.Top - $f.Top)); $g2.Dispose(); $b2.Dispose() }
$bm.Save((Join-Path $Out '140-popups-over-restored-window.png')); $bm.Dispose(); Write-Host 'shot 140-popups-over-restored-window'
$d1.Close(); $d1.Dispose(); $kd2.Close(); $kd2.Dispose(); Pump 300
$f.Opacity = 1; $f.Location = New-Object System.Drawing.Point -20000, 100; Pump 500
Remove-Item Env:\BPO_BATCH_DELAY_MS -ErrorAction SilentlyContinue

Call $f 'ShowTab' @('lib'); Pump 500
# ---- v17: Suggested families, Family rules, the one-click Add to <Family> and the picker ----
# Sandbox only: the fixtures are copies of a sandbox blueprint under Fam17g (removed at the end). Everything stays invisible (off-screen, or transparent while measuring).
function V17Check($name, [bool]$ok) { if (-not $ok) { throw "v17 check failed: $name" }; Write-Host "ok  $name" }
$env:BPO_NO_PROMPT = '1'
$bpT = $core.GetType('SEBlueprintOrganizer.Core.BpEntry'); $fpT = $core.GetType('SEBlueprintOrganizer.Core.FamilyProposals'); $pfT = $core.GetType('SEBlueprintOrganizer.Core.ProposedFamily')
$frT = $core.GetType('SEBlueprintOrganizer.Core.FamilyRules')
$sdT = $exe.GetType('SEBlueprintOrganizer.SuggestedFamiliesDialog'); $rdT = $exe.GetType('SEBlueprintOrganizer.FamilyRulesDialog')
$DL = $exe.GetType('SEBlueprintOrganizer.DialogLayout'); $UR = $core.GetType('SEBlueprintOrganizer.Core.UiRules')
$glist = [Collections.Generic.List[object]].GetGenericTypeDefinition()
function MaxOff17($d) { [System.Windows.Forms.Form].GetProperty('MaximizedBounds', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($d, (New-Object System.Drawing.Rectangle -20000, 100, 2400, 1400), $null) }
function AllCtl17($c) { foreach ($x in $c.Controls) { $x; AllCtl17 $x } }
function Raw17($x) { , $x }
function Fx17($n, $fam) {
  Copy-Item "$sbLocal\Ships\Bushy v2test" "$f17\$n" -Recurse; Remove-Item "$f17\$n\bpo-notes.json" -ErrorAction SilentlyContinue
  if ($fam) { Set-Content "$f17\$n\bpo-notes.json" ('{ "userFamily": "' + $fam + '" }') -Encoding UTF8 }
}
function Notes17($n) { $p = "$f17\$n\bpo-notes.json"; if (Test-Path $p) { Get-Content $p -Raw | ConvertFrom-Json } else { $null } }
function Entry17($name) { foreach ($e in (Get $f 'Entries')) { if ($e.Name -eq $name) { return $e.psobject.BaseObject } }; $null }
function Build17($entsRaw) { $m = $fpT.GetMethod('Build'); Raw17 ($m.Invoke($null, [object[]]@($entsRaw, $null, $null, $null))) }
function RowOf17($g, $text, [bool]$fam) {
  for ($i = 0; $i -lt $g.Rows.Count; $i++) { $t = $g.Rows[$i].Tag; if ($t -eq $null) { continue }
    $isFam = $t.GetType().Name -eq 'ProposedFamily'; if ($isFam -eq $fam -and ([string]$g.Rows[$i].Cells['name'].Value).Trim() -eq $text) { return $i } }
  -1 }
function ClickTick17($g, $idx) {
  $g = $g.psobject.BaseObject; $g.FirstDisplayedScrollingRowIndex = $idx; Pump 200
  $r = $g.GetCellDisplayRectangle($g.Columns['tick'].Index, $idx, $false)
  ClickAt $g ($r.X + [int]($r.Width / 2)) ($r.Y + [int]($r.Height / 2))
}
function Tick17($g, $idx) { [bool]$g.Rows[$idx].Cells['tick'].Value }
function NoteOf17($g, $idx) { [string]$g.Rows[$idx].Cells['note'].Value }

# --- fixtures: a free trio, a numbered series, a pair that will be cleared as a whole ---
$f17 = "$sbLocal\Fam17g"; Remove-Item $f17 -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $f17 | Out-Null
foreach ($n in 'Lancer', 'Lancer 2', 'Lancer 3', 'Dart_1', 'Dart_2', 'Dart_3', 'Falcon', 'Falcon 2', 'Ruby', 'Ruby 2', 'Opal', 'Opal 2', 'Onyx', 'Onyx 2', 'Jade', 'Jade 2', 'Pearl', 'Pearl 2') { Fx17 $n $null }
Call $f 'RefreshIndex' @(); Pump 6000
V17Check 'the fixtures are indexed' ((Entry17 'Lancer 3') -ne $null -and (Entry17 'Dart_3') -ne $null -and (Entry17 'Falcon 2') -ne $null)
$entsRaw = FieldRaw $f 'Entries'

# --- the whole library: size, maximize, wheel, remembered size ---
$allProps = Build17 $entsRaw
V17Check ('the suggestions are a list of ' + $allProps.Count + ' (' + $allProps.GetType().Name + ')') ($allProps.Count -ge 10 -and $allProps.GetType().Name -like 'List*')
$sd = [Activator]::CreateInstance($sdT, [object[]]@(,$allProps)); (NA $sd) | Out-Null; $sd.Show($f); Pump 1500
$g = FieldRaw $sd '_g'
V17Check ('Suggested families: sizable border, maximize box, no minimize box, minimum size (' + $sd.MinimumSize + ')') ($sd.FormBorderStyle -eq 'Sizable' -and $sd.MaximizeBox -and -not $sd.MinimizeBox -and -not $sd.MinimumSize.IsEmpty)
Shot $sd '141-suggested-families'
$h0 = $g.Height; $w0 = $g.Width; $size0 = $sd.Size
MaxOff17 $sd; $sd.WindowState = 'Maximized'; Pump 900
V17Check ('Suggested families: maximized, the table follows (' + $w0 + 'x' + $h0 + ' -> ' + $g.Width + 'x' + $g.Height + ')') ($sd.WindowState -eq 'Maximized' -and $g.Height -gt $h0 -and $g.Width -gt $w0)
Shot $sd '142-suggested-families-maximized'
$sd.WindowState = 'Normal'; Pump 500
$gB = $g.psobject.BaseObject
$vis = [int]$DL.GetMethod('VisibleFullRows').Invoke($null, [object[]]@($gB)); $lines = [System.Windows.Forms.SystemInformation]::MouseWheelScrollLines
$step = [int]$UR.GetMethod('WheelStep').Invoke($null, [object[]]@([int]$vis, [int]$lines))
$first0 = [Math]::Max(0, $g.FirstDisplayedScrollingRowIndex)
$onWheel = [System.Windows.Forms.DataGridView].GetMethod('OnMouseWheel', [Reflection.BindingFlags]'NonPublic,Instance')
$wa17 = New-Object System.Windows.Forms.HandledMouseEventArgs([System.Windows.Forms.MouseButtons]::None, 0, 20, 60, -120)
$onWheel.Invoke($gB, [object[]]@($wa17.psobject.BaseObject)); Pump 300
$want = [Math]::Min($first0 + $step, [Math]::Max(0, $g.Rows.Count - $vis))
V17Check ('Wheel: one notch moves ' + $step + ' row(s) with ' + $vis + ' fully visible (Windows ' + $lines + ' lines): first row ' + $first0 + ' -> ' + $g.FirstDisplayedScrollingRowIndex + ', expected ' + $want) ($wa17.Handled -and $g.FirstDisplayedScrollingRowIndex -eq $want -and $step -le [Math]::Max(1, $vis - 1) -and $g.Rows.Count -gt $vis)
$sd.Size = New-Object System.Drawing.Size 1000, 700; Pump 300; $sizeK = $sd.Size
$sd.Close(); $sd.Dispose(); Pump 400
$sd = [Activator]::CreateInstance($sdT, [object[]]@(,$allProps)); (NA $sd) | Out-Null; $sd.Show($f); Pump 1200
$stored = @($s.DialogPlaces | Where-Object { $_.Key -eq 'SuggestedFamiliesDialog' })
V17Check ('Suggested families: the size is remembered (' + $sizeK + ' -> ' + $sd.Size + ', ' + $stored.Count + ' entry in the sandbox settings)') ($sd.Size -eq $sizeK -and $stored.Count -eq 1)
$sd.Size = $size0; $sd.Close(); $sd.Dispose(); Pump 300

# --- the flows, over the fixtures only ---
$lst = [Activator]::CreateInstance($glist.MakeGenericType($pfT))
foreach ($p in $allProps) { $isFx = $false; foreach ($m in $p.Members) { if ($m.E.Path -match '\\Fam17g\\(Lancer|Dart|Falcon)') { $isFx = $true } }; if ($isFx) { $lst.Add($p.psobject.BaseObject) } }
V17Check ('the three fixture suggestions: ' + (($lst | % { $_.Name }) -join ', ')) ($lst.Count -eq 3)
$sd = [Activator]::CreateInstance($sdT, [object[]]@(,$lst)); (NA $sd) | Out-Null; $sd.Show($f); Pump 1500
$g = FieldRaw $sd '_g'
$rL = RowOf17 $g 'Lancer' $true; $rD = RowOf17 $g 'Dart' $true; $rF = RowOf17 $g 'Falcon' $true
V17Check ('rows found: Lancer ' + $rL + ', Dart ' + $rD + ', Falcon ' + $rF) ($rL -ge 0 -and $rD -ge 0 -and $rF -ge 0)
V17Check 'a normal trio and pair start selected (Lancer, Falcon)' ((Tick17 $g $rL) -and (Tick17 $g $rF) -and (Tick17 $g ($rL + 1)) -and (Tick17 $g ($rL + 3)))
V17Check ('a numbered series starts unselected with the note (' + (NoteOf17 $g $rD) + ')') (-not (Tick17 $g $rD) -and -not (Tick17 $g ($rD + 1)) -and (NoteOf17 $g $rD) -match 'numbered series \(1 to 3\): may be copies')
$sumLbl = FieldRaw $sd '_sum'
V17Check ('the summary counts the selected ones (' + $sumLbl.Text + ')') ($sumLbl.Text -match '3 suggestions . 2 selected \(5 blueprints\)')
Shot $sd '143-suggested-rows-selected-series-unselected'
# deselect Lancer 3 (one member); clear the whole Falcon suggestion; leave Dart alone
ClickTick17 $g ($rL + 3)
$rL = RowOf17 $g 'Lancer' $true; $rF = RowOf17 $g 'Falcon' $true
$names = @(); for ($i = $rL + 1; $i -le $rL + 3; $i++) { $names += (([string]$g.Rows[$i].Cells['name'].Value).Trim() + '=' + (Tick17 $g $i)) }
V17Check ('Lancer members after one click: ' + ($names -join ', ')) (($names -join ',') -eq 'Lancer=True,Lancer 2=True,Lancer 3=False')
$lancerOff = 'Lancer 3'
ClickTick17 $g $rF
$rF = RowOf17 $g 'Falcon' $true
V17Check 'clearing the Falcon row clears both Falcon blueprints' (-not (Tick17 $g $rF) -and -not (Tick17 $g ($rF + 1)) -and -not (Tick17 $g ($rF + 2)))
Shot $sd '144-suggested-after-clicks'
$cr = FindButtonStarts $sd 'Create selected'
V17Check ('the button counts the selected families (' + $cr.Text + ')') ($cr.Text -eq 'Create selected (1)')
$cr.PerformClick(); Pump 500
V17Check 'Create selected closes the dialog with OK' ($sd.DialogResult -eq 'OK')
$propsDone = FieldRaw $sd '_props'
$sd.Dispose(); Pump 200
Call $f 'CreateSuggestedFamilies' @(,$propsDone)
$t = 0; while ($t -lt 40 -and ((Notes17 'Falcon') -eq $null -or (Notes17 'Lancer') -eq $null)) { Pump 500; $t++ }
Pump 3000
$nL = Notes17 'Lancer'; $nL2 = Notes17 'Lancer 2'; $nL3 = Notes17 'Lancer 3'; $nF = Notes17 'Falcon'; $nF2 = Notes17 'Falcon 2'; $nD1 = Notes17 'Dart_1'; $nD2 = Notes17 'Dart_2'; $nD3 = Notes17 'Dart_3'
V17Check 'Create selected put the two selected Lancers in the family "Lancer"' ($nL -ne $null -and $nL.userFamily -eq 'Lancer' -and $nL2 -ne $null -and $nL2.userFamily -eq 'Lancer')
V17Check 'only the deselected member (Lancer 3) is declined: noFamilySuggestion in its notes file, no family' ($nL3 -ne $null -and $nL3.noFamilySuggestion -eq $true -and $nL3.userFamily -eq $null)
V17Check 'the cleared Falcon suggestion: both blueprints declined, no family' ($nF -ne $null -and $nF2 -ne $null -and $nF.noFamilySuggestion -eq $true -and $nF2.noFamilySuggestion -eq $true -and $nF.userFamily -eq $null -and $nF2.userFamily -eq $null)
V17Check 'the numbered series was left alone: not created, NOT declined' (@($nD1, $nD2, $nD3 | ? { $_ -ne $null -and ($_.noFamilySuggestion -eq $true -or $_.userFamily) }).Count -eq 0)
Call $f 'Reload' @(); Pump 1500
$after = Build17 (FieldRaw $f 'Entries')
$fxAfter = @($after | ? { $p = $_; @($p.Members | ? { $_.E.Path -match '\\Fam17g\\(Lancer|Dart|Falcon)' }).Count -gt 0 } | % { $_.Name })
V17Check ('afterwards the suggestions for the fixtures are: ' + ($fxAfter -join ', ') + ' (only Dart: Falcon and Lancer 3 are declined, Lancer is a family)') ($fxAfter.Count -eq 1 -and $fxAfter[0] -eq 'Dart')
$dartAfter = @($after | ? { $_.Name -eq 'Dart' })[0]
V17Check 'the series is still suggested, still unselected' ($dartAfter -ne $null -and -not $dartAfter.Selected -and $dartAfter.StartSelected -eq $false)

# --- a 5x block-count warning (synthetic entries: no files) ---
$syn = [Activator]::CreateInstance($glist.MakeGenericType($bpT))
foreach ($spec in @(@('Gizmo', 20), @('Gizmo 2', 2000), @('Widget', 300), @('Widget 2', 310))) {
  $e = [Activator]::CreateInstance($bpT); $e.Name = $spec[0]; $e.RelPath = 'Ships/' + $spec[0]; $e.Path = "$f17\syn\" + $spec[0]; $e.GridSize = 'Large'; $e.Blocks = [int]$spec[1]; $e.SbcTicks = [long](Get-Date).Ticks
  $syn.Add($e) }
$synProps = Build17 $syn
$gz = @($synProps | ? { $_.Name -eq 'Gizmo' })[0]; $wd = @($synProps | ? { $_.Name -eq 'Widget' })[0]
V17Check ('size-warned suggestion starts unselected, the normal one selected (' + $gz.Warning + ')') ($gz -ne $null -and -not $gz.Selected -and $gz.Warning -match '5x or more' -and $wd.Selected)
$sd = [Activator]::CreateInstance($sdT, [object[]]@(,$synProps)); (NA $sd) | Out-Null; $sd.Show($f); Pump 1200
$g = FieldRaw $sd '_g'; $rG = RowOf17 $g 'Gizmo' $true
V17Check ('the dialog shows the warning as the note and the select box off (' + (NoteOf17 $g $rG) + ')') (-not (Tick17 $g $rG) -and (NoteOf17 $g $rG) -match 'block counts differ 5x or more')
Shot $sd '145-suggested-size-warning-unselected'
$sd.Close(); $sd.Dispose(); Pump 300

# --- Family rules: three lists, Reset, live preview ---
$decl = [Activator]::CreateInstance([Collections.Generic.List[string]])
$defRules = $frT.GetMethod('Defaults').Invoke($null, @())
$rd = [Activator]::CreateInstance($rdT, [object[]]@($entsRaw, $decl, $defRules)); (NA $rd) | Out-Null; $rd.Show($f); Pump 3500
$tbs = @(AllCtl17 $rd | ? { $_ -is [System.Windows.Forms.TextBox] })
V17Check ('Family rules: three multiline word lists (' + (($tbs | % { $_.AccessibleName }) -join ' | ') + ')') ($tbs.Count -eq 3 -and @($tbs | ? { $_.Multiline }).Count -eq 3)
$tIgn = FieldRaw $rd '_ignore'; $tSpl = FieldRaw $rd '_split'; $tTog = FieldRaw $rd '_together'; $sum = FieldRaw $rd '_sum'; $chg = FieldRaw $rd '_changes'
V17Check 'the defaults are shown: ignore has SHS, split has Escort, kept together is empty' ($tIgn.Text -match 'SHS' -and $tSpl.Text -match 'Escort' -and $tTog.Text.Trim().Length -eq 0)
V17Check ('the preview says what the suggestions are now (' + $sum.Text + ')') ($sum.Text -match 'Suggested families now: \d+')
Shot $rd '146-family-rules'
$tTog.Text = 'Lancer = Falcon'; Pump 2500
V17Check ('live preview after a kept-together pair: ' + $chg.Items.Count + ' change line(s); ' + $sum.Text) ($chg.Items.Count -ge 1 -and $sum.Text -match '\d+ change')
Shot $rd '147-family-rules-live-preview'
$tTog.Text = 'Lancer = Lancer Mini'; Pump 2500
V17Check 'a pair that differs in a word that splits (Mini) is refused and the preview says so' (@($chg.Items | ? { [string]$_ -like '*refused*' }).Count -ge 1)
$rs = FindButton $rd 'Reset to defaults'; $rs.PerformClick(); Pump 2500
V17Check ('Reset to defaults empties the pair and the preview returns to no change (' + $sum.Text + ')') ($tTog.Text.Trim().Length -eq 0 -and $sum.Text -match 'no change')
V17Check ('Family rules: sizable border, maximize box, no minimize box, minimum size (' + $rd.MinimumSize + ')') ($rd.FormBorderStyle -eq 'Sizable' -and $rd.MaximizeBox -and -not $rd.MinimizeBox -and -not $rd.MinimumSize.IsEmpty)
$rd.Size = New-Object System.Drawing.Size 1000, 640; Pump 300
$h0 = $tIgn.Height; MaxOff17 $rd; $rd.WindowState = 'Maximized'; Pump 900
V17Check ('Family rules: maximized, the lists follow (' + $h0 + ' -> ' + $tIgn.Height + ' px high)') ($rd.WindowState -eq 'Maximized' -and $tIgn.Height -gt $h0)
Shot $rd '148-family-rules-maximized'
$rd.WindowState = 'Normal'; Pump 400
$spl = $rd.Controls.Find('familyRules', $true)[0]; $spl.SplitterDistance = $spl.SplitterDistance + 80; Pump 300; $shareK = $spl.Share
$rsz = $rd.Size
$rd.Close(); $rd.Dispose(); Pump 400
$rd = [Activator]::CreateInstance($rdT, [object[]]@($entsRaw, $decl, $defRules)); (NA $rd) | Out-Null; $rd.Show($f); Pump 1500
$spl = $rd.Controls.Find('familyRules', $true)[0]; $storedR = @($s.DialogPlaces | Where-Object { $_.Key -eq 'FamilyRulesDialog' })
V17Check ('Family rules: size and splitter remembered (' + $rsz + ' -> ' + $rd.Size + ', splitter ' + $shareK + ' -> ' + $spl.Share + ' permille)') ($rd.Size -eq $rsz -and [Math]::Abs($spl.Share - $shareK) -le 15 -and $storedR.Count -eq 1)
$rd.Size = New-Object System.Drawing.Size 900, 600; $rd.Close(); $rd.Dispose(); Pump 300

# --- both new dialogs over a normal and over a minimized owner (modal, as in the app: a timer reads the bounds and closes it) ---
function ModalBounds17($dlg, $owner) {
  $script:mbRes = $null; $script:mbDlg = $dlg
  $script:mbT = New-Object System.Windows.Forms.Timer; $script:mbT.Interval = 500
  $script:mbT.Add_Tick({ $script:mbT.Stop(); $script:mbRes = $script:mbDlg.Bounds; $script:mbDlg.DialogResult = [System.Windows.Forms.DialogResult]::Cancel })
  $dlg.Opacity = 0; $script:mbT.Start(); [void]$dlg.ShowDialog($owner); $script:mbT.Dispose(); $dlg.Dispose(); $script:mbRes }
function WantOver($ob, $d) { $x = $ob.X + [int][Math]::Floor(($ob.Width - $d.Width) / 2); $y = $ob.Y + [int][Math]::Floor(($ob.Height - $d.Height) / 2)
  $wa = [System.Windows.Forms.Screen]::FromRectangle($ob).WorkingArea; New-Object System.Drawing.Point ([Math]::Max($wa.X, [Math]::Min($x, $wa.X + $wa.Width - $d.Width))), ([Math]::Max($wa.Y, [Math]::Min($y, $wa.Y + $wa.Height - $d.Height))) }
$f.Opacity = 0; $f.Location = New-Object System.Drawing.Point 500, 150; Pump 600
$ob = $f.Bounds
$b1 = ModalBounds17 ([Activator]::CreateInstance($sdT, [object[]]@(,$allProps))) $f; $w1 = WantOver $ob $b1
V17Check ('Suggested families over a normal window: centred on it (at ' + $b1.Location + ', want ' + $w1 + ')') ([Math]::Abs($b1.Left - $w1.X) -le 2 -and [Math]::Abs($b1.Top - $w1.Y) -le 2)
$b2 = ModalBounds17 ([Activator]::CreateInstance($rdT, [object[]]@($entsRaw, $decl, $defRules))) $f; $w2 = WantOver $ob $b2
V17Check ('Family rules over a normal window: centred on it (at ' + $b2.Location + ', want ' + $w2 + ')') ([Math]::Abs($b2.Left - $w2.X) -le 2 -and [Math]::Abs($b2.Top - $w2.Y) -le 2)
$f.WindowState = 'Minimized'; Pump 900
$rb = $f.RestoreBounds
$b1 = ModalBounds17 ([Activator]::CreateInstance($sdT, [object[]]@(,$allProps))) $f; $w1 = WantOver $rb $b1
V17Check ('Suggested families over a minimized window: centred on its restore position ' + $rb + ' (at ' + $b1.Location + ', want ' + $w1 + ')') ([Math]::Abs($b1.Left - $w1.X) -le 2 -and [Math]::Abs($b1.Top - $w1.Y) -le 2 -and -not ($b1.Left -eq 0 -and $b1.Top -eq 0))
$b2 = ModalBounds17 ([Activator]::CreateInstance($rdT, [object[]]@($entsRaw, $decl, $defRules))) $f; $w2 = WantOver $rb $b2
V17Check ('Family rules over a minimized window: at ' + $b2.Location + ', want ' + $w2) ([Math]::Abs($b2.Left - $w2.X) -le 2 -and [Math]::Abs($b2.Top - $w2.Y) -le 2 -and -not ($b2.Left -eq 0 -and $b2.Top -eq 0))
$f.WindowState = 'Normal'; Pump 1200; $f.Opacity = 1; $f.Location = New-Object System.Drawing.Point -20000, 100; Pump 500

# --- Duplicates: right-click "Add to <Family>" after Kill, and the Add to family... picker ---
foreach ($n in 'Zephyr 2', 'Orion 3') { Fx17 $n $null }
Fx17 'Zephyr' 'Zephyr line'; Fx17 'Orion' 'Orion A'; Fx17 'Orion 2' 'Orion B'
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'ShowTab' @('dup'); Pump 4000
$dg = (Get $f '_dupGrid').psobject.BaseObject
function DupRowOf17($name) { foreach ($r in $dg.Rows) { $t = $r.Tag; if ($t -ne $null -and $t.GetType().Name -eq 'DupRow' -and $t.E.Name -eq $name) { return $r } }; $null }
function MenuFor17($name) {
  $r = DupRowOf17 $name; if ($r -eq $null) { return $null }
  $dg.ClearSelection(); $r.Selected = $true; $dg.CurrentCell = $r.Cells[0]; Pump 300
  $m = $dg.ContextMenuStrip; $ce = New-Object System.ComponentModel.CancelEventArgs
  [System.Windows.Forms.ToolStripDropDown].GetMethod('OnOpening', $BF).Invoke($m, [object[]]@($ce.psobject.BaseObject)) | Out-Null
  if ($ce.Cancel) { return $null }; $m }
$mz = MenuFor17 'Zephyr 2'
V17Check 'Duplicates lists Zephyr 2 and its right-click menu opens' ($mz -ne $null)
$vis17 = @($mz.Items | ? { $_ -is [System.Windows.Forms.ToolStripMenuItem] -and $_.Available } | % { $_.Text })
$ki = -1; $ai = -1; for ($i = 0; $i -lt $vis17.Count; $i++) { if ($vis17[$i] -like 'Kill the highlighted*') { $ki = $i }; if ($vis17[$i] -eq 'Add to Zephyr line') { $ai = $i } }
V17Check ('the menu has "Add to Zephyr line" right after Kill (' + ($vis17 -join ' | ') + ')') ($ki -ge 0 -and $ai -eq $ki + 1)
$addOne = @($mz.Items | ? { $_.Text -eq 'Add to Zephyr line' })[0]
$addOne.PerformClick(); Pump 500
$t = 0; while ($t -lt 30 -and ((Notes17 'Zephyr 2') -eq $null -or (Notes17 'Zephyr 2').userFamily -ne 'Zephyr line')) { Pump 500; $t++ }; Pump 2000
V17Check 'one click put Zephyr 2 in Zephyr line (notes file userFamily)' ((Notes17 'Zephyr 2') -ne $null -and (Notes17 'Zephyr 2').userFamily -eq 'Zephyr line')
Call $f 'Reload' @(); Pump 1500; Call $f 'ShowTab' @('dup'); Pump 3000
$dg = (Get $f '_dupGrid').psobject.BaseObject
$mo = MenuFor17 'Orion 3'
V17Check 'the right-click menu opens for Orion 3 (which matches two families)' ($mo -ne $null)
$vis17 = @($mo.Items | ? { $_ -is [System.Windows.Forms.ToolStripMenuItem] -and $_.Available } | % { $_.Text })
V17Check ('Orion 3 matches two families: no one-click item, "Add to family..." is there (' + ($vis17 -join ' | ') + ')') (@($vis17 | ? { $_ -like 'Add to Orion*' }).Count -eq 0 -and @($vis17 | ? { $_ -like 'Add to family*' }).Count -eq 1)
$script:pk = @{ Done = $false; Items = @(); Title = ''; Text = '' }
$script:pkT = New-Object System.Windows.Forms.Timer; $script:pkT.Interval = 300
$script:pkT.Add_Tick({
  foreach ($x in @([System.Windows.Forms.Application]::OpenForms)) {
    if ($x.Name -eq 'MergeDialog') {
      $cb = @(AllCtl17 $x | ? { $_ -is [System.Windows.Forms.ComboBox] })[0]
      $script:pk.Items = @($cb.Items | % { [string]$_ }); $script:pk.Title = $x.Text; $script:pk.Text = $cb.Text
      Shot $x '149-add-to-family-picker' | Out-Null; $script:pk.Done = $true
      $script:pkT.Stop(); $x.DialogResult = [System.Windows.Forms.DialogResult]::Cancel; return } } })
$script:pkT.Start()
@($mo.Items | ? { $_.Text -like 'Add to family*' })[0].PerformClick()
$script:pkT.Stop()
V17Check 'the Add to family... picker opened' ($script:pk.Done)
$it = $script:pk.Items
V17Check ('the picker lists the matching families first, then New family..., then the rest (' + ($it -join ' | ') + ')') ($it.Count -ge 3 -and ((@($it[0], $it[1]) | Sort-Object) -join ',') -eq 'Orion A,Orion B' -and $it[2] -like 'New family*')
V17Check ('the picker starts on the first matching family (' + $script:pk.Text + ')') ($script:pk.Text -like 'Orion*')
Call $f 'ShowTab' @('lib'); Pump 500

# --- wording: never "tick" in anything the user reads ---
$sdw = [Activator]::CreateInstance($sdT, [object[]]@(,$allProps)); $sdw.Opacity = 0; $rdw = [Activator]::CreateInstance($rdT, [object[]]@($entsRaw, $decl, $defRules)); $rdw.Opacity = 0
$texts = @()
foreach ($dd in $sdw, $rdw) { $texts += $dd.Text; foreach ($c in (AllCtl17 $dd)) { $texts += $c.Text; $texts += $c.AccessibleName; if ($c -is [System.Windows.Forms.DataGridView]) { foreach ($col in $c.Columns) { $texts += $col.HeaderText } } } }
foreach ($mi in $dg.ContextMenuStrip.Items) { $texts += $mi.Text }
$mstrip = @($f.Controls | ? { $_ -is [System.Windows.Forms.MenuStrip] })[0]; if ($mstrip -eq $null) { $mstrip = $f.MainMenuStrip }
foreach ($ti in $mstrip.Items) { $texts += $ti.Text; if ($ti.DropDownItems) { foreach ($x in $ti.DropDownItems) { $texts += $x.Text } } }
V17Check ('wording: "select" / "selected", never "tick", in the two dialogs, the Duplicates menu and the main menu (' + $texts.Count + ' texts read)') (@($texts | ? { $_ -match '(?i)\btick' }).Count -eq 0 -and @($texts | ? { $_ -eq 'Select' -or $_ -like 'Create selected*' -or $_ -eq 'Select all' }).Count -ge 3)
$tools = @($mstrip.Items | ? { $_.Text -like '*Tools*' })[0]
V17Check 'Tools menu has Suggested families... and Family rules...' ($tools -ne $null -and @($tools.DropDownItems | ? { $_.Text -like 'Suggested families*' }).Count -eq 1 -and @($tools.DropDownItems | ? { $_.Text -like 'Family rules*' }).Count -eq 1)
$sdw.Dispose(); $rdw.Dispose()
# ---- v18: possible duplicates grouped by family. Inspect only: never press Kill. ----
function V18Check($name, [bool]$ok) { if (-not $ok) { throw "v18 check failed: $name" }; Write-Host "ok  $name" }
$v18 = "$sbLocal\Fam18"; Remove-Item $v18 -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $v18 | Out-Null
Copy-Item "$sbLocal\Ships\Bushy v2test" "$v18\Pigeon" -Recurse
Copy-Item "$sbLocal\Ships\Bushy v2test" "$v18\Pigeon_2" -Recurse
Remove-Item "$v18\Pigeon\bpo-notes.json", "$v18\Pigeon_2\bpo-notes.json" -ErrorAction SilentlyContinue
(Get-Item "$v18\Pigeon\bp.sbc").LastWriteTime = (Get-Date).AddDays(-1)
(Get-Item "$v18\Pigeon_2\bp.sbc").LastWriteTime = (Get-Date).AddDays(-10)
Call $f 'RefreshIndex' @(); Pump 6000
Call $f 'ShowTab' @('dup'); Pump 4000
$dg18 = (Get $f '_dupGrid').psobject.BaseObject
$hdr18 = $null
foreach ($r in $dg18.Rows) {
  $t = $r.Tag
  if ($t -ne $null -and $t.GetType().Name -eq 'RootDupGroup' -and ([string]$r.Cells['name'].Value) -match 'Pigeon') { $hdr18 = $r; break }
}
V18Check 'Duplicates shows a collapsible Pigeon family header' ($hdr18 -ne $null -and ([string]$hdr18.Cells['name'].Value) -match '[▸▾]')
$kill18 = @(AllCtl17 $f | ? { $_.AccessibleName -eq 'Kill all older copies in this family' })
V18Check 'the Kill all older copies in this family button is on the Duplicates tab' ($kill18.Count -eq 1 -and $kill18[0].Text -like 'Kill all older copies in this family*')
$dg18.ClearSelection(); $hdr18.Selected = $true; $dg18.CurrentCell = $hdr18.Cells[0]; Pump 400
V18Check 'the family kill button is enabled on that header' ($kill18[0].Enabled)
$m18 = $dg18.ContextMenuStrip; $ce18 = New-Object System.ComponentModel.CancelEventArgs
[System.Windows.Forms.ToolStripDropDown].GetMethod('OnOpening', $BF).Invoke($m18, [object[]]@($ce18.psobject.BaseObject)) | Out-Null
$killItem = @($m18.Items | ? { $_.Text -like 'Kill all older copies in this family*' -and $_.Available })
V18Check 'the right-click menu offers Kill all older copies in this family, and it is not pressed' (-not $ce18.Cancel -and $killItem.Count -eq 1)
Shot $f '150-duplicates-by-family'
$sd18 = [Activator]::CreateInstance($sdT, [object[]]@(,$allProps)); (NA $sd18) | Out-Null; $sd18.Show($f); Pump 800
$g18s = (FieldRaw $sd18 '_g').psobject.BaseObject
$mem18 = $null
foreach ($r in $g18s.Rows) { if ($r.Tag -ne $null -and $r.Tag.GetType().Name -eq 'ProposedMember') { $mem18 = $r; break } }
V18Check 'Suggested families has a blueprint row' ($mem18 -ne $null)
$g18s.ClearSelection(); $mem18.Selected = $true; $g18s.CurrentCell = $mem18.Cells[0]; Pump 200
$sm = $g18s.ContextMenuStrip; $sce = New-Object System.ComponentModel.CancelEventArgs
[System.Windows.Forms.ToolStripDropDown].GetMethod('OnOpening', $BF).Invoke($sm, [object[]]@($sce.psobject.BaseObject)) | Out-Null
$stxt = @($sm.Items | ? { $_.Available } | % { $_.Text })
V18Check ('Suggested families right-click: ' + ($stxt -join ' | ')) (@($stxt | ? { $_ -like 'Make separate family*' }).Count -eq 1 -and @($stxt | ? { $_ -like 'Move to family*' }).Count -eq 1 -and @($stxt | ? { $_ -eq 'Rename family' }).Count -eq 1)
V18Check 'those actions are enabled on a blueprint row, and none is pressed' (@($sm.Items | ? { $_.Text -like 'Make separate family*' -or $_.Text -like 'Move to family*' -or $_.Text -eq 'Rename family' } | ? { -not $_.Enabled }).Count -eq 0)
V18Check 'the suggestion menu never says tick' (@($stxt | ? { $_ -match '(?i)\btick' }).Count -eq 0)
Shot $sd18 '151-suggested-family-actions'
$sd18.Close(); $sd18.Dispose(); Pump 200
Remove-Item $v18 -Recurse -Force -ErrorAction SilentlyContinue

# ---- v18: Guided cleanup. Inspect only: never press Start, Continue, or Kill. ----
$gdT = $exe.GetType('SEBlueprintOrganizer.GuidedCleanupDialog')
$bpG = $core.GetType('SEBlueprintOrganizer.Core.BpEntry')
$synG = [Activator]::CreateInstance($glist.MakeGenericType($bpG))
function AddGuided($name, $ticks, $blocks, $ids, $family) {
  $e = [Activator]::CreateInstance($bpG)
  $e.Name = $name; $e.RelPath = 'Ships/' + $name; $e.Path = "$env:TEMP\bpo-shot-guided\$name"
  $e.GridSize = 'Large'; $e.Blocks = [int]$blocks; $e.Grids = 1; $e.SbcTicks = [long]$ticks
  if ($ids) { $e.CoreGridIds = $ids }
  if ($family) { $e.UserFamily = $family }
  $synG.Add($e.psobject.BaseObject)
}
AddGuided 'Pike' 5 500 '77' $null
AddGuided 'Pike_2' 4 500 '77' $null
AddGuided 'Exploration Skiff' 6 500 '77' $null
AddGuided 'Missile 1' 1 500 $null $null
AddGuided 'Missile 2' 2 500 $null $null
AddGuided 'Missile 3' 3 500 $null $null
AddGuided 'Oddball' 7 500 $null $null
AddGuided 'Wing ship' 8 500 $null 'SHS Oddball'
AddGuided 'Beluga' 10 500 $null $null
AddGuided 'Beluga_2' 11 500 $null $null
AddGuided 'Beluga_3' 12 500 $null $null
AddGuided 'GAU' 4 500 $null $null
AddGuided 'GAU_2' 3 500 $null $null
AddGuided 'GAU Turret' 2 500 $null $null
AddGuided 'GAU Turret_2' 1 500 $null $null
$gd = [Activator]::CreateInstance($gdT, [object[]]@(,$synG)); (NA $gd) | Out-Null; $gd.Show($f); Pump 800
$gg = (FieldRaw $gd '_g').psobject.BaseObject
$gHead = @($gd.Controls | ? { $_ -is [System.Windows.Forms.FlowLayoutPanel] -and $_.Dock -eq 'Top' })[0]
V18Check ('Guided cleanup: sizable, maximize, no minimize (' + $gd.MinimumSize + ')') ($gd.FormBorderStyle -eq 'Sizable' -and $gd.MaximizeBox -and -not $gd.MinimizeBox -and -not $gd.MinimumSize.IsEmpty)
V18Check ('the head keeps a ' + $gHead.Padding.Bottom + ' px gap over the table') ($gHead -ne $null -and $gHead.Padding.Bottom -ge 12 -and $gg.Top -ge $gHead.Bottom)
V18Check 'notes wrap and the row grows to fit' ($gg.Columns['note'].DefaultCellStyle.WrapMode -eq 'True' -and $gg.AutoSizeRowsMode -eq 'DisplayedCellsExceptHeaders')
V18Check 'the select column is named sel and headed Select' ($gg.Columns['sel'].HeaderText -eq 'Select')
$guidedBtn = @(AllCtl17 $f | ? { $_.AccessibleName -eq 'Guided cleanup' })
$libTab = (Get $f '_tabButtons')['lib']
$toolsBody = (Get $f '_toolsBody').psobject.BaseObject
$guidedInTools = $false
if ($guidedBtn.Count -eq 1 -and $toolsBody -ne $null) {
  $p = $guidedBtn[0].Parent
  while ($p -ne $null) { if ($p -eq $toolsBody) { $guidedInTools = $true; break }; $p = $p.Parent }
}
$guidedNotNav = $guidedBtn.Count -eq 1 -and $libTab -ne $null -and $guidedBtn[0].Parent -ne $libTab.Parent
V18Check 'Guided cleanup is in the Tools group, not a nav item, and it is not pressed' ($guidedBtn.Count -eq 1 -and $guidedBtn[0].Text -like 'Guided cleanup*' -and $guidedInTools -and $guidedNotNav)
Shot $gd '152-guided-cleanup'
Call $gd 'ShowStep' @(2); Pump 400
$seriesOff = $false; $newestOn = $false
foreach ($r in $gg.Rows) {
  $n = [string]$r.Cells['note'].Value; $on = [bool]$r.Cells['sel'].Value
  if ($n -match 'check before you select it' -and -not $on) { $seriesOff = $true }
  if ($n -match 'newest' -and $on) { $newestOn = $true }
}
V18Check 'families round 1: a numbered series starts unselected and a newest row starts selected' ($seriesOff -and $newestOn -and $gg.Rows.Count -gt 0)
$gm = $gg.ContextMenuStrip
$gtxt = @($gm.Items | % { $_.Text })
V18Check ('families round 1 right-click, not pressed: ' + ($gtxt -join ' | ')) (@($gtxt | ? { $_ -like 'Make separate family*' }).Count -ge 1 -and @($gtxt | ? { $_ -like 'Move to family*' }).Count -ge 1 -and @($gtxt | ? { $_ -eq 'Rename family' }).Count -eq 1)
$gtick = (@($gd.Text) + @($gtxt) + @($gg.Columns | % { $_.HeaderText })) | ? { $_ -match '(?i)\btick' }
V18Check 'the guided window never says tick' (@($gtick).Count -eq 0)
Shot $gd '153-guided-families'
# Step 1 hides the table, so its size stays put when the window is maximized. Step 2 shows it.
$h0g = $gg.Height; $w0g = $gg.Width
MaxOff17 $gd; $gd.WindowState = 'Maximized'; Pump 700
V18Check ('Guided cleanup: maximized, the table follows (' + $w0g + 'x' + $h0g + ' -> ' + $gg.Width + 'x' + $gg.Height + ')') ($gg.Visible -and $gd.WindowState -eq 'Maximized' -and $gg.Height -gt $h0g -and $gg.Width -gt $w0g)
$gd.WindowState = 'Normal'; Pump 400
Call $gd 'ShowStep' @(4); Pump 400
$leave = $false
foreach ($r in $gg.Rows) {
  $cell = $r.Cells['family']
  if ($cell -is [System.Windows.Forms.DataGridViewComboBoxCell] -and $cell.Items.Count -gt 0 -and [string]$cell.Items[$cell.Items.Count - 1] -eq 'Leave it alone') { $leave = $true }
}
V18Check 'families round 2: the family column is open and Leave it alone is last' ($gg.Columns['family'].Visible -and $leave)
Shot $gd '154-guided-families-round-2'
$wheelOn = [bool]$DL.GetMethod('HasCappedWheel').Invoke($null, @($gg))
V18Check 'the guided grid has the capped mouse wheel' $wheelOn
$gd.Close(); $gd.Dispose(); Pump 200

# ---- phase 01: shell, left nav, collapse, header gaps. New shots numbered after 154. ----
function P01Check($name, [bool]$ok) { if (-not $ok) { throw "phase 01 check failed: $name" }; Write-Host "ok  $name" }
Call $f 'ShowTab' @('lib'); Call $f 'CloseDetail' @(); Pump 400
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 400
$navLib = (Get $f '_tabButtons')['lib']
$navDup = (Get $f '_tabButtons')['dup']
$navProj = (Get $f '_tabButtons')['proj']
P01Check 'nav items are Library, Duplicates, Projections, History, Publish' (
  $navLib.Text -eq 'Library' -and $navDup.Text -match '^Duplicates' -and $navProj.Text -match '^Projections' -and
  ((Get $f '_tabButtons')['hist'].Text -eq 'History') -and ((Get $f '_tabButtons')['work'].Text -eq 'Publish') -and
  $navLib.Parent.Controls.GetChildIndex($navLib) -eq 0 -and $navDup.Parent.Controls.GetChildIndex($navDup) -eq 1)
P01Check 'Library is the active nav item' ($navLib.Active -eq $true)
$rightSplit = (Get $f '_rightSplit').psobject.BaseObject
P01Check 'the right details pane is collapsed' ($rightSplit.Panel2Collapsed -eq $true)
$leftSplit = (Get $f '_leftSplit').psobject.BaseObject
P01Check 'the left pane is at least 240 px' ($leftSplit.SplitterDistance -ge 240)
Shot $f '155-library-shell-nav'
$folderNode = $null
$treeP = (Get $f '_folders').psobject.BaseObject
if ($treeP.Nodes.Count -gt 0 -and $treeP.Nodes[0].Nodes.Count -gt 0) { $folderNode = $treeP.Nodes[0].Nodes[0] }
if ($folderNode -ne $null) { $treeP.SelectedNode = $folderNode; Pump 600 }
Shot $f '156-library-folder-selected'
$f.GetType().GetMethod('ToggleScript', $BF).Invoke($f, [object[]]@('FS')) | Out-Null; Pump 700
Shot $f '157-library-local-script-filter'
$f.GetType().GetMethod('ClearScripts', $BF).Invoke($f, @()) | Out-Null; Pump 400
Call $f 'ShowTab' @('dup'); Pump 800; Shot $f '158-nav-duplicates'
P01Check 'Duplicates nav item is active after the click' (((Get $f '_tabButtons')['dup'].Active) -eq $true)
Call $f 'ShowTab' @('proj'); Pump 800; Shot $f '159-nav-projections'
Call $f 'ShowTab' @('hist'); Pump 800; Shot $f '160-nav-history'
Call $f 'ShowTab' @('work'); Pump 600; Shot $f '161-nav-publish'
Call $f 'ShowTab' @('lib'); Pump 400
if ($bushy -ne $null) { Call $f 'ShowDetail' @($bushy); Pump 700; Shot $f '162-details-page'; Call $f 'CloseDetail' @(); Pump 400 }
$toolsHead = (Get $f '_toolsHead').psobject.BaseObject
$foldersHeadP = (Get $f '_foldersHead').psobject.BaseObject
$scriptsHead = (Get $f '_scriptsHead').psobject.BaseObject
$toolsH0 = (Get $f '_toolsSection').psobject.BaseObject.Height
ClickAt $toolsHead 12 12; Pump 300
P01Check 'Tools collapses' ((Get $f '_toolsBody').Visible -eq $false -and (Get $f '_toolsSection').Height -lt $toolsH0)
Shot $f '163-tools-collapsed'
ClickAt $toolsHead 12 12; Pump 300
P01Check 'Tools expands again' ((Get $f '_toolsBody').Visible -eq $true)
ClickAt $foldersHeadP 12 12; Pump 300
P01Check 'Folders collapses' ((Get $f '_foldersBody').Visible -eq $false)
Shot $f '164-folders-collapsed'
ClickAt $foldersHeadP 12 12; Pump 300
ClickAt $scriptsHead 12 12; Pump 300
P01Check 'Scripts collapses' ((Get $f '_scriptsBody').Visible -eq $false)
Shot $f '165-scripts-collapsed'
ClickAt $scriptsHead 12 12; Pump 300
$libHeadP = (Get $f '_libHead').psobject.BaseObject
$libGridP = (Get $f '_grid').psobject.BaseObject
P01Check 'library head gap is at least 12 px with no script filter' (((ScreenRect $libGridP).Top - (ScreenRect $libHeadP).Bottom) -ge 0 -and $libHeadP.Padding.Bottom -ge 12)
$f.Size = New-Object System.Drawing.Size 1000, 600; Pump 500
Shot $f '166-narrow-1000x600'
P01Check 'narrow window still shows the left nav and the library grid' ($navLib.Visible -and $libGridP.Visible -and $f.Width -ge 1000)
$f.Size = New-Object System.Drawing.Size 1360, 840; Pump 400
Shot $f '167-library-default-size'

Remove-Item $f17 -Recurse -Force -ErrorAction SilentlyContinue
Call $f 'RefreshIndex' @(); Pump 4000
Call $f 'ShowTab' @('lib'); Pump 500
Write-Host ("shots in $Out")
$f.Close(); Pump 500
