# AB Bridges 2024 - Setup: Install (build + install) or Uninstall the add-ins for Revit 2024 and Civil 3D 2024.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$root   = $PSScriptRoot
$navy   = [System.Drawing.Color]::FromArgb(31, 58, 95)
$page   = [System.Drawing.Color]::FromArgb(247, 248, 250)
$revitDir  = Join-Path $env:APPDATA "Autodesk\Revit\Addins\2024"
$civilDir  = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\ABBridges2024.bundle"

$f = New-Object System.Windows.Forms.Form
$f.Text = "AB Bridges 2024 - Setup"
$f.ClientSize = New-Object System.Drawing.Size(620, 470)
$f.StartPosition = "CenterScreen"
$f.FormBorderStyle = "FixedDialog"; $f.MaximizeBox = $false
$f.BackColor = $page
$f.Font = New-Object System.Drawing.Font("Segoe UI", 9)

$head = New-Object System.Windows.Forms.Panel
$head.Dock = "Top"; $head.Height = 52; $head.BackColor = $navy
$t1 = New-Object System.Windows.Forms.Label
$t1.Text = "AB Bridges"; $t1.ForeColor = "White"; $t1.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 13)
$t1.AutoSize = $true; $t1.Location = New-Object System.Drawing.Point(14, 12)
$t2 = New-Object System.Windows.Forms.Label
$t2.Text = "Setup  -  Revit 2024 and Civil 3D 2024"; $t2.ForeColor = [System.Drawing.Color]::FromArgb(175, 192, 214)
$t2.AutoSize = $true; $t2.Location = New-Object System.Drawing.Point(130, 19)
$head.Controls.AddRange(@($t1, $t2))

$cbR = New-Object System.Windows.Forms.CheckBox
$cbR.Text = "Revit 2024"; $cbR.Checked = $true; $cbR.AutoSize = $true; $cbR.Location = New-Object System.Drawing.Point(16, 66)
$cbC = New-Object System.Windows.Forms.CheckBox
$cbC.Text = "Civil 3D 2024"; $cbC.Checked = $true; $cbC.AutoSize = $true; $cbC.Location = New-Object System.Drawing.Point(140, 66)

function Btn($text, $x, $w, $primary) {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $text; $b.Location = New-Object System.Drawing.Point($x, 98); $b.Size = New-Object System.Drawing.Size($w, 32)
    $b.FlatStyle = "Flat"; $b.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 9.5)
    if ($primary) { $b.BackColor = $navy; $b.ForeColor = "White"; $b.FlatAppearance.BorderColor = $navy }
    else { $b.BackColor = "White"; $b.ForeColor = $navy; $b.FlatAppearance.BorderColor = [System.Drawing.Color]::FromArgb(120, 142, 170) }
    return $b
}
$bInstall = Btn "Install" 16 130 $true
$bUninstall = Btn "Uninstall" 154 130 $false
$bClose = Btn "Close" 474 130 $false

$log = New-Object System.Windows.Forms.TextBox
$log.Multiline = $true; $log.ScrollBars = "Vertical"; $log.ReadOnly = $true; $log.BackColor = "White"
$log.Font = New-Object System.Drawing.Font("Consolas", 8.5)
$log.Location = New-Object System.Drawing.Point(16, 142); $log.Size = New-Object System.Drawing.Size(588, 314)

$f.Controls.AddRange(@($head, $cbR, $cbC, $bInstall, $bUninstall, $bClose, $log))

function Say($s) { $log.AppendText($s + "`r`n"); [System.Windows.Forms.Application]::DoEvents() }

function Busy($on) { $bInstall.Enabled = -not $on; $bUninstall.Enabled = -not $on; $bClose.Enabled = -not $on; $f.Cursor = $(if ($on) { "WaitCursor" } else { "Default" }) }

function CheckClosed() {
    $open = @()
    if ($cbR.Checked -and (Get-Process -Name "Revit" -ErrorAction SilentlyContinue)) { $open += "Revit" }
    if ($cbC.Checked -and (Get-Process -Name "acad" -ErrorAction SilentlyContinue)) { $open += "Civil 3D" }
    if ($open.Count -gt 0) {
        [System.Windows.Forms.MessageBox]::Show("Close " + ($open -join " and ") + " first, then press the button again.", "AB Bridges") | Out-Null
        return $false
    }
    return $true
}

function EnsureDotnet() {
    $dir = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
    $env:PATH = "$dir;$env:PATH"; $env:DOTNET_ROOT = $dir
    if (Test-Path (Join-Path $dir "sdk")) { return $true }
    if (Get-Command dotnet -ErrorAction SilentlyContinue) {
        $sdks = & dotnet --list-sdks 2>$null
        if ($sdks) { return $true }
    }
    Say "Downloading the .NET 8 SDK (about 200 MB, only the first time) ..."
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest "https://dot.net/v1/dotnet-install.ps1" -OutFile "$env:TEMP\dotnet-install.ps1" -UseBasicParsing
        & "$env:TEMP\dotnet-install.ps1" -Channel 8.0 -InstallDir $dir | ForEach-Object { Say $_ }
        [Environment]::SetEnvironmentVariable("PATH", "$dir;" + [Environment]::GetEnvironmentVariable("PATH", "User"), "User")
        return $true
    } catch { Say ("Could not install the .NET SDK: " + $_.Exception.Message); return $false }
}

function Build($folder, $name) {
    Say ""
    Say "==== $name ===="
    $proj = Join-Path $root $folder
    if (-not (Test-Path $proj)) { Say "Folder not found: $proj"; return $false }
    Push-Location $proj
    $out = & dotnet build -c Release 2>&1
    $code = $LASTEXITCODE
    Pop-Location
    foreach ($l in $out) { $s = "$l"; if ($s -match "error|installed to|Build succeeded|Build FAILED") { Say $s } }
    if ($code -eq 0) { Say "$name : INSTALLED" } else { Say "$name : FAILED (send a photo of the red lines)" }
    return ($code -eq 0)
}

$bInstall.Add_Click({
    if (-not ($cbR.Checked -or $cbC.Checked)) { return }
    if (-not (CheckClosed)) { return }
    Busy $true; $log.Clear()
    try {
        if (EnsureDotnet) {
            $ok = $true
            if ($cbR.Checked) { $ok = (Build "ABBridgesRevit2024" "Revit 2024") -and $ok }
            if ($cbC.Checked) { $ok = (Build "ABBridgesCivil2024" "Civil 3D 2024") -and $ok }
            Say ""
            if ($ok) { Say "Done. Open Revit 2024 / Civil 3D 2024: the AB Bridges tab is there." }
        }
    } finally { Busy $false }
})

$bUninstall.Add_Click({
    if (-not ($cbR.Checked -or $cbC.Checked)) { return }
    if (-not (CheckClosed)) { return }
    $ans = [System.Windows.Forms.MessageBox]::Show("Remove AB Bridges from the checked programs?", "AB Bridges", "YesNo")
    if ($ans -ne "Yes") { return }
    Busy $true; $log.Clear()
    try {
        if ($cbR.Checked) {
            foreach ($p in @((Join-Path $revitDir "ABBridges.addin"), (Join-Path $revitDir "ABBridges"))) {
                if (Test-Path $p) { Remove-Item $p -Recurse -Force -ErrorAction SilentlyContinue; Say "Removed: $p" } else { Say "Not there: $p" }
            }
        }
        if ($cbC.Checked) {
            if (Test-Path $civilDir) { Remove-Item $civilDir -Recurse -Force -ErrorAction SilentlyContinue; Say "Removed: $civilDir" } else { Say "Not there: $civilDir" }
        }
        Say ""
        Say "Done. AB Bridges is removed from the checked programs."
    } finally { Busy $false }
})

$bClose.Add_Click({ $f.Close() })
[void]$f.ShowDialog()
