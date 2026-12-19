<#
.SYNOPSIS
OS-level input the WebDriver session cannot send: the global hotkey, a click on the tray icon,
and a full-screen screenshot; plus WebView2 diagnostics. Called by run.mjs on the GitHub runner only.
.EXAMPLE
pwsh -File input.ps1 -Hotkey Alt+Space
pwsh -File input.ps1 -Tray Right -Name Flick
pwsh -File input.ps1 -Screenshot e2e/desktop.png
pwsh -File input.ps1 -Diag e2e/diag.txt -Identifier dev.akshitbansal.flick
pwsh -File input.ps1 -Windows   # desktop-shell windows: visible, foreground, title (tab-separated), then FG line
#>
param(
    [string]$Hotkey = '',
    [ValidateSet('', 'Left', 'Right')][string]$Tray = '',
    [string]$Name = 'Flick',
    [string]$Screenshot = '',
    [string]$Diag = '',
    [string]$Identifier = '',
    [switch]$Windows,
    [int]$Sample = 0,
    [switch]$Procs,
    [switch]$Events
)
$ErrorActionPreference = 'Stop'

if ($Diag) {
    # What the WebView2 browser processes were started with, who listens where, and the port file
    # WebView2 writes into Tauri's user data folder.
    $out = [System.Collections.Generic.List[string]]::new()
    foreach ($name in 'desktop-shell.exe', 'msedgewebview2.exe') {
        $out.Add("## $name processes (pid, parent, command line)")
        Get-CimInstance Win32_Process -Filter "Name='$name'" |
            ForEach-Object { $out.Add("$($_.ProcessId) $($_.ParentProcessId) $($_.CommandLine)") }
    }
    $out.Add('## listening TCP ports (address:port pid name)')
    Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | ForEach-Object {
        $p = Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue
        $out.Add("$($_.LocalAddress):$($_.LocalPort) $($_.OwningProcess) $($p.Name)")
    }
    $file = Join-Path $env:LOCALAPPDATA "$Identifier\EBWebView\DevToolsActivePort"
    $out.Add("## $file")
    if (Test-Path -LiteralPath $file) { Get-Content -LiteralPath $file | ForEach-Object { $out.Add($_) } } else { $out.Add('absent') }
    Set-Content -LiteralPath $Diag -Value $out -Encoding utf8
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class E2eInput {
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    public static void Chord(byte[] vks) {
        foreach (var v in vks) keybd_event(v, 0, 0, UIntPtr.Zero);
        for (int i = vks.Length - 1; i >= 0; i--) keybd_event(vks[i], 0, 2, UIntPtr.Zero);
    }
    public static void Click(int x, int y, bool right) {
        SetCursorPos(x, y);
        uint down = right ? 0x0008u : 0x0002u;
        mouse_event(down, 0, 0, 0, UIntPtr.Zero);
        mouse_event(down * 2, 0, 0, 0, UIntPtr.Zero);
    }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    /// One line per top-level window of `pids`: visible, foreground (1/0) and title, tab-separated.
    public static string[] Windows(uint[] pids) {
        var fg = GetForegroundWindow();
        var list = new System.Collections.Generic.List<string>();
        EnumWindows((h, l) => {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (Array.IndexOf(pids, pid) >= 0) {
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(h, sb, 256);
                list.Add((IsWindowVisible(h) ? "1" : "0") + "\t" + (h == fg ? "1" : "0") + "\t" + sb);
            }
            return true;
        }, IntPtr.Zero);
        // Last line: the OS foreground window of any process (FG, pid, process name, title).
        uint fpid = 0;
        var title = new System.Text.StringBuilder(256);
        string process = "";
        if (fg != IntPtr.Zero) {
            GetWindowThreadProcessId(fg, out fpid);
            GetWindowText(fg, title, 256);
            try { process = System.Diagnostics.Process.GetProcessById((int)fpid).ProcessName; } catch (ArgumentException) { }
        }
        list.Add("FG\t" + fpid + "\t" + process + "\t" + title);
        return list.ToArray();
    }
}
'@

if ($Windows) {
    $pids = [uint32[]]@(Get-Process -Name desktop-shell -ErrorAction SilentlyContinue | ForEach-Object Id)
    [E2eInput]::Windows($pids) | ForEach-Object { Write-Output $_ }
}

if ($Hotkey) {
    # Same mapping as scripts/measure.ps1.
    $vks = foreach ($part in $Hotkey.Split('+')) {
        switch -Regex ($part.Trim()) {
            '^(Alt|Option)$' { 0x12 }
            '^(Ctrl|Control)$' { 0x11 }
            '^Shift$' { 0x10 }
            '^(Win|Super|Meta|Cmd)$' { 0x5B }
            '^Space$' { 0x20 }
            '^[A-Za-z0-9]$' { [int][char]$part.Trim().ToUpperInvariant() }
            default { throw "Unsupported hotkey part: $part" }
        }
    }
    [E2eInput]::Chord([byte[]]@($vks))
}

if ($Sample -gt 0) {
    # DIAG: every 100 ms, is the launcher (title $Name) visible, and who has the foreground.
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalMilliseconds -lt $Sample) {
        $pids = [uint32[]]@(Get-Process -Name desktop-shell -ErrorAction SilentlyContinue | ForEach-Object Id)
        $lines = [E2eInput]::Windows($pids)
        $vis = @($lines | Where-Object { $_ -like "1`t*`t$Name" }).Count -gt 0
        $f = (@($lines | Where-Object { $_ -like "FG`t*" }) | Select-Object -Last 1).Split("`t")
        Write-Output ("{0:HH:mm:ss.fff} visible={1} fg={2} '{3}'" -f (Get-Date), [int]$vis, $f[2], $f[3])
        Start-Sleep -Milliseconds 100
    }
}

if ($Procs) {
    # DIAG: every msedgewebview2 of this app (the one without --type= is the browser process).
    Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" |
        Where-Object { $_.CommandLine -like "*$Identifier*" } | ForEach-Object {
            $kind = if ($_.CommandLine -match '--type=(\S+)') { $Matches[1] } else { 'BROWSER' }
            Write-Output "$($_.ProcessId) start=$($_.CreationDate.ToString('HH:mm:ss.fff')) $kind"
        }
    Get-Process -Name desktop-shell -ErrorAction SilentlyContinue |
        ForEach-Object { Write-Output "$($_.Id) start=$($_.StartTime.ToString('HH:mm:ss.fff')) desktop-shell" }
}

if ($Events) {
    try {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-2) } -ErrorAction Stop |
            Where-Object { $_.ProviderName -in 'Application Error', 'Windows Error Reporting' } |
            ForEach-Object { "$($_.TimeCreated) $($_.ProviderName) $(($_.Message -replace '\s+', ' '))" }
    }
    catch { Write-Output "events: $_" }
}

if ($Tray) {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $ae = [System.Windows.Automation.AutomationElement]
    $buttons = New-Object System.Windows.Automation.PropertyCondition(
        $ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    # Taskbar, the Windows 10 overflow flyout and the Windows 11 overflow flyout.
    $hosts = 'Shell_TrayWnd', 'NotifyIconOverflowWindow', 'TopLevelWindowForOverflowXamlIsland'
    function Find-Buttons {
        foreach ($class in $hosts) {
            $cond = New-Object System.Windows.Automation.PropertyCondition($ae::ClassNameProperty, $class)
            foreach ($w in $ae::RootElement.FindAll('Children', $cond)) {
                foreach ($b in $w.FindAll('Descendants', $buttons)) { $b }
            }
        }
    }
    # The tray tooltip is exactly the product name; "Flick Settings - 1 running window" is the
    # Settings taskbar button in the same Shell_TrayWnd tree, and right-clicking that opens a jump list.
    function Find-Icon {
        Find-Buttons | Where-Object { $_.Current.Name -eq $Name -and -not $_.Current.IsOffscreen } | Select-Object -First 1
    }
    $icon = Find-Icon
    if (-not $icon) {
        # Hidden in the overflow: open it with the chevron, then look again.
        $chevron = Find-Buttons | Where-Object { $_.Current.Name -match 'hidden icons|Notification Chevron' } | Select-Object -First 1
        if ($chevron) {
            $r = $chevron.Current.BoundingRectangle
            [E2eInput]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $false)
            Start-Sleep -Milliseconds 800
            $icon = Find-Icon
        }
    }
    if (-not $icon) {
        $seen = (Find-Buttons | ForEach-Object { $_.Current.Name }) -join ' | '
        Write-Error "Tray icon '$Name' not found. Buttons seen: $seen"
        exit 3
    }
    $r = $icon.Current.BoundingRectangle
    [E2eInput]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $Tray -eq 'Right')
    Write-Output "Clicked tray icon '$($icon.Current.Name)' ($Tray)"
}

if ($Screenshot) {
    Add-Type -AssemblyName System.Drawing, System.Windows.Forms
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
        $bmp.Save($Screenshot, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $g.Dispose(); $bmp.Dispose() }
}
