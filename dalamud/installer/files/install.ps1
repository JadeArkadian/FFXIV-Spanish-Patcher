# Installs the bundled plugin into Dalamud on Windows, offline. install.py and install.js do the same.
# Dalamud's files are edited as text, one insertion each, so everything else in them stays byte for byte.
# Written for Windows PowerShell 5.1. Keep this file ASCII: 5.1 misreads anything else without a BOM.
$ErrorActionPreference = 'Stop'
$name = 'FFXIVSpanishTranslationManager'
$listType = 'System.Collections.Generic.List`1[[Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud]], System.Private.CoreLib'
$entryType = 'Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud'
$latin1 = [Text.Encoding]::GetEncoding(28591) # One character per byte: what is read is written back untouched.
$quiet = $env:FFXIVES_QUIET -eq '1'
$messages = @{}
foreach ($line in [IO.File]::ReadAllLines("$PSScriptRoot\messages.txt")) {
    $key, $value = $line -split '=', 2
    $messages[$key] = $value
}
$repository = $messages['repository']
$banner = [IO.File]::ReadAllLines("$PSScriptRoot\banner.txt") # Ten lines of picture, then the glint.
$escape = [string][char]27
# With enough room, only what is below the crystal scrolls, so the glint can be repeated in place.
$pinned = -not $quiet -and $Host.UI.SupportsVirtualTerminal -and -not [Console]::IsInputRedirected -and
    -not [Console]::IsOutputRedirected -and [Console]::WindowHeight -ge 20

# Runs an action behind an animated line, which ends with its outcome.
function Step([string]$key, [scriptblock]$action, [string]$detail = '') {
    if ($quiet) { return & $action }
    foreach ($code in 0xB7, 0x2022, 0x25CF, 0x2022, 0xB7, 0x2022, 0x25CF, 0x2022) {
        Write-Host "`r  $([char]$code) " -ForegroundColor Blue -NoNewline
        Write-Host $messages[$key] -NoNewline
        Start-Sleep -Milliseconds 60
    }
    $mark, $color = 0xD7, 'Red'
    try {
        $result = & $action
        $mark, $color = 0x221A, 'Green'
    } finally {
        Write-Host "`r  $([char]$mark) " -ForegroundColor $color -NoNewline
        Write-Host $messages[$key]
    }
    if ($detail) { Write-Host "    $([char]0x2514) $detail" -ForegroundColor DarkGray }
    return $result
}

# Reads an answer, repeating the glint every few seconds until a key is pressed.
function Read-Answer {
    while ($pinned) {
        for ($i = 0; $i -lt 80; $i++) {
            if ([Console]::KeyAvailable) { return [Console]::ReadLine() }
            Start-Sleep -Milliseconds 50
        }
        foreach ($frame in $banner[10..($banner.Count - 1)]) {
            Write-Host "${escape}7${escape}[12;1H$frame${escape}8" -NoNewline
            Start-Sleep -Milliseconds 40
        }
    }
    return [Console]::ReadLine()
}

# Shows a message and, when it has a question, returns whether the answer was yes.
function Show([string]$key, [string]$color, [string]$detail = '') {
    if ($quiet) { Write-Host $key $detail; return $false }
    Write-Host
    Write-Host ($messages[$key] -replace '(.{1,74})(?: |$)', "  `$1`n") -ForegroundColor $color -NoNewline
    if ($detail) { Write-Host "  $detail" -ForegroundColor DarkGray }
    Write-Host
    $question = $messages["$key`?"]
    if ($question) {
        Write-Host '  > ' -ForegroundColor Blue -NoNewline
        Write-Host "$question " -NoNewline
        Write-Host "($($messages['choice'])) " -ForegroundColor DarkGray -NoNewline
        $answer = Read-Answer
        Write-Host
        # Null means there is nobody to answer.
        return $null -ne $answer -and $answer -notmatch '^\s*n'
    }
    if ($key -ne 'cancelled') {
        Write-Host "  $($messages['exit']) " -ForegroundColor DarkGray -NoNewline
        [void](Read-Answer)
    }
    return $false
}

function Test-Repository([string]$text) {
    $config = $text -replace '^\xEF\xBB\xBF', '' | ConvertFrom-Json
    $list = $config.ThirdRepoList
    if ($list -and $list -isnot [array]) { $list = $list.'$values' }
    return @($list | Where-Object { $_.Url -ceq $repository -and $_.IsEnabled -eq $true }).Count -gt 0
}

function Add-Repository([string]$text) {
    if (Test-Repository $text) { return $text }
    $entry = '{"$type":"' + $entryType + '","Url":"' + $repository + '","IsEnabled":true}'
    $disabled = [regex]::Match($text, '\{[^{}]*"Url"\s*:\s*"' + [regex]::Escape($repository) + '"[^{}]*\}')
    $values = [regex]::Match($text, '"ThirdRepoList"\s*:\s*(?:\{\s*"\$type"\s*:\s*"[^"]*"\s*,\s*"\$values"\s*:\s*)?\[(?=\s*(\])?)')
    if ($disabled.Success) {
        $enabled = $disabled.Value -replace '("IsEnabled"\s*:\s*)false', '${1}true'
        $result = $text.Remove($disabled.Index, $disabled.Length).Insert($disabled.Index, $enabled)
    } elseif ($values.Success) {
        if (-not $values.Groups[1].Success) { $entry += ',' }
        $result = $text.Insert($values.Index + $values.Length, $entry)
    } else {
        # Dalamud reads the type of an object only when it comes first.
        $start = [regex]::Match($text, '^(?:\xEF\xBB\xBF)?\s*\{(?:\s*"\$type"\s*:\s*"[^"]*"\s*,)?').Length
        $result = $text.Insert($start, '"ThirdRepoList":{"$type":"' + $listType + '","$values":[' + $entry + ']},')
    }
    if (-not (Test-Repository $result)) { throw 'ThirdRepoList' }
    return $result
}

# The id Dalamud knows the installed plugin by, or a new one. It ties it to the user's collections.
function Get-PluginId([string]$plugin) {
    if (Test-Path -LiteralPath $plugin) {
        foreach ($file in Get-ChildItem -LiteralPath $plugin -Filter "$name.json" -Recurse) {
            try {
                $manifest = [IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json
                # Uninstalled from the game: Dalamud remembers that id as turned off.
                if (-not $manifest.ScheduledForDeletion -and $manifest.WorkingPluginId) { return [guid]$manifest.WorkingPluginId }
            } catch {
                # Damaged: it is about to be replaced.
            }
        }
    }
    return [guid]::NewGuid()
}

# Unpacks the plugin the way Dalamud's own installer leaves it, and returns its version.
function Expand-Plugin([string]$staging, [string]$plugin) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $package = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter "$name-*.zip")[0].FullName
    [IO.Compression.ZipFile]::ExtractToDirectory($package, $staging)
    $path = "$staging\$name.json"
    $text = [IO.File]::ReadAllText($path)
    $manifest = $text | ConvertFrom-Json
    if ($manifest.InternalName -cne $name -or $manifest.AssemblyVersion -notmatch '^\d+(\.\d+){3}$' -or
        -not (Test-Path -LiteralPath "$staging\$name.dll")) { throw "$name.json" }
    # Where updates come from, and the id of this installation.
    $added = '"InstalledFromUrl":"' + $repository + '","WorkingPluginId":"' + (Get-PluginId $plugin) + '",'
    [IO.File]::WriteAllText($path, $text.Insert($text.IndexOf('{') + 1, $added))
    return $manifest.AssemblyVersion
}

# Prepares Dalamud, replacing the plugin when it is already there.
function Install([string]$root, [string]$config) {
    $plugin = "$root\installedPlugins\$name"
    $original = $latin1.GetString([IO.File]::ReadAllBytes($config))
    $updated = Add-Repository $original
    # Beside installedPlugins: same disk, and out of what Dalamud scans.
    $staging = "$root\.$name.ffxives.tmp"
    $old = "$root\.$name.ffxives.old"
    $temporary = "$config.ffxives.tmp"
    foreach ($leftover in $staging, $old) {
        if (Test-Path -LiteralPath $leftover) { Remove-Item -LiteralPath $leftover -Recurse -Force }
    }
    try {
        $version = Step 'prepare' { Expand-Plugin $staging $plugin }
        if ($updated -cne $original) {
            [void](Step 'updates' {
                [IO.File]::WriteAllBytes($temporary, $latin1.GetBytes($updated))
                [IO.File]::Replace($temporary, $config, "$config.ffxives.bak")
            })
        }
        try {
            if (Test-Path -LiteralPath $plugin) { [IO.Directory]::Move($plugin, $old) }
            [void](Step 'copy' {
                [void][IO.Directory]::CreateDirectory($plugin)
                [IO.Directory]::Move($staging, "$plugin\$version")
            } "v$version")
        } catch {
            # The user gets their files back.
            if ($updated -cne $original) { [IO.File]::WriteAllBytes($config, $latin1.GetBytes($original)) }
            if (Test-Path -LiteralPath $old) {
                if (Test-Path -LiteralPath $plugin) { Remove-Item -LiteralPath $plugin -Recurse -Force }
                [IO.Directory]::Move($old, $plugin)
            }
            throw
        }
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue }
    } finally {
        foreach ($leftover in $staging, $temporary) {
            if (Test-Path -LiteralPath $leftover) { Remove-Item -LiteralPath $leftover -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }
}

if (-not $quiet) {
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    Clear-Host
    Write-Host
    # The crystal of banner.txt, one line at a time. A console in legacy mode cannot draw it.
    if ($Host.UI.SupportsVirtualTerminal) {
        foreach ($line in $banner) {
            Write-Host $line
            Start-Sleep -Milliseconds 40
        }
    }
    if ($pinned) { Write-Host "${escape}[13r${escape}[13;1H" -NoNewline } else { Write-Host }
    Write-Host "  $($messages['title'])" -ForegroundColor DarkGray
    Write-Host
}
try {
    $root = "$env:APPDATA\XIVLauncher"
    $config = "$root\dalamudConfig.json"
    if (-not (Test-Path -LiteralPath $root)) {
        if (Show 'missing' 'Yellow') { Start-Process $messages['launcher'] }
        exit 1
    }
    if (-not (Test-Path -LiteralPath $config)) {
        [void](Show 'unused' 'Yellow')
        exit 1
    }
    [void](Step 'find' {} $root)
    # Dalamud reads its files only when the game starts, and writes its settings over whatever is there.
    while (Step 'closed' { Get-Process -Name 'ffxiv_dx11' -ErrorAction SilentlyContinue }) {
        if (-not (Show 'running' 'Yellow')) {
            [void](Show 'cancelled' 'DarkGray')
            exit 1
        }
    }
    try { Install $root $config }
    catch {
        [void](Show 'failed' 'Red' $_.Exception.Message)
        exit 1
    }
    if (Show 'done' 'Green') { Start-Process $messages['guide'] }
    exit 0
} finally {
    if ($pinned) { Write-Host "${escape}7${escape}[r${escape}8" -NoNewline }
}
