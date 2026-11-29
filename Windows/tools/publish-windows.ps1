$ErrorActionPreference = 'Stop'

$windowsRoot = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $windowsRoot '.dotnet\dotnet.exe'
$project = Join-Path $windowsRoot 'src\ProxPocket.App\ProxPocket.App.csproj'
$output = Join-Path $windowsRoot 'publish\win-x64'

if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    throw "Bundled .NET SDK not found: $dotnet"
}

& $dotnet publish $project -c Release -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o $output
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$executable = Join-Path $output 'ProxPocket.Client.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Published executable not found: $executable"
}

$hash = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumFile = "$executable.sha256"
[System.IO.File]::WriteAllText(
    $checksumFile,
    "$hash  ProxPocket.Client.exe`r`n",
    [System.Text.Encoding]::ASCII)
Write-Output "Published: $executable"
Write-Output "Local SHA-256: $hash"
Write-Output "Checksum file: $checksumFile"
