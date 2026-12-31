# Run from ExplorerPreview.ps1 on an idle interactive desktop.
param([hashtable]$Context)

$ErrorActionPreference = 'Stop'
if (!$Context) { throw [InvalidOperationException]::new('Run ExplorerPreview.ps1 -Gif.') }
$folder, $app, $window, $handle, $url = $Context.Folder, $Context.App, $Context.Window, $Context.Handle, $Context.Url
Assert-ExplorerFocus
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

function New-LoopingGif([int]$Width) {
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
    return ,([byte[]]$bytes)
}

function Assert-GifFrames([string]$Name, [bool]$Animated) {
    # The center of the window can be above a very wide image because of the title bar.
    $bounds = Get-PreviewImageBounds $Name
    # UI Automation can expose the element just before the first frame is painted.
    Start-Sleep -Milliseconds 100
    $pixel = [Drawing.Bitmap]::new(1, 1)
    $graphics = [Drawing.Graphics]::FromImage($pixel)
    try {
        $last = ''
        $changes = 0
        for ($i = 0; $i -lt 30; $i++) {
            Assert-ExplorerFocus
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
New-ExplorerSample $Context $files[0] (New-GifFrame 256 Red)
New-ExplorerSample $Context $files[1] (New-LoopingGif 256)
New-ExplorerSample $Context $files[2] (New-LoopingGif 5120)
foreach ($name in $files) {
    Select-ExplorerItem $name
    if ($name -eq $files[0]) { Send-ExplorerKey ' ' }
    Assert-GifFrames $name ($name -ne $files[0])
}
foreach ($name in 'First.txt', 'Loop.gif', 'Second.txt', 'Wide.gif', 'First.txt') {
    Select-ExplorerItem $name
    Start-Sleep -Milliseconds 60
}
Assert-Preview 'First.txt'
Select-ExplorerItem 'Loop.gif'
Assert-GifFrames 'Loop.gif' $true
# After several replacements, only the current viewer should handle zoom shortcuts.
$preview = $app.MainWindowHandle
$width = (Get-PreviewImageBounds 'Loop.gif').Width
[void][PreviewTestWindow]::SetForegroundWindow($preview)
$null = Wait-ExplorerCondition 'preview focus' { [PreviewTestWindow]::GetForegroundWindow() -eq $preview }
Send-PreviewKey '^{+}'
$null = Wait-ExplorerCondition 'one zoom step' {
    [Math]::Abs((Get-PreviewImageBounds 'Loop.gif').Width - $width * 1.25) -le 2
}
Send-PreviewKey '^0'
$null = Wait-ExplorerCondition 'fit image' {
    [Math]::Abs((Get-PreviewImageBounds 'Loop.gif').Width - $width) -le 2
}
Send-PreviewKey '{ESC}'
Assert-Preview
foreach ($name in $files) {
    Assert-FileReleased (Join-Path $folder.FullName $name)
}
