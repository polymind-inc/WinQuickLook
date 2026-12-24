# Run from ExplorerPreview.ps1 on an idle interactive desktop.
Add-Type -AssemblyName System.Drawing

function New-GifFrame([int]$Width, [Drawing.Color]$Color) {
    $bitmap = [Drawing.Bitmap]::new($Width, 256)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $stream = [IO.MemoryStream]::new()
    try {
        $graphics.Clear($Color)
        $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Gif)
        return ,$stream.ToArray()
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
        $stream.Dispose()
    }
}

function New-LoopingGif([string]$Path, [int]$Width) {
    $red = New-GifFrame $Width Red
    $blue = New-GifFrame $Width Blue
    # GDI+ encodes solid fills with the same global palette and an 8-byte frame control block.
    $offset = 13 + 3 * (2 -shl ($red[10] -band 7))
    if ($red[$offset] -ne 0x21 -or $red[$offset + 1] -ne 0xf9 -or $red[$offset + 8] -ne 0x2c -or
        ![Linq.Enumerable]::SequenceEqual([byte[]]$red[0..($offset-1)], [byte[]]$blue[0..($offset-1)])) {
        throw 'Unexpected GIF encoder layout'
    }
    $red[$offset + 4] = $blue[$offset + 4] = 25
    $loop = @(0x21, 0xff, 11) + [Text.Encoding]::ASCII.GetBytes('NETSCAPE2.0') + @(3, 1, 0, 0, 0)
    $bytes = $red[0..($offset-1)] + $loop + $red[$offset..($red.Length-2)] + $blue[$offset..($blue.Length-1)]
    [IO.File]::WriteAllBytes($Path, $bytes)
}

function Get-GifBounds([string]$Name) {
    $file = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $image = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Image)
    $condition = [System.Windows.Automation.AndCondition]::new($file, $image)
    for ($i = 0; $i -lt 25; $i++) {
        $app.Refresh()
        if ($app.HasExited) { throw 'WinQuickLook exited unexpectedly' }
        if ($app.MainWindowHandle) {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
            $element = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($element -and !$element.Current.IsOffscreen) {
                $bounds = $element.Current.BoundingRectangle
                if ($bounds.Width -gt 0 -and $bounds.Height -gt 0) { return $bounds }
            }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Expected a visible image for $Name"
}

function Assert-GifFrames([string]$Name, [bool]$Animated) {
    # The center of the window can be above a very wide image because of the title bar.
    $bounds = Get-GifBounds $Name
    $pixel = [Drawing.Bitmap]::new(1, 1)
    $graphics = [Drawing.Graphics]::FromImage($pixel)
    try {
        $last = ''
        $changes = 0
        for ($i = 0; $i -lt 30; $i++) {
            if ([PreviewTestWindow]::GetForegroundWindow() -ne $handle) { throw 'Test folder lost focus' }
            $graphics.CopyFromScreen([int]($bounds.Left + $bounds.Width / 2), [int]($bounds.Top + $bounds.Height / 2),
                0, 0, $pixel.Size)
            $color = $pixel.GetPixel(0, 0)
            if ($color.R -gt 180 -and $color.B -lt 80) { $frame = 'red' }
            elseif ($color.B -gt 180 -and $color.R -lt 80) { $frame = 'blue' }
            else { throw "Unexpected GIF frame $color" }
            if ($last -and $frame -ne $last) { $changes++ }
            $last = $frame
            Start-Sleep -Milliseconds 65
        }
        if (($Animated -and $changes -lt 4) -or (!$Animated -and ($changes -or $last -ne 'red'))) {
            throw "Unexpected GIF playback ($changes changes)"
        }
        Write-Output "GIF $name passed ($changes frame changes)"
    } finally {
        $graphics.Dispose()
        $pixel.Dispose()
    }
}

$files = @('Static.gif', 'Loop.gif', 'Wide.gif')
try {
    [IO.File]::WriteAllBytes((Join-Path $folder.FullName $files[0]), (New-GifFrame 256 Red))
    New-LoopingGif (Join-Path $folder.FullName $files[1]) 256
    New-LoopingGif (Join-Path $folder.FullName $files[2]) 5120
    Start-Sleep -Milliseconds 800
    foreach ($name in $files) {
        $window.Document.SelectItem($window.Document.Folder.ParseName($name), 29)
        Start-Sleep -Milliseconds 700
        if ($name -eq $files[0]) { Send-ExplorerKey ' ' 700 }
        Assert-GifFrames $name ($name -ne $files[0])
    }
    foreach ($name in 'First.txt', 'Loop.gif', 'Second.txt', 'Wide.gif', 'First.txt') {
        $window.Document.SelectItem($window.Document.Folder.ParseName($name), 29)
        Start-Sleep -Milliseconds 60
    }
    Assert-Preview 'First.txt'
    $window.Document.SelectItem($window.Document.Folder.ParseName('Loop.gif'), 29)
    Start-Sleep -Milliseconds 700
    Assert-GifFrames 'Loop.gif' $true
    Send-ExplorerKey '{ESC}'
    Assert-Preview
    foreach ($name in $files) {
        $stream = [IO.File]::Open((Join-Path $folder.FullName $name), 'Open', 'ReadWrite', 'None')
        $stream.Dispose()
    }
} finally {
    foreach ($name in $files) {
        Remove-Item -LiteralPath (Join-Path $folder.FullName $name) -ErrorAction SilentlyContinue
    }
}
