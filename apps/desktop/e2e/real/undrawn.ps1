<#
.SYNOPSIS
Opens the bar with the real hotkey again and again and measures what is on the SCREEN, not what the
DOM or IsWindowVisible say: the bar's window rectangle is captured over a magenta backdrop. One
process sends every press, so the gap between a hide and the next show is exact. GitHub runner only.
.EXAMPLE
pwsh -File undrawn.ps1 -Out e2e -Name Flick    # hotkey Alt+Space
#>
param(
    [Parameter(Mandatory)][string]$Out,
    [string]$Name = 'Flick'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Bar {
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, int[] rect);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    /// Alt+Space, the default hotkey.
    public static void Press() {
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x20, 0, 0, UIntPtr.Zero);
        keybd_event(0x20, 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
    }
    /// Fraction of sampled BGRA pixels that are not the magenta backdrop.
    public static double Painted(byte[] px) {
        int n = 0, hit = 0;
        for (int i = 0; i + 3 < px.Length; i += 20, n++)
            if (px[i] < 225 || px[i + 1] > 30 || px[i + 2] < 225) hit++;
        return n == 0 ? 0 : (double)hit / n;
    }
}
'@

[void][Bar]::SetProcessDPIAware()
$hwnd = [Bar]::FindWindow([NullString]::Value, $Name)
if ($hwnd -eq [IntPtr]::Zero) { throw "no window titled $Name" }

function Wait-Ms([int]$ms) {
    $w = [Diagnostics.Stopwatch]::StartNew()
    do {
        [System.Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds ([Math]::Min(10, [Math]::Max(0, $ms - $w.ElapsedMilliseconds)))
    } while ($w.ElapsedMilliseconds -lt $ms)
}
function Get-Painted([string]$Save = '') {
    $r = [int[]]::new(4)
    [void][Bar]::GetWindowRect($hwnd, $r)
    $bmp = New-Object System.Drawing.Bitmap ($r[2] - $r[0]), ($r[3] - $r[1]), ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen($r[0], $r[1], 0, 0, $bmp.Size)
        $d = $bmp.LockBits([System.Drawing.Rectangle]::new(0, 0, $bmp.Width, $bmp.Height), 'ReadOnly', $bmp.PixelFormat)
        $px = [byte[]]::new($d.Stride * $d.Height)
        [Runtime.InteropServices.Marshal]::Copy($d.Scan0, $px, 0, $px.Length)
        $bmp.UnlockBits($d)
        if ($Save) { $bmp.Save((Join-Path $Out $Save), [System.Drawing.Imaging.ImageFormat]::Png) }
        [Bar]::Painted($px)
    }
    finally { $g.Dispose(); $bmp.Dispose() }
}
function Hide-Bar {
    if (-not [Bar]::IsWindowVisible($hwnd)) { return }
    [Bar]::Press()
    $w = [Diagnostics.Stopwatch]::StartNew()
    while ([Bar]::IsWindowVisible($hwnd) -and $w.ElapsedMilliseconds -lt 2000) { Wait-Ms 10 }
}

$back = New-Object System.Windows.Forms.Form
$back.FormBorderStyle = 'None'
$back.StartPosition = 'Manual'
$back.ShowInTaskbar = $false
$back.BackColor = [System.Drawing.Color]::FromArgb(255, 0, 255)
$back.Bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
Hide-Bar
$back.Show(); $back.Activate(); Wait-Ms 500

# Reference: one unhurried open. "Drawn" means at least half of what that open painted.
[Bar]::Press(); Wait-Ms 2000
$open = Get-Painted 'undrawn-reference.png'
Hide-Bar; Wait-Ms 1000
$closed = Get-Painted
if ($open -lt 0.03 -or $closed -gt $open / 4) { throw "capture cannot tell open ($open) from closed ($closed)" }
$need = $closed + ($open - $closed) / 2

# The 12000 ms row covers a bar that has been suspended even with a delayed suspend.
$plan = @(@(50, 30), @(100, 30), @(150, 30), @(300, 30), @(500, 30), @(1000, 30), @(5000, 30), @(12000, 8))
$rows = [System.Collections.Generic.List[string]]::new()
$raw = [System.Collections.Generic.List[string]]::new()
$raw.Add('gap_ms,open,first_pixels_ms,result,old_frame_before_press')
$saved = 0
$total = [Diagnostics.Stopwatch]::StartNew()
foreach ($p in $plan) {
    $gap, $count = $p
    $times = [System.Collections.Generic.List[double]]::new()
    $undrawn = 0; $missed = 0; $stale = 0
    # One open and hide first, so that every open of this row follows a hide by the gap.
    [Bar]::Press(); Wait-Ms 500; Hide-Bar
    for ($i = 1; $i -le $count; $i++) {
        $hidden = [Diagnostics.Stopwatch]::StartNew()
        Wait-Ms ([Math]::Max(0, $gap - 20))
        # An old frame still up would count as the new one.
        $old = (Get-Painted) -ge $need
        if ($old) { $stale++ }
        Wait-Ms ([Math]::Max(0, $gap - $hidden.ElapsedMilliseconds))
        $t = [Diagnostics.Stopwatch]::StartNew()
        [Bar]::Press()
        $drawn = $null
        while ($t.ElapsedMilliseconds -lt 1000) {
            if ((Get-Painted) -ge $need) { $drawn = $t.Elapsed.TotalMilliseconds; break }
            [System.Windows.Forms.Application]::DoEvents()
        }
        $result = 'drawn'
        if ($null -ne $drawn) { $times.Add($drawn) }
        elseif ([Bar]::IsWindowVisible($hwnd)) {
            $result = 'undrawn'; $undrawn++
            if ($saved -lt 5) { $saved++; [void](Get-Painted "undrawn-$gap-$i.png") }
        }
        else { $result = 'not-shown'; $missed++ }
        $raw.Add("$gap,$i,$drawn,$result,$old")
        Wait-Ms 250
        Hide-Bar
    }
    $s = @($times | Sort-Object)
    $at = { param($q) if ($s.Count) { [int]$s[[int][Math]::Ceiling($q * $s.Count) - 1] } else { '-' } }
    $slow = @($s | Where-Object { $_ -gt 250 }).Count
    $rows.Add("| $gap | $count | $undrawn | $missed | $(& $at 0.5) | $(& $at 0.95) | $(& $at 1) | $slow | $stale |")
}
$back.Close()
$md = @(
    '## Is the bar drawn on screen after the hotkey?'
    ''
    "Painted share of the window rectangle: open $('{0:P1}' -f $open), closed $('{0:P1}' -f $closed). Run time $([int]$total.Elapsed.TotalSeconds) s."
    'The runner has no real GPU: a clean table does not disprove the bug on real hardware.'
    ''
    '| Gap hide to show (ms) | Opens | Nothing drawn in 1 s | Window not shown | Median ms | p95 ms | Max ms | Over 250 ms | Old frame still up |'
    '| - | - | - | - | - | - | - | - | - |'
) + $rows
Set-Content -LiteralPath (Join-Path $Out 'undrawn.md') -Value $md -Encoding utf8
Set-Content -LiteralPath (Join-Path $Out 'undrawn.csv') -Value $raw -Encoding utf8
Write-Output ($rows -join "`n")
