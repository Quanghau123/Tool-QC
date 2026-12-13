[CmdletBinding()]
param(
    [ValidateSet('release', 'dotnet-tool', 'local-source')]
    [string]$Method = 'release',
    [string]$Repo = '',
    [string]$Version = 'latest',
    [string]$InstallDir = (Join-Path $HOME '.toolqc\bin')
)

$ErrorActionPreference = 'Stop'

function Add-ToUserPath {
    param([string]$Directory)
    $currentPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    $entries = @($currentPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($entries -notcontains $Directory) {
        $updated = ($entries + $Directory) -join ';'
        [Environment]::SetEnvironmentVariable('Path', $updated, 'User')
        Write-Host "Added '$Directory' to User PATH. Restart your terminal to pick up PATH changes."
    }
}

if ($Method -eq 'local-source') {
    $root = Split-Path -Parent $PSScriptRoot
    $nupkgDir = Join-Path $root '.artifacts\nupkg'
    dotnet pack (Join-Path $root 'runner\AutoTest.Runner\AutoTest.Runner.csproj') -c Release -o $nupkgDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    dotnet tool update --global --add-source $nupkgDir ToolQc.Cli
    if ($LASTEXITCODE -ne 0) {
        dotnet tool install --global --add-source $nupkgDir ToolQc.Cli
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    Write-Host 'Installed global dotnet tool: toolqc'
    exit 0
}

if ($Method -eq 'dotnet-tool') {
    $argsList = @('tool', 'update', '--global', 'ToolQc.Cli')
    if ($Version -ne 'latest') { $argsList += @('--version', $Version) }
    & dotnet @argsList
    if ($LASTEXITCODE -ne 0) {
        $argsList[1] = 'install'
        & dotnet @argsList
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    Write-Host 'Installed global dotnet tool: toolqc'
    exit 0
}

if ([string]::IsNullOrWhiteSpace($Repo)) {
    throw "Pass -Repo '<owner>/<repo>' for GitHub Release installation, or use -Method local-source / dotnet-tool."
}

$assetName = 'toolqc-win-x64.zip'
$baseUrl = if ($Version -eq 'latest') {
    "https://github.com/$Repo/releases/latest/download"
} else {
    "https://github.com/$Repo/releases/download/$Version"
}

$tempDir = Join-Path ([IO.Path]::GetTempPath()) ("toolqc-install-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
try {
    $zipPath = Join-Path $tempDir $assetName
    $sumsPath = Join-Path $tempDir 'SHA256SUMS.txt'
    Invoke-WebRequest -Uri "$baseUrl/$assetName" -OutFile $zipPath
    Invoke-WebRequest -Uri "$baseUrl/SHA256SUMS.txt" -OutFile $sumsPath

    $expectedLine = Get-Content -LiteralPath $sumsPath | Where-Object { $_ -match "\b$([Regex]::Escape($assetName))$" } | Select-Object -First 1
    if (-not $expectedLine) { throw "Checksum entry for $assetName was not found in SHA256SUMS.txt." }
    $expectedHash = ($expectedLine -split '\s+')[0].Trim().ToLowerInvariant()
    $actualHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $expectedHash) {
        throw "SHA256 mismatch for $assetName (expected $expectedHash, actual $actualHash)."
    }

    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    Expand-Archive -LiteralPath $zipPath -DestinationPath $InstallDir -Force
    Add-ToUserPath -Directory $InstallDir
    Write-Host "Installed toolqc binary to '$InstallDir'."
}
finally {
    if (Test-Path -LiteralPath $tempDir) { Remove-Item -LiteralPath $tempDir -Recurse -Force }
}
