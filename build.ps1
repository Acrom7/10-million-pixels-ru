param(
    [Parameter(Mandatory=$true)][string]$Work,
    [Parameter(Mandatory=$true)][string]$Out,
    [string]$Catalog
)
$ErrorActionPreference = 'Stop'
if (!$Catalog) { $Catalog = Join-Path $PSScriptRoot 'translations' }
$workDir = [IO.Directory]::CreateDirectory($Work).FullName
$outputDir = [IO.Directory]::CreateDirectory($Out).FullName
$catalogDir = (Resolve-Path -LiteralPath $Catalog).Path
$meta = Get-Content -LiteralPath "$PSScriptRoot\compatibility.json" -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath "$catalogDir\catalog.json").Hash -ne $meta.catalog) {
    throw 'Catalog does not match the supported Steam build'
}
if ($meta.patched -notmatch '^[a-f0-9]{64}$' -or $meta.original -notmatch '^[a-f0-9]{64}$' -or $meta.steamBuild -notmatch '^\d+$') {
    throw 'Invalid compatibility metadata'
}
$packageName = '10-Million-Pixels-RU'
$bundle = "$outputDir\$packageName.zip"
if (Test-Path -LiteralPath $bundle) { throw "Output already exists: $bundle" }

$resourceDir = Join-Path $workDir 'resources'
if (Get-Command py.exe -ErrorAction SilentlyContinue) {
    & py.exe -3 "$PSScriptRoot\tools\catalog.py" pack $catalogDir $resourceDir
} else {
    & python.exe "$PSScriptRoot\tools\catalog.py" pack $catalogDir $resourceDir
}
if ($LASTEXITCODE) { throw 'Catalog validation failed' }

$cecil = "$workDir\deps\cecil\lib\net40\Mono.Cecil.dll"
if (!(Test-Path -LiteralPath $cecil)) {
    [void][IO.Directory]::CreateDirectory("$workDir\deps")
    $pkg = "$workDir\deps\cecil.zip"
    Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/mono.cecil/0.11.6/mono.cecil.0.11.6.nupkg' -OutFile $pkg
    if ((Get-FileHash -LiteralPath $pkg).Hash -ne 'D2A23832AAA948BA9A01ACC42B5726E34C5F995958F1B30D45C0E7C70B3A72D5') {
        throw 'Unexpected Mono.Cecil package hash'
    }
    Expand-Archive -LiteralPath $pkg -DestinationPath "$workDir\deps\cecil"
}
if ((Get-FileHash -LiteralPath $cecil).Hash -ne 'C41BDB9FFD3C5F6E17D2382C1012D73703E035E3F1100245FDD4E08C8DC6EB5B') {
    throw 'Expected Mono.Cecil 0.11.6 net40'
}
$config = 'internal static class Build { public const string Original="' + $meta.original +
          '", Patched="' + $meta.patched + '", Steam="' + $meta.steamBuild + '"; }'
[IO.File]::WriteAllText("$workDir\Build.cs", $config)

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = "$workDir\10MP-RU.exe"
$flags = @('/target:exe','/platform:x64','/nologo','/optimize+','/codepage:65001','/reference:System.Windows.Forms.dll')
& $csc $flags "/out:$exe" "/reference:$cecil" "/resource:$cecil,Mono.Cecil.dll" "/resource:$resourceDir\tables.tsv,tables.tsv" "/resource:$resourceDir\extra.tsv,extra.tsv" "/resource:$resourceDir\tokens,tokens" "/resource:$PSScriptRoot\src\Russian.cs,Russian.cs" "/resource:$PSScriptRoot\src\references.txt,references" "$PSScriptRoot\src\Installer.cs" "$PSScriptRoot\src\Patch.cs" "$workDir\Build.cs"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
& $exe --check
if ($LASTEXITCODE) { throw 'Installer self-test failed' }

$files = @($exe, "$PSScriptRoot\NOTICE-Mono.Cecil.txt")
$files += "$PSScriptRoot\INSTALL.txt"
Compress-Archive -LiteralPath $files -DestinationPath $bundle -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $bundle).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$outputDir\SHA256SUMS.txt", $hash + '  ' + $packageName + '.zip' + [char]10)
Write-Output "$hash  $bundle"
