param([Parameter(Mandatory)][string]$BuildDirectory)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$build = [IO.Path]::GetFullPath($BuildDirectory)
if (Test-Path -LiteralPath $build) { throw "Choose a fresh build directory: $build" }
[void][IO.Directory]::CreateDirectory($build)

# Debug document checksums include line endings. Recreate the qualified source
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
    if ($file -eq 'CustomPrefabs/RetainedRootRecipe.cs') {
        if (!$content.EndsWith("`n")) { throw "Missing qualified final newline in $file" }
        $content = $content.Substring(0, $content.Length - 1) + "`r`n"
    } else {
        $content = $content.Replace("`n", "`r`n")
    }
    [IO.File]::WriteAllBytes($destination, $encoding.GetBytes($content))
}

$sdk = '11.0.100-rc.3.26522.148'
@{ sdk = @{ version = $sdk; rollForward = 'disable' } } | ConvertTo-Json | Set-Content (Join-Path $build global.json)
# This is the embedded debug path of the qualified build, not a filesystem dependency.
$debugRoot = 'C:\Users\mitch\.codex\visualizations\2026\11\04\01a1a80e-3d37-7281-b978-ca6d7f1cc0f0\buff-preread-local-map'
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

$output = Join-Path $root 'dist/github-prerelease'
& "$PSScriptRoot/package-thunderstore.ps1" -GitHubPrerelease -CorePath "$build/bin/Release/net6.0/Emberglass.dll" -OutputDirectory $output
$archive = Join-Path $output 'Emberglass-0.5.0-pre.zip'
if ((Get-FileHash -LiteralPath $archive).Hash -ne '5063622B1CAF8C6FFA822076CD4ED3A9DC5385E143D930C18971E600D0350F73') {
    throw 'Pre-release ZIP differs from the qualified archive.'
}
