param(
    [string]$Configuration = "Release",
    [string]$CorePath,
    [string]$OutputDirectory,
    [switch]$GitHubPrerelease
)

$ErrorActionPreference = "Stop"
$expectedCore = "4920EA3719DE833F80A8203CB03847346BA8B74DADF897279E8135E63C55E2ED"
$defaultOutput = "dist\thunderstore-rehearsal"
$packageSuffix = ""
if ($GitHubPrerelease) {
    $expectedCore = "1F0C1AD5CFD0C661403FB6175FA024CCA8264426FEF4DB29FB0432D8EBDD33BD"
    $defaultOutput = "dist\github-prerelease"
    $packageSuffix = "-pre"
}
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $CorePath) {
    $CorePath = Join-Path $repoRoot "bin\$Configuration\net6.0\Emberglass.dll"
}
$core = Get-Item -LiteralPath $CorePath
if ((Get-FileHash -LiteralPath $core.FullName -Algorithm SHA256).Hash -ne $expectedCore) {
    throw "Unqualified Emberglass.dll at $($core.FullName). Expected SHA-256 $expectedCore."
}

[xml]$project = Get-Content -LiteralPath (Join-Path $repoRoot "Emberglass.csproj") -Raw
$version = ($project.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
$manifest = Get-Content -LiteralPath (Join-Path $repoRoot "manifest.json") -Raw | ConvertFrom-Json
if ($version -cne "0.5.0" -or $manifest.version_number -cne $version) {
    throw "The project and package manifest must both specify 0.5.0 for this candidate."
}

$files = @("Emberglass.dll", "manifest.json", "README.md", "CHANGELOG.md", "icon.png")
$commit = git -C $repoRoot rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw "Cannot resolve the release commit." }

function Copy-ReleaseBlob($name, $destination) {
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = "git"
    $info.WorkingDirectory = $repoRoot
    $info.Arguments = "cat-file blob ${commit}:$name"
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($info)
    try {
        $process.StandardOutput.BaseStream.CopyTo($destination)
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw "Cannot read committed asset $name." }
    } finally {
        $process.Dispose()
    }
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot $defaultOutput
}
$directory = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$zipPath = Join-Path $directory.FullName "Emberglass-$version$packageSuffix.zip"
if (Test-Path -LiteralPath $zipPath) {
    throw "Package already exists at $zipPath. Choose a fresh -OutputDirectory."
}

# Check the DLL bytes inside the finished archive before exposing the candidate.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$temp = Join-Path $directory.FullName ([guid]::NewGuid().ToString() + ".tmp")
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files) {
            $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $destination = $entry.Open()
            try {
                if ($name -eq "Emberglass.dll") {
                    $source = [IO.File]::OpenRead($core.FullName)
                    try { $source.CopyTo($destination) } finally { $source.Dispose() }
                } else {
                    Copy-ReleaseBlob $name $destination
                }
            } finally {
                $destination.Dispose()
            }
        }
    } finally {
        $zip.Dispose()
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($temp)
    try {
        $stream = $zip.GetEntry("Emberglass.dll").Open()
        try {
            if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $expectedCore) {
                throw "Packaged Emberglass.dll differs from the qualified core."
            }
        } finally {
            $stream.Dispose()
        }
        $entries = $zip.Entries | Sort-Object FullName | ForEach-Object { "{0} {1}" -f $_.FullName, $_.Length }
    } finally {
        $zip.Dispose()
    }
    [IO.File]::Move($temp, $zipPath)
} finally {
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}

Write-Output "zip=$zipPath"
Write-Output "sha256=$((Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash)"
$entries
