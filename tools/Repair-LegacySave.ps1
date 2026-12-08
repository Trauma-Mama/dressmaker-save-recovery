<#
.SYNOPSIS
Preview or export a separate copy of a Dressmaker legacy save with missing fabric references replaced.
.DESCRIPTION
Windows maintainer tool. Requires Python 3.10+, .NET Framework 4.x and the supported
Dressmaker installation. By default only stock fabrics in the verified build count
as available. Use -MissingGuid to replace only specified missing GUIDs and keep the
remaining modded references. In either mode the fallback must be a verified stock fabric.
.EXAMPLE
./Repair-LegacySave.ps1 -Source C:\Backups\player.json -GameDirectory F:\Steam\steamapps\common\Dressmaker
.EXAMPLE
./Repair-LegacySave.ps1 -Source C:\Backups\player.json -GameDirectory F:\Steam\steamapps\common\Dressmaker -Output C:\Backups\recovered.json -Apply
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$GameDirectory,
    [string]$Output,
    [switch]$Apply,
    [string[]]$MissingGuid,
    [string]$FallbackFabric = 'fe4923c2e8582e8478682e1b7e8719a1,CottonWhite',
    [string]$Python = 'python'
)

$ErrorActionPreference = 'Stop'
$scratch = $null
$resultCode = 0

function Get-FullFilePath([string]$Path) {
    return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}

function Assert-OfflineOutput([string]$Path, [string]$GamePath) {
    $directory = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($Path))
    if (-not $directory.Exists) {
        throw "Create the output folder first: $directory"
    }
    for ($parent = $directory; $null -ne $parent; $parent = $parent.Parent) {
        if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Choose an output folder without symlinks or junctions: $parent"
        }
        if ($parent.FullName.TrimEnd('\') -eq $GamePath.TrimEnd('\')) {
            throw 'Choose an output folder outside the game installation.'
        }
    }
    if ($Path -match '(?i)\\AppData\\LocalLow\\Cozy Lives\\Dressmaker\\|\\userdata\\[0-9]+\\4019220\\') {
        throw 'Choose an output folder outside active Dressmaker and Steam Cloud saves.'
    }
    if ([IO.Path]::GetFileName($Path).Contains(':') -or (Test-Path -LiteralPath $Path)) {
        throw "The output must be a new, separate file: $Path"
    }
}

try {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw 'This maintainer command requires Windows and the supported Windows game build.'
    }
    if ($Apply -and -not $Output) { throw 'Supply a new file path with -Output when using -Apply.' }
    $inputPath = Get-FullFilePath $Source
    $game = Get-FullFilePath $GameDirectory
    if (-not [IO.File]::Exists($inputPath)) { throw "Legacy save not found: $inputPath" }
    $outputPath = '-'
    if ($Output) {
        $outputPath = Get-FullFilePath $Output
        Assert-OfflineOutput $outputPath $game
    }

    $data = Join-Path $game 'Dressmaker_Data'
    $managed = Join-Path $data 'Managed'
    $framework = Join-Path $managed 'Framework.dll'
    $expectedFramework = 'C9739AC0F6D7DB58596B80E20F968118F0E83D4E992DA8C1ECBF95E2EC031460'
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($framework)
    try { $frameworkHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
    if ($frameworkHash -ne $expectedFramework) {
        throw 'The installed save parser differs from the verified Windows build 27200779.'
    }
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not [IO.File]::Exists($compiler)) { throw "The .NET Framework compiler is required: $compiler" }
    $scratch = [IO.Directory]::CreateDirectory(
        (Join-Path ([IO.Path]::GetTempPath()) ('dressmaker-repair-' + [guid]::NewGuid().ToString('N'))))

    $catalog = Join-Path $scratch.FullName 'catalog.json'
    $extract = @'
import json, pathlib, sys
sys.path.insert(0, sys.argv[1])
from vanilla_fabrics import load_vanilla_fabrics
pathlib.Path(sys.argv[3]).write_text(json.dumps(load_vanilla_fabrics(sys.argv[2])), encoding='ascii')
'@
    & $Python -I -B -c $extract $PSScriptRoot $data $catalog
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the verified stock fabric catalog.' }
    $selected = @()
    if ($PSBoundParameters.ContainsKey('MissingGuid')) {
        foreach ($value in $MissingGuid) {
            foreach ($part in $value.Split(',')) {
                $id = $part.Trim()
                if ($id -notmatch '^[0-9a-fA-F]{32}$') { throw "Invalid missing fabric GUID: $part" }
                $selected += $id.ToLowerInvariant()
            }
        }
        if (-not $selected.Count) { throw 'Supply at least one GUID when using -MissingGuid.' }
    }
    $selection = Join-Path $scratch.FullName 'selected.txt'
    [IO.File]::WriteAllLines($selection, [string[]]$selected)

    # Run the same C# repair hook that a game integration calls. A separate
    # .NET Framework process lets Windows PowerShell and PowerShell 7 use
    # the game's serializer and release its assemblies when the tool exits.
    $driverText = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;

class RepairDriver {
    static int Main(string[] args) {
        try {
            System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                string name = new AssemblyName(e.Name).Name;
                string path = Path.Combine(args[0], name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            return Run(args);
        } catch (Exception ex) {
            Console.Error.WriteLine("Repair stopped. " + ex.Message);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string[] args) {
        var stock = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(args[2]));
        string fallback = args[4];
        int comma = fallback.IndexOf(',');
        string stockName;
        if (comma != 32 || !stock.TryGetValue(fallback.Substring(0, comma), out stockName)
            || fallback.Substring(comma + 1) != stockName)
            throw new ArgumentException("Fallback must match an exact stock GUID,name pair from this build.");
        var selected = new HashSet<string>(File.ReadAllLines(args[3]), StringComparer.OrdinalIgnoreCase);
        foreach (string guid in selected)
            if (stock.ContainsKey(guid)) throw new ArgumentException("Selected GUID belongs to a stock fabric: " + guid);
        Func<string,bool> available = selected.Count == 0
            ? new Func<string,bool>(stock.ContainsKey)
            : new Func<string,bool>(guid => !selected.Contains(guid));
        Console.WriteLine(selected.Count == 0 ? "Stock-only preview: any non-stock fabric can be replaced."
            : "Selective preview: replacing only the specified missing fabric GUIDs.");
        DateTime savedAt;
        string legacy;
        using (var file = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var reader = new StreamReader(file, new UTF8Encoding(false, true), false)) {
            savedAt = File.GetLastWriteTimeUtc(args[1]);
            legacy = reader.ReadToEnd();
        }
        List<string> changes;
        string repaired = LegacyFabricRecovery.Repair(legacy, available, fallback, out changes);
        foreach (string change in changes) Console.WriteLine(change);
        Console.WriteLine("Proposed changes: " + changes.Count);
        if (args[6] != "apply" || changes.Count == 0) {
            Console.WriteLine("No output written.");
            return 0;
        }
        string target = args[5];
        string staging = Path.Combine(Path.GetDirectoryName(target), ".dressmaker-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            try {
                byte[] bytes = new UTF8Encoding(false, true).GetBytes(repaired);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            } catch {
                stream.Close();
                File.Delete(staging);
                throw;
            }
        }
        try {
            File.SetLastWriteTimeUtc(staging, savedAt);
            File.Move(staging, target); // Same directory. Existing files cause an error.
        } finally {
            if (File.Exists(staging)) File.Delete(staging);
        }
        Console.WriteLine("Wrote repaired legacy copy: " + target);
        return 0;
    }
}
'@
    $driver = Join-Path $scratch.FullName 'RepairDriver.cs'
    $engine = Join-Path (Split-Path $PSScriptRoot -Parent) 'integration\LegacyFabricRecovery.cs'
    $exe = Join-Path $scratch.FullName 'RepairDriver.exe'
    [IO.File]::WriteAllText($driver, $driverText)
    $facade = Join-Path $managed 'netstandard.dll'
    & $compiler /nologo "/out:$exe" "/r:$framework" "/r:$facade" /r:System.Web.Extensions.dll $driver $engine
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the recovery component.' }
    $mode = if ($Apply) { 'apply' } else { 'preview' }
    & $exe $managed $inputPath $catalog $selection $FallbackFabric $outputPath $mode
    if ($LASTEXITCODE -ne 0) { $resultCode = 1 }
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    $resultCode = 1
} finally {
    if ($null -ne $scratch) {
        # Only these names are created in this run's private temp directory.
        foreach ($name in 'catalog.json', 'selected.txt', 'RepairDriver.cs', 'RepairDriver.exe') {
            [IO.File]::Delete((Join-Path $scratch.FullName $name))
        }
        [IO.Directory]::Delete($scratch.FullName)
    }
}
exit $resultCode
