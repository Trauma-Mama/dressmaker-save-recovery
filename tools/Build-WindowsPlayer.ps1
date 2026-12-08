# Build the Windows player ZIP against a local copy of Dressmaker.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.File]::Exists($target)) { throw "Choose a new ZIP filename: $target" }
$parent = [IO.Path]::GetDirectoryName($target)
if (-not [IO.Directory]::Exists($parent)) { throw "Output folder does not exist: $parent" }
$managed = Join-Path $GameDirectory 'Dressmaker_Data\Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$temp = [IO.Directory]::CreateDirectory((Join-Path $parent ('.player-build-' + [guid]::NewGuid().ToString('N')))).FullName
$payload = [IO.Directory]::CreateDirectory((Join-Path $temp 'payload')).FullName
$archive = Join-Path $temp 'review.zip'
$names = @('Dressmaker Save Recovery.exe', 'READ ME.txt', 'LICENSE.txt')
try {
    $framework = Join-Path $managed 'Framework.dll'
    if ((Get-FileHash -LiteralPath $framework).Hash -ne 'C9739AC0F6D7DB58596B80E20F968118F0E83D4E992DA8C1ECBF95E2EC031460') {
        throw 'Unsupported game save-reader assembly.'
    }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'integration') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName) +
        @(Get-ChildItem -LiteralPath (Join-Path $repo 'player') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
    $exe = Join-Path $payload $names[0]
    $illustration = Join-Path $repo 'player\assets\sewing-notions.png'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$exe" /main:Program "/r:$framework" `
        "/resource:$illustration,Dressmaker.SewingNotions.png" `
        "/r:$(Join-Path $managed 'netstandard.dll')" /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        /r:System.Web.Extensions.dll @sources
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the Windows app.' }
    [IO.File]::Copy((Join-Path $repo 'player\READ ME.txt'), (Join-Path $payload $names[1]))
    [IO.File]::Copy((Join-Path $repo 'LICENSE'), (Join-Path $payload $names[2]))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $archive)
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        if ($zip.Entries.Count -ne $names.Count -or (Compare-Object $names @($zip.Entries.FullName))) {
            throw 'The ZIP contents differed from the expected release files.'
        }
    } finally { $zip.Dispose() }
    [IO.File]::Move($archive, $target)
    Get-FileHash -LiteralPath $target
} finally {
    foreach ($name in $names) { [IO.File]::Delete((Join-Path $payload $name)) }
    [IO.File]::Delete($archive)
    [IO.Directory]::Delete($payload)
    [IO.Directory]::Delete($temp)
}
