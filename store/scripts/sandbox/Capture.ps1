# Windows Sandbox ships Windows PowerShell 5.1. Never run the desktop automation on the host.
param([ValidateSet('Auto', 'Light', 'Dark')][string]$Theme = 'Auto')

$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\Capture') {
    throw 'Use store/scripts/Capture-Screenshots.ps1 to run this inside Windows Sandbox.'
}

function Write-CaptureLog([string]$Message) {
    Add-Content -LiteralPath C:\Output\capture.log -Encoding UTF8 -Value "$(Get-Date -Format HH:mm:ss) $Message"
}

function Get-SpecificLanguage([string]$Tag) {
    # Windows normalizes some tags, for example ja-JP to ja and zh-CN to zh-Hans-CN.
    return [Globalization.CultureInfo]::CreateSpecificCulture(($Tag -replace '-(Hans|Latn)-', '-')).Name
}

function Set-CaptureLanguage([string]$Locale) {
    # Set both the app language list and the shell override. These are independent
    # in a guest without the requested MUI pack. Start WinQuickLook only afterwards.
    Set-WinUserLanguageList (New-WinUserLanguageList $Locale) -Force
    Set-WinUILanguageOverride -Language $Locale
    Set-Culture -Culture $Locale
    $preferred = [Windows.System.UserProfile.GlobalizationPreferences,Windows.System.UserProfile,ContentType=WindowsRuntime]::Languages[0]
    $override = (Get-WinUILanguageOverride).Name
    if ((Get-SpecificLanguage $preferred) -ne $Locale -or (Get-SpecificLanguage $override) -ne $Locale) {
        throw "Could not select $Locale (Windows reported $preferred, UI override $override)."
    }
    Write-CaptureLog "Preferred language: $preferred"
}

function New-Backdrop([string]$Mode) {
    $image = New-Object Drawing.Bitmap $area.Width, $area.Height
    $g = [Drawing.Graphics]::FromImage($image)
    try {
        if (Test-Path C:\Capture\Wallpaper.img) {
            $source = [Drawing.Image]::FromFile('C:\Capture\Wallpaper.img')
            try {
                $scale = [Math]::Max($area.Width / $source.Width, $area.Height / $source.Height)
                $w = [int]($scale * $source.Width)
                $h = [int]($scale * $source.Height)
                $g.InterpolationMode = 'HighQualityBicubic'
                $g.DrawImage($source, [Drawing.Rectangle]::new(($area.Width-$w)/2, ($area.Height-$h)/2, $w, $h))
            } finally { $source.Dispose() }
        } else {
            # Soft bands of colour echo the hills in the sample illustration.
            $colors = if ($Mode -eq 'Dark') { '#484482', '#151735', '#766cc3' } else { '#b8cff5', '#f5d3c8', '#897fce' }
            $a, $b, $c = $colors | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }
            $rect = [Drawing.Rectangle]::new(0, 0, $image.Width, $image.Height)
            $brush = [Drawing.Drawing2D.LinearGradientBrush]::new($rect, $a, $b, 35.0)
            $g.FillRectangle($brush, $rect)
            $brush.Dispose()
            $g.SmoothingMode = 'AntiAlias'
            $g.ScaleTransform($image.Width / 1920.0, $image.Height / 1080.0)
            $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(56, $c))
            $g.FillEllipse($brush, -1050, 480, 2600, 1620)
            $g.FillEllipse($brush, 640, 260, 3300, 1900)
            $brush.Dispose()
        }
    } finally { $g.Dispose() }
    return $image
}

function Set-PreviewBounds([IntPtr]$Hwnd, $Width, $Height) {
    $s = $area.Width / 1920.0
    $x = $area.X + ($area.Width - $Width*$s) / 2
    $y = $area.Y + ($area.Height - $Height*$s) / 2
    if (![PreviewTestWindow]::SetWindowPos($Hwnd, [IntPtr]::Zero, $x, $y, $Width*$s, $Height*$s, 0x10)) {
        throw 'Could not position the preview.'
    }
}

function Save-Scene([string]$Name) {
    Write-CaptureLog "Waiting for $Name"
    $title = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $Name)
    Start-Sleep -Milliseconds 700
    $preview = Wait-ExplorerCondition $Name -TimeoutMs 60000 -Probe {
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
        $element = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        if ($element.FindFirst('Descendants', $title)) { $element }
    }
    $extension = [IO.Path]::GetExtension($Name)
    $expected = switch ($extension) {
        '.svg' { 'SVG*' }
        '.pdf' { '1 / 2' }
        '.md'  { 'Markdown*' }
        '.cs'  { 'C#*' }
    }
    if ($expected) {
        Write-CaptureLog "Checking $expected"
        $null = Wait-ExplorerCondition "rendered $Name" -TimeoutMs 35000 -Probe {
            $nodes = $preview.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)
            $nodes | Where-Object { $_.Current.Name -like $expected } | Select-Object -First 1
        }
    } else {
        $pause = Wait-ExplorerCondition 'video controls' -TimeoutMs 15000 -Probe {
            $preview.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new(
                [Windows.Automation.AutomationElement]::AutomationIdProperty, 'PlayPauseButton'))
        }
        Start-Sleep -Milliseconds 1000
        $pause.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        # Invoking Pause can activate the preview and display its keyboard tooltip.
        Start-Sleep -Milliseconds 300
        [void][PreviewTestWindow]::SetForegroundWindow($handle)
        $null = Wait-ExplorerCondition 'Explorer after pausing video' {
            [PreviewTestWindow]::GetForegroundWindow() -eq $handle
        }
    }
    $hwnd = $app.MainWindowHandle
    if ($locale) {
        $button = $preview.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::AutomationIdProperty, 'FullScreen'))
        if (!$button -or $button.Current.Name -cne $job.FullScreen) {
            throw "Expected $locale '$($job.FullScreen)', got '$($button.Current.Name)' for $Name."
        }
        Write-CaptureLog "Verified $locale '$($button.Current.Name)'"
    }
    switch ($extension) {
        '.svg' { Set-PreviewBounds $hwnd 1416 868 }
        '.pdf' { Set-PreviewBounds $hwnd 1332 890 }
        '.md'  { Set-PreviewBounds $hwnd 1090 812 }
        '.cs'  { Set-PreviewBounds $hwnd 1180 886 }
        '.mp4' { Set-PreviewBounds $hwnd 1456 858 }
    }
    # Keep Explorer focused for keyboard input but cover it in every screenshot.
    if (![PreviewTestWindow]::SetWindowPos($back.Handle, $hwnd, 0, 0, 0, 0, 0x13)) {
        throw 'Could not position the backdrop.'
    }
    Start-Sleep -Milliseconds 950
    $app.Refresh()
    if ($app.MainWindowHandle -ne $hwnd -or !$preview.FindFirst('Descendants', $title)) {
        throw "Preview changed while framing $Name"
    }
    if ([Windows.Forms.Screen]::PrimaryScreen.WorkingArea -ne $desktop) { throw 'Sandbox resized during capture.' }
    $shot = [Drawing.Bitmap]::new($area.Width, $area.Height)
    $graphics = [Drawing.Graphics]::FromImage($shot)
    try {
        $graphics.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size)
        $shot.Save("$destination\$([IO.Path]::GetFileNameWithoutExtension($Name)).png", [Drawing.Imaging.ImageFormat]::Png)
    } finally { $graphics.Dispose(); $shot.Dispose() }
    Write-CaptureLog "Saved $Name"
}

try {
    Write-CaptureLog "Starting $Theme"
    . C:\Capture\ExplorerHelpers.ps1
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
    Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Drawing;
public static class PreviewTestWindow {
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
        int x, int y, int width, int height, int flags);

    // Keep the wallpaper responsive while the capture thread waits on UI Automation.
    public static Form Backdrop(Rectangle bounds, Bitmap image) {
        Form form = null;
        using (var ready = new ManualResetEvent(false)) {
            var thread = new Thread(() => {
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual, Bounds = bounds, BackgroundImage = image };
                form.Shown += (s, e) => ready.Set();
                Application.Run(form);
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!ready.WaitOne(5000)) throw new TimeoutException("Wallpaper not ready");
        }
        return form;
    }
}
'@
    [void][PreviewTestWindow]::SetThreadDpiAwarenessContext([IntPtr](-4))
    Copy-Item -LiteralPath C:\Capture\App -Destination C:\WinQuickLook -Recurse
    $runtime = Get-Item "${env:ProgramFiles(x86)}\Microsoft\EdgeWebView\Application\*\msedgewebview2.exe" |
        Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
    if (!$runtime) { throw 'The guest is missing the WebView2 runtime.' }
    $env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = $runtime.DirectoryName
    $env:WEBVIEW2_USER_DATA_FOLDER = "$env:LOCALAPPDATA\WinQuickLook\WebView"
    Write-CaptureLog "Runtime: $runtime"
    Copy-Item -LiteralPath C:\Capture\Samples -Destination C:\Islands -Recurse
    $folder = Get-Item C:\Islands
    $url = ([uri]$folder.FullName).AbsoluteUri
    $files = Get-ChildItem $folder.FullName -File | Sort-Object Name
    foreach ($file in $files) { $file.LastWriteTime = [datetime]'2026-05-18T09:30:00' }
    $keyboard = New-Object -ComObject WScript.Shell
    Start-Sleep -Seconds 2
    $desktop = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    Write-CaptureLog "Working area $desktop"
    $unit = [Math]::Floor([Math]::Min(120, [Math]::Min($desktop.Width / 16.0, $desktop.Height / 9.0)))
    if ($unit -lt 86) { throw 'Enlarge the Windows Sandbox desktop to at least 1376 x 774 usable pixels.' }
    $area = [Drawing.Rectangle]::new($desktop.X, $desktop.Y, 16*$unit, 9*$unit)
    $null = New-Item -Path HKCU:\Software\WinQuickLook -Force
    $modes = if ($Theme -eq 'Auto') { 'Light', 'Dark' } else { $Theme }
    $jobs = if (Test-Path C:\Capture\Languages.json) {
        Get-Content C:\Capture\Languages.json -Raw | ConvertFrom-Json
    } else { [pscustomobject]@{ Language = '' } }
    foreach ($job in $jobs) {
        $locale = $job.Language
        $destination = 'C:\Output'
        if ($locale) {
            if ($locale -notmatch '^[a-z]{2}-[A-Z]{2}$') { throw 'Invalid capture language.' }
            Write-CaptureLog "Switching to $locale"
            $destination = (New-Item -ItemType Directory -Path "C:\Output\$locale").FullName
            Set-CaptureLanguage $locale
        }
        $shell = New-Object -ComObject Shell.Application
        foreach ($mode in $modes) {
            $scenes = $files | Where-Object { $Theme -ne 'Auto' -or (($_.Extension -in '.cs', '.mp4') -eq ($mode -eq 'Dark')) }
            $background = New-Backdrop $mode
            $back = [PreviewTestWindow]::Backdrop($area, $background)
            Set-ItemProperty HKCU:\Software\WinQuickLook Theme $mode
            Write-CaptureLog "Launching $mode"
            $app = Start-Process C:\WinQuickLook\WinQuickLook.exe -WindowStyle Hidden -PassThru
            $shell.Explore($folder.FullName)
            $window = Wait-ExplorerCondition 'Explorer' -TimeoutMs 15000 -Probe {
                $shell.Windows() | Where-Object LocationURL -EQ $url | Select-Object -First 1
            }
            $handle = [IntPtr]$window.HWND
            Start-Sleep -Milliseconds 1000
            [void][PreviewTestWindow]::SetForegroundWindow($handle)
            foreach ($file in $scenes) {
                Select-ExplorerItem $file.Name
                Start-Sleep -Milliseconds 400
                Assert-ExplorerFocus
                $keyboard.SendKeys(' ')
                Save-Scene $file.Name
                Assert-ExplorerFocus
                $keyboard.SendKeys('{ESC}')
                $null = Wait-ExplorerCondition 'closed preview' { $app.MainWindowHandle -eq [IntPtr]::Zero }
            }
            $window.Quit()
            if (!$app.HasExited) { $app.Kill() }
            $app.WaitForExit()
            $back.Close()
            $background.Dispose()
        }
        "Captured $($files.Count) files at $($area.Width)x$($area.Height) $locale (Preview only)" |
            Set-Content "$destination\complete.txt"
    }
} catch {
    $failure = "$_ at $($_.ScriptStackTrace)"
    $failure | Set-Content C:\Output\error.txt -Encoding UTF8
    exit 1
}
