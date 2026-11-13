[CmdletBinding()]
param(
    [string]$FilePath,
    [string]$OutputDirectory,
    [ValidateRange(2019, 2026)][int]$RevitVersion = 2023,
    [string]$RevitPath,
    [switch]$ReplaceForeignDimensions,
    [switch]$LargestViewOnly,
    [ValidateRange(1, 86400)][int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$exitCode = 2
$process = $null
$runDirectory = $null
$ownsRunDirectory = $false

function Assert-XmlSchema([string]$Path, [string]$SchemaPath) {
    $validation = [Xml.XmlReaderSettings]::new()
    $validation.ValidationType = [Xml.ValidationType]::Schema
    $validation.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $validation.XmlResolver = $null
    [void]$validation.Schemas.Add($null, $SchemaPath)
    $reader = [Xml.XmlReader]::Create($Path, $validation)
    try { while ($reader.Read()) {} }
    finally { $reader.Dispose() }
}

try {
    # First run asks for the RVT path once and remembers it; later runs reuse it.
    $pathCache = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RevitBIMFusion\run-autodim-path.txt'
    if (-not $FilePath) {
        if (Test-Path -LiteralPath $pathCache) {
            $cached = [IO.File]::ReadAllText($pathCache).Trim()
            if ($cached -and (Test-Path -LiteralPath $cached)) { $FilePath = $cached }
        }
        if (-not $FilePath) {
            try { $FilePath = Read-Host 'RVT model path (asked once)' }
            catch { throw 'FilePath is required on the first run: pass -FilePath or answer the prompt.' }
            if (-not $FilePath) { throw 'FilePath is required on the first run: pass -FilePath or answer the prompt.' }
        }
    }
    $model = (Resolve-Path -LiteralPath $FilePath).ProviderPath
    if ([IO.Path]::GetExtension($model) -ine '.rvt') { throw 'FilePath must be an existing RVT file.' }
    if (-not $RevitPath) { $RevitPath = Join-Path $env:ProgramFiles "Autodesk\Revit $RevitVersion\Revit.exe" }
    $revit = (Resolve-Path -LiteralPath $RevitPath).ProviderPath
    $addinPath = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion\RevitBIMFusion.addin"
    if (-not (Test-Path -LiteralPath $addinPath)) {
        $addinPath = Join-Path $env:ProgramData "Autodesk\Revit\Addins\$RevitVersion\RevitBIMFusion.addin"
    }
    [xml]$addin = [IO.File]::ReadAllText($addinPath)
    $assembly = ([string]$addin.RevitAddIns.AddIn.Assembly).Trim().Trim('"')
    if (-not [IO.Path]::IsPathRooted($assembly)) { $assembly = Join-Path (Split-Path $addinPath) $assembly }
    if (-not (Test-Path -LiteralPath $assembly)) { throw "Deployed add-in assembly missing: $assembly" }
    $settingsPath = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RevitBIMFusion\Settings\AutoDimensionAlgorithm.xml'
    if (-not (Test-Path -LiteralPath $settingsPath)) { throw "Settings XML missing: $settingsPath. Open AUTODIM Settings and save the selected H/V types." }
    [xml]$settings = [IO.File]::ReadAllText($settingsPath)
    if ($settings.DocumentElement.Name -ne 'AutoDimensionAlgorithm') { throw 'Invalid AutoDimensionAlgorithm.xml root.' }
    if (-not $settings.AutoDimensionAlgorithm.HorizontalType -or -not $settings.AutoDimensionAlgorithm.VerticalType) {
        throw 'Set HorizontalType and VerticalType in AutoDimensionAlgorithm.xml before running AUTODIM.'
    }

    if (-not $OutputDirectory) {
        $OutputDirectory = Join-Path ([Environment]::GetFolderPath('MyDocuments')) (
            'RevitBIMFusion\Runs\AUTODIM\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N'))
    }
    $runDirectory = [IO.Path]::GetFullPath($OutputDirectory)
    if ((Test-Path -LiteralPath $runDirectory) -and (Get-ChildItem -LiteralPath $runDirectory -Force | Select-Object -First 1)) {
        throw 'OutputDirectory must be a new or empty directory.'
    }
    [void][IO.Directory]::CreateDirectory($runDirectory)
    $ownsRunDirectory = $true
    $artifactDirectory = Join-Path $runDirectory 'artifacts'
    $taskPath = Join-Path $runDirectory 'task.xml'
    $resultPath = Join-Path $runDirectory 'result.xml'
    [xml]$task = '<taskFile />'
    foreach ($pair in @(
        @('commandText', 'AUTODIM'), @('filePath', $model), @('resultFilePath', $resultPath)
    )) {
        $element = $task.CreateElement($pair[0])
        $element.InnerText = $pair[1]
        [void]$task.DocumentElement.AppendChild($element)
    }
    $options = $task.CreateElement('options')
    foreach ($pair in @(
        @('outputDirectory', $artifactDirectory),
        @('replaceForeignDimensions', $ReplaceForeignDimensions.IsPresent.ToString().ToLowerInvariant()),
        @('largestViewOnly', $LargestViewOnly.IsPresent.ToString().ToLowerInvariant())
    )) {
        $element = $task.CreateElement($pair[0])
        $element.InnerText = $pair[1]
        [void]$options.AppendChild($element)
    }
    [void]$task.DocumentElement.AppendChild($options)
    $task.Save($taskPath)
    $repoRoot = Split-Path $PSScriptRoot
    Assert-XmlSchema $taskPath (Join-Path $repoRoot 'Docs\TaskFile.schema.xsd')
    Copy-Item -LiteralPath $taskPath -Destination (Join-Path $runDirectory 'request.xml')

    # Remember the accepted path only once preflight has passed.
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($pathCache)) | Out-Null
    [IO.File]::WriteAllText($pathCache, $model, (New-Object System.Text.UTF8Encoding($false)))

    $modelHash = (Get-FileHash -LiteralPath $model -Algorithm SHA256).Hash
    $settingsHash = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
    $manifest = [ordered]@{
        model = $model; modelSha256 = $modelHash; settings = $settingsPath; settingsSha256 = $settingsHash
        revit = $revit; revitVersion = $RevitVersion; addin = $assembly
        addinSha256 = (Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash
        autoDimensionSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $assembly) 'AutoDimensionModule.dll') -Algorithm SHA256).Hash
        startedUtc = [DateTime]::UtcNow.ToString('o'); timeoutSeconds = $TimeoutSeconds
    }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $revit
    $start.Arguments = '/language RUS'
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory = $runDirectory
    $start.EnvironmentVariables['REVITBIMFUSION_TASK_FILE'] = $taskPath
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    $exitCode = 3
    $manifest.processId = $process.Id
    $manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runDirectory 'runner.json') -Encoding UTF8
    Write-Host "AUTODIM PID $($process.Id); output: $runDirectory"
    while (-not $process.WaitForExit(500)) {
        if ($watch.Elapsed.TotalSeconds -ge $TimeoutSeconds) {
            $exitCode = 124
            $process.Kill()
            [void]$process.WaitForExit(10000)
            throw "AUTODIM timed out after $TimeoutSeconds seconds. Only PID $($process.Id) was stopped; diagnostics retained in $runDirectory"
        }
    }
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "Revit exited without ResultFile (process exit $($process.ExitCode)). See $runDirectory" }
    Assert-XmlSchema $resultPath (Join-Path $repoRoot 'Docs\ResultFile.schema.xsd')
    [xml]$result = [IO.File]::ReadAllText($resultPath)
    if ((Get-FileHash -LiteralPath $model -Algorithm SHA256).Hash -ne $modelHash) { throw 'Source RVT changed during the run.' }
    if ((Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash -ne $settingsHash) { throw 'Settings XML changed during the run; compare the captured settings.xml.' }
    if ($result.resultFile.status -eq 'done' -and -not (Test-Path -LiteralPath (Join-Path $artifactDirectory 'report.md'))) {
        throw 'AUTODIM returned done without a report.'
    }
    $exitCode = if ($result.resultFile.status -eq 'done') { 0 } else { 1 }
    [ordered]@{
        status = [string]$result.resultFile.status
        message = [string]$result.resultFile.errorMessage
        outputDirectory = $runDirectory
        report = Join-Path $artifactDirectory 'report.md'
        elapsedMilliseconds = $watch.ElapsedMilliseconds
    } | ConvertTo-Json
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    if ($ownsRunDirectory -and (Test-Path -LiteralPath $runDirectory)) {
        $_.Exception.ToString() | Set-Content -LiteralPath (Join-Path $runDirectory 'runner-error.txt') -Encoding UTF8
    }
}
finally {
    if ($process) {
        if (-not $process.HasExited) {
            $process.Kill()
            [void]$process.WaitForExit(10000)
        }
        $process.Dispose()
    }
}
exit $exitCode
