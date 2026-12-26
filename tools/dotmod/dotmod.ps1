# Installs or removes DotMod for Cold Waters, keeping a way back to the plain game.
# Works in Windows PowerShell 5.1. Lives in <game folder>\CWMultiplayer-Tools.
param(
    [ValidateSet('install', 'remove')] [string] $Action = 'install',
    [string] $Game = (Split-Path -Parent $PSScriptRoot),
    [string] $Zip = ''   # Use an already downloaded copy instead of downloading.
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# DotMod 0.4c with its corrected code file, pinned to one exact commit that was checked by hand.
$Commit = '56571e8838d02ca51ca94292c63eed3a77c1053f'
$Url = "https://codeload.github.com/DotModGroup/ColdWaters-DotMod/zip/$Commit"
$FileCount = 6360
$NeededBytes = 3GB
$PlainHash = '3BA8C01323725B8700BB0732BA348E9034F78E124ADB739D78DCC8D93F1CC2BC'
$DotModHash = 'FCBED6E160370CA549ABA1752C23948CCE21198BABFF72BADB8B6384D367B561'

# The only files in the download that can run code. Every other file must be plain data.
$CodeFiles = @{ 'Managed/Assembly-CSharp.dll' = $DotModHash
    'Managed/INIFileParser.dll' = 'F81BA0DD987D46A67B1879EF4EE11C14F32940FF211EACE347A68E42BF272554' }

$data = Join-Path $Game 'ColdWaters_Data'
$managed = Join-Path $data 'Managed'
$code = Join-Path $managed 'Assembly-CSharp.dll'
$modFolder = Join-Path $data 'StreamingAssets\dotmod'
$backupFolder = Join-Path $Game 'CWMultiplayer-Backup'
$backup = Join-Path $backupFolder 'Assembly-CSharp.dll'

function Get-Hash($path) {
    if (Test-Path -LiteralPath $path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } else { '' }
}

function Assert-Ready {
    if (-not (Test-Path -LiteralPath (Join-Path $Game 'ColdWaters.exe'))) {
        throw "ColdWaters.exe is not in $Game. Keep the CWMultiplayer-Tools folder inside the Cold Waters folder."
    }
    if (Get-Process -Name 'ColdWaters' -ErrorAction SilentlyContinue) {
        throw 'Cold Waters is running. Close it and try again.'
    }
}

function Install-DotMod {
    $current = Get-Hash $code
    if ($current -eq $PlainHash) {
        New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null
        Copy-Item -LiteralPath $code -Destination $backup -Force
    }
    elseif ($current -ne $DotModHash) {
        throw 'The game code is neither plain 1.15g nor this DotMod version. Remove other mods or verify the game files in Steam first.'
    }
    if ((Get-Hash $backup) -ne $PlainHash) {
        throw 'There is no good backup of the plain game code. Verify the game files in Steam, then try again.'
    }
    Write-Host "Plain game code backed up to $backupFolder"

    $temporary = ''
    try {
        if (-not $Zip) {
            $drive = New-Object System.IO.DriveInfo ([System.IO.Path]::GetPathRoot($Game))
            if ($drive.AvailableFreeSpace -lt $NeededBytes) {
                throw "Not enough free space on $($drive.Name) About 3 GB is needed."
            }
            $temporary = Join-Path $backupFolder 'dotmod-download.zip'
            Write-Host 'Downloading DotMod from GitHub (about 710 MB)...'
            & "$env:SystemRoot\System32\curl.exe" --fail --location --proto '=https' --retry 3 --output $temporary $Url
            if ($LASTEXITCODE -ne 0) { throw 'The download failed. Check your connection and try again.' }
            $script:Zip = $temporary
        }
        Expand-DotMod $script:Zip
    }
    finally {
        if ($temporary -and (Test-Path -LiteralPath $temporary)) { Remove-Item -LiteralPath $temporary -Force }
    }
    Write-Host ''
    Write-Host 'DONE: DotMod is installed. Start Cold Waters from Steam.' -ForegroundColor Green
}

function Get-EntryHash($entry) {
    $stream = $entry.Open()
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { [System.BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $sha.Dispose(); $stream.Dispose() }
}

# Works out where a file goes, and stops if it would land elsewhere or bring in code that nobody checked.
function Get-CheckedTarget($entry, $prefix, $root) {
    $name = $entry.FullName.Substring($prefix.Length)
    $target = [System.IO.Path]::GetFullPath((Join-Path $data $name))
    if (-not $target.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Unsafe path in the download: $($entry.FullName). Nothing was changed."
    }
    $isCode = $target -match '\.(dll|exe|com|scr|bat|cmd|ps1|vbs|js)$'
    if (($isCode -or $CodeFiles.ContainsKey($name)) -and (Get-EntryHash $entry) -ne $CodeFiles[$name]) {
        throw "The download has a program file that is not the checked one: $name. Nothing was changed."
    }
    $target
}

function Expand-DotMod($path) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $root = [System.IO.Path]::GetFullPath($data) + [System.IO.Path]::DirectorySeparatorChar
    $prefix = "ColdWaters-DotMod-$Commit/ColdWaters_Data/"
    $archive = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        $entries = @($archive.Entries | Where-Object { $_.FullName.StartsWith($prefix) -and $_.Name })
        if ($entries.Count -ne $FileCount) {
            throw "The download has $($entries.Count) files instead of $FileCount. Nothing was changed."
        }
        # Everything is checked before the first file is written.
        $targets = @{}
        foreach ($entry in $entries) { $targets[$entry.FullName] = Get-CheckedTarget $entry $prefix $root }
        # The code file goes last, so a failure part-way leaves the plain game working.
        $codeEntry = $entries | Where-Object { $_.FullName -eq ($prefix + 'Managed/Assembly-CSharp.dll') }
        $rest = $entries | Where-Object { $_ -ne $codeEntry }
        $done = 0
        foreach ($entry in @($rest) + @($codeEntry)) {
            $target = $targets[$entry.FullName]
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($target)) | Out-Null
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
            $done++
            if ($done % 500 -eq 0) { Write-Host "  $done of $FileCount files" }
        }
    }
    finally {
        $archive.Dispose()
    }
    if ((Get-Hash $code) -ne $DotModHash) {
        Copy-Item -LiteralPath $backup -Destination $code -Force
        throw 'The DotMod code file did not match the checked version. The plain game code was put back.'
    }
}

function Remove-DotMod {
    # Deleting through a link could delete files outside the game.
    if ((Test-Path -LiteralPath $modFolder) -and
        ((Get-Item -LiteralPath $modFolder -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
        throw "$modFolder is a link to another folder. Remove the link yourself, then try again."
    }
    if ((Get-Hash $backup) -ne $PlainHash) {
        throw 'The backup is missing or damaged. In Steam, use Properties > Installed Files > Verify integrity instead.'
    }
    Copy-Item -LiteralPath $backup -Destination $code -Force
    foreach ($name in 'INIFileParser.dll', 'INIFileParser.xml', 'Assembly-CSharp.bak') {
        $file = Join-Path $managed $name
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    if (Test-Path -LiteralPath $modFolder) { Remove-Item -LiteralPath $modFolder -Recurse -Force }
    Write-Host ''
    Write-Host 'DONE: DotMod is removed and the plain game is back.' -ForegroundColor Green
}

try {
    Assert-Ready
    if ($Action -eq 'install') { Install-DotMod } else { Remove-DotMod }
}
catch {
    Write-Host ''
    Write-Host "STOPPED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
