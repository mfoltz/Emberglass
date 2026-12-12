param([Parameter(Mandatory)][string]$BuildDirectory, [switch]$CoreOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$build = [IO.Path]::GetFullPath($BuildDirectory)
if (Test-Path -LiteralPath $build) { throw "Choose a fresh build directory: $build" }
[void][IO.Directory]::CreateDirectory($build)

# Debug document checksums include line endings. Recreate the pinned source
# bytes in isolation, leaving the checkout and the operator's profiles untouched.
$files = git -C $root ls-files -- '*.cs' Emberglass.csproj .editorconfig .codex/install.sh
if ($LASTEXITCODE) { throw 'Cannot enumerate tracked build inputs.' }
foreach ($file in $files) {
    if ($file.StartsWith('.codex/') -and $file -ne '.codex/install.sh') { continue }
    $destination = Join-Path $build $file
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
    $source = Join-Path $root $file
    if ($file -eq '.codex/install.sh' -or $file -eq '.editorconfig') {
        [IO.File]::Copy($source, $destination)
        continue
    }
    # Latin-1 round-trips every byte, including any original UTF-8 BOM.
    $encoding = [Text.Encoding]::Latin1
    $content = $encoding.GetString([IO.File]::ReadAllBytes($source)).Replace("`r`n", "`n")
    $content = $content.Replace("`n", "`r`n")
    [IO.File]::WriteAllBytes($destination, $encoding.GetBytes($content))
}

$sdk = '11.0.100-rc.3.26522.148'
@{ sdk = @{ version = $sdk; rollForward = 'disable' } } | ConvertTo-Json | Set-Content (Join-Path $build global.json)
# Stable virtual path for the public assembly's debug documents.
$debugRoot = '/_/Emberglass'
$env:PathMap = "$build=$debugRoot"
$env:EnableSourceLink = 'false'
$env:EmbedUntrackedSources = 'false'
$env:IncludeSourceRevisionInInformationalVersion = 'false'
$env:InformationalVersion = '0.5.0'
$env:DeployToServer = 'false'
$env:DeployToClient = 'false'
$env:BEPINEX_PLUGIN_DIR = ''
Push-Location $build
try {
    if ((dotnet --version) -ne $sdk) { throw "Required SDK $sdk is unavailable." }
    & "$env:ProgramFiles\Git\bin\bash.exe" .codex/install.sh
    if ($LASTEXITCODE) { throw 'Pre-release core build failed.' }
} finally { Pop-Location }

if ($CoreOnly) { return }

$output = Join-Path $root 'dist/github-prerelease'
& "$PSScriptRoot/package-thunderstore.ps1" -GitHubPrerelease -CorePath "$build/bin/Release/net6.0/Emberglass.dll" -OutputDirectory $output
$archive = Join-Path $output 'Emberglass-0.5.0-pre.zip'
if ((Get-FileHash -LiteralPath $archive).Hash -ne 'FAB598ABE92C48C9B5033D755F168C57849A20421A4FD937E7BEB962C3E39E2C') {
    throw 'Pre-release ZIP differs from the pinned archive.'
}
