# Shared by Check.ps1 and the standalone Explorer smoke test.
function Test-ExplorerPrerequisites([string]$OfficeSamples) {
    if (Get-Process -Name WinQuickLook -ErrorAction SilentlyContinue) {
        throw 'Exit WinQuickLook from the tray before running the Explorer smoke test.'
    }
    if ($OfficeSamples) {
        $path = (Resolve-Path -LiteralPath $OfficeSamples).Path
        foreach ($name in 'sample.docx', 'sample.xlsx', 'sample.pptx') {
            if (!(Test-Path -LiteralPath (Join-Path $path $name) -PathType Leaf)) {
                throw "Missing $name in the Office samples folder."
            }
        }
        return $path
    }
}

# Register only files we created. The parent removes them after the app exits.
function New-ExplorerSample([hashtable]$Context, [string]$Name, [byte[]]$Bytes, [string]$Source) {
    $path = Join-Path $Context.Folder.FullName $Name
    if ($Source) {
        [IO.File]::Copy($Source, $path, $false)
        $Context.CreatedFiles.Add($path)
        return
    }
    $stream = [IO.File]::Open($path, 'CreateNew', 'Write', 'None')
    try {
        $Context.CreatedFiles.Add($path)
        $stream.Write($Bytes, 0, $Bytes.Length)
    } finally {
        $stream.Dispose()
    }
}

# A synchronous COM or UI Automation call cannot be interrupted. Discard late results.
function Wait-ExplorerCondition([string]$Description, [scriptblock]$Probe, [int]$TimeoutMs = 3000) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.ElapsedMilliseconds -lt $TimeoutMs) {
        $app.Refresh()
        if ($app.HasExited) { throw "WinQuickLook exited while waiting for $Description" }
        $result = & $Probe
        $remaining = $TimeoutMs - $timer.ElapsedMilliseconds
        if ($remaining -le 0) { break }
        if ($result) { return $result }
        Start-Sleep -Milliseconds ([Math]::Min(100, [int]$remaining))
    }
    throw [TimeoutException]::new("Timed out waiting for $Description (HWND $($app.MainWindowHandle))")
}

function Assert-ExplorerFocus {
    if ($window.LocationURL -ne $url) { throw [InvalidOperationException]::new('Test folder changed.') }
    $foreground = [PreviewTestWindow]::GetForegroundWindow()
    if ($foreground -ne $handle) {
        throw [InvalidOperationException]::new("Test folder lost focus (expected HWND $handle, foreground $foreground).")
    }
}

function Select-ExplorerItem([string]$Name) {
    $path = Join-Path $folder.FullName $Name
    $null = Wait-ExplorerCondition "Explorer selection of $Name" {
        Assert-ExplorerFocus
        $view = $window.Document
        $item = $view.Folder.ParseName($Name)
        if (!$item) { return }
        # Select, deselect others, scroll into view and focus the item.
        $null = $view.SelectItem($item, 29)
        $selection = $view.SelectedItems()
        $selection.Count -eq 1 -and $selection.Item(0).Path -eq $path
    }
}

function Assert-FileReleased([string]$Path) {
    # The window can hide before Reactor detaches the previous session.
    $null = Wait-ExplorerCondition "exclusive access to $Path" {
        try {
            [IO.File]::Open($Path, 'Open', 'ReadWrite', 'None').Dispose()
            return $true
        } catch [IO.IOException] {
            if (($_.Exception.HResult -band 0xffff) -ne 32) { throw } # ERROR_SHARING_VIOLATION
        }
    }
}
