# Tests the runner with fake Revit; temporarily backs up and restores the Settings XML. The runner only reads it.
$ErrorActionPreference = 'Stop'
$testDirectory = Join-Path $env:TEMP ('RBF-autodim-runner-test-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($testDirectory)
$project = @'
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><AssemblyName>Revit</AssemblyName></PropertyGroup>
</Project>
'@
$program = @'
using System;
using System.IO;
using System.Threading;
using System.Xml.Linq;
if (args.Length == 1 && args[0] == "sentinel") { Thread.Sleep(60000); return; }
if (string.Join(" ", args) != "/language RUS") throw new Exception("Wrong launch arguments");
var path = Environment.GetEnvironmentVariable("REVITBIMFUSION_TASK_FILE");
var root = XDocument.Load(path).Root;
var mode = Path.GetFileName(Path.GetDirectoryName(path));
var output = root.Element("options").Element("outputDirectory").Value;
if (mode == "timeout") { Thread.Sleep(60000); return; }
if (mode == "missing") return;
var result = root.Element("resultFilePath").Value;
if (mode == "invalid") { File.WriteAllText(result, "<broken />"); return; }
Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, "report.md"), "# fake report");
File.WriteAllText(Path.Combine(output, "1.log"), "fake view");
new XDocument(new XElement("resultFile",
    new XElement("status", mode == "failed" ? "failed" : "done"),
    new XElement("outputFiles", output))).Save(result);
File.Delete(path);
'@
[IO.File]::WriteAllText((Join-Path $testDirectory 'Fake.csproj'), $project)
[IO.File]::WriteAllText((Join-Path $testDirectory 'Program.cs'), $program)
& dotnet build (Join-Path $testDirectory 'Fake.csproj') -o (Join-Path $testDirectory 'bin') --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw 'Could not build fake worker.' }
$fakeRevit = Join-Path $testDirectory 'bin\Revit.exe'
$fakeAppData = Join-Path $testDirectory 'AppData'
$addinDirectory = Join-Path $fakeAppData 'Autodesk\Revit\Addins\2023'
[void][IO.Directory]::CreateDirectory($addinDirectory)
$fakeAssembly = Join-Path $testDirectory 'RevitBIMFusion.dll'
[IO.File]::WriteAllText($fakeAssembly, 'test assembly identity')
[IO.File]::WriteAllText((Join-Path $testDirectory 'AutoDimensionModule.dll'), 'test module identity')
$settingsDirectory = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RevitBIMFusion\Settings'
$settingsPath = Join-Path $settingsDirectory 'AutoDimensionAlgorithm.xml'
$settingsBackup = $settingsPath + '.runner-backup-' + [Guid]::NewGuid().ToString('N')
$settingsFixture = $settingsPath + '.runner-fixture-' + [Guid]::NewGuid().ToString('N')
$settingsBackupCreated = $false
$settingsFixtureInstalled = $false
$settingsXml = '<AutoDimensionAlgorithm><HorizontalType>Fake H</HorizontalType><VerticalType>Fake V</VerticalType></AutoDimensionAlgorithm>'
$addin = [xml]'<RevitAddIns><AddIn><Assembly /></AddIn></RevitAddIns>'
$addin.SelectSingleNode('/RevitAddIns/AddIn/Assembly').InnerText = $fakeAssembly
$addin.Save((Join-Path $addinDirectory 'RevitBIMFusion.addin'))
$model = Join-Path $testDirectory 'модель & пробел.rvt'
[IO.File]::WriteAllText($model, 'fake model, must remain unchanged')
$previousAppData = $env:APPDATA
$previousTask = $env:REVITBIMFUSION_TASK_FILE
$pathCache = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RevitBIMFusion\run-autodim-path.txt'
$cacheExisted = Test-Path -LiteralPath $pathCache
$cacheOriginal = if ($cacheExisted) { [IO.File]::ReadAllText($pathCache) } else { $null }
$sentinel = $null
try {
    [void][IO.Directory]::CreateDirectory($settingsDirectory)
    [IO.File]::WriteAllText($settingsFixture, $settingsXml)
    $fixtureHash = (Get-FileHash -LiteralPath $settingsFixture -Algorithm SHA256).Hash
    if (Test-Path -LiteralPath $settingsPath) {
        [IO.File]::Move($settingsPath, $settingsBackup)
        $settingsBackupCreated = $true
        $originalHash = (Get-FileHash -LiteralPath $settingsBackup -Algorithm SHA256).Hash
    }
    [IO.File]::Move($settingsFixture, $settingsPath)
    $settingsFixtureInstalled = $true

    $env:APPDATA = $fakeAppData
    $env:REVITBIMFUSION_TASK_FILE = 'parent-environment-unchanged'
    $sentinel = Start-Process -FilePath $fakeRevit -ArgumentList 'sentinel' -WindowStyle Hidden -PassThru
    foreach ($case in @(@('done', 0), @('failed', 1), @('missing', 3), @('invalid', 3), @('timeout', 124))) {
        $output = Join-Path $testDirectory $case[0]
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'run-autodim.ps1') -FilePath $model -RevitPath $fakeRevit -OutputDirectory $output -TimeoutSeconds 2
        if ($LASTEXITCODE -ne $case[1]) { throw "$($case[0]): expected $($case[1]), got $LASTEXITCODE" }
        if ($env:REVITBIMFUSION_TASK_FILE -ne 'parent-environment-unchanged') { throw 'Parent environment changed.' }
        if ($sentinel.HasExited) { throw 'Runner killed an unrelated process with the same name.' }
        $info = Get-Content -LiteralPath (Join-Path $output 'runner.json') -Raw | ConvertFrom-Json
        if ($info.settings -ne $settingsPath -or [IO.File]::ReadAllText($settingsPath) -ne $settingsXml) { throw 'Runner did not preserve the Settings XML fixture.' }
        if (Get-Process -Id $info.processId -ErrorAction SilentlyContinue) { throw 'Child process left running.' }
    }
    $occupied = Join-Path $testDirectory 'occupied'
    [void][IO.Directory]::CreateDirectory($occupied)
    $preserved = Join-Path $occupied 'runner-error.txt'
    [IO.File]::WriteAllText($preserved, 'preserve existing files')
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'run-autodim.ps1') -FilePath $model -RevitPath $fakeRevit -OutputDirectory $occupied
    if ($LASTEXITCODE -ne 2 -or [IO.File]::ReadAllText($preserved) -ne 'preserve existing files') { throw 'Occupied output directory changed.' }

    # Remembered-path branch: a seeded cache is used without prompting.
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($pathCache)) | Out-Null
    [IO.File]::WriteAllText($pathCache, $model, (New-Object System.Text.UTF8Encoding($false)))
    $cachedOut = Join-Path $testDirectory 'cached'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'run-autodim.ps1') -RevitPath $fakeRevit -OutputDirectory $cachedOut -TimeoutSeconds 2
    if ($LASTEXITCODE -ne 0) { throw "Remembered path: expected 0, got $LASTEXITCODE" }

    # First-run branch without a prompt: a non-interactive host must fail with exit 2.
    Remove-Item -LiteralPath $pathCache
    $noCacheOut = Join-Path $testDirectory 'nocache'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'run-autodim.ps1') -RevitPath $fakeRevit -OutputDirectory $noCacheOut -TimeoutSeconds 2
    if ($LASTEXITCODE -ne 2) { throw "No remembered path: expected 2, got $LASTEXITCODE" }

}
finally {
    try {
        $env:APPDATA = $previousAppData
        $env:REVITBIMFUSION_TASK_FILE = $previousTask
        if ($cacheExisted) {
            [IO.File]::WriteAllText($pathCache, $cacheOriginal, (New-Object System.Text.UTF8Encoding($false)))
        }
        else {
            Remove-Item -LiteralPath $pathCache -ErrorAction SilentlyContinue
        }
        if ($sentinel) {
            if (-not $sentinel.HasExited) { $sentinel.Kill(); [void]$sentinel.WaitForExit(5000) }
            $sentinel.Dispose()
        }
    }
    finally {
        if ($settingsFixtureInstalled) {
            if (-not (Test-Path -LiteralPath $settingsPath)) { throw "Settings XML disappeared; original retained at $settingsBackup" }
            $settingsStream = [IO.File]::Open($settingsPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Delete)
            $hasher = [Security.Cryptography.SHA256]::Create()
            try {
                $currentHash = [BitConverter]::ToString($hasher.ComputeHash($settingsStream)).Replace('-', '')
                if ($currentHash -ne $fixtureHash) { throw "Settings XML changed concurrently; both current XML and backup retained: $settingsBackup" }
                [IO.File]::Move($settingsPath, $settingsFixture)
            }
            finally {
                $hasher.Dispose()
                $settingsStream.Dispose()
            }
            # The path can be replaced while the stream still points at the old fixture.
            if ((Get-FileHash -LiteralPath $settingsFixture -Algorithm SHA256).Hash -ne $fixtureHash) {
                try {
                    [IO.File]::Move($settingsFixture, $settingsPath)
                }
                catch {
                    throw "Settings XML changed concurrently; current XML, captured XML ($settingsFixture), and original backup ($settingsBackup) retained. $($_.Exception.Message)"
                }
                throw "Settings XML changed concurrently; current XML restored and original backup retained: $settingsBackup"
            }
            if ($settingsBackupCreated) {
                [IO.File]::Move($settingsBackup, $settingsPath)
                if ((Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash -ne $originalHash) { throw 'Restored Settings XML hash mismatch.' }
                Write-Host "Settings XML restored byte-for-byte; SHA256 $originalHash"
            }
            Remove-Item -LiteralPath $settingsFixture
        }
        elseif ($settingsBackupCreated) {
            if (Test-Path -LiteralPath $settingsPath) { throw "Settings XML appeared concurrently; both current XML and backup retained: $settingsBackup" }
            [IO.File]::Move($settingsBackup, $settingsPath)
        }
    }
}
Write-Host "Runner self-check passed; fixtures retained in $testDirectory"
