$ErrorActionPreference = 'Stop'

$solution = Join-Path $PSScriptRoot '../RevitBIMFusion.sln'
$revit = Join-Path $env:ProgramFiles 'Autodesk/Revit 2023/Revit.exe'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'

if (-not (Test-Path -LiteralPath $revit)) {
    throw "Revit 2023 not found: $revit"
}
if (Get-Process -Name Revit -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $revit }) {
    throw 'Close Revit 2023 before rebuilding so the add-in DLLs are not locked. Save your documents first.'
}
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw "Visual Studio Installer not found: $vswhere"
}
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) {
    throw 'Visual Studio MSBuild not found.'
}

Push-Location (Split-Path $solution)
try {
    # Проект запускает Revit при сборке; здесь запуск нужен после задержки.
    $buildArgs = @($solution, '/p:Configuration=Debug.R23', '/p:Platform=Any CPU', '/p:LaunchRevit=false', '/nologo', '/verbosity:minimal')
    & $msbuild @buildArgs /restore /t:Clean
    if ($LASTEXITCODE -ne 0) { throw "Clean Solution failed (exit $LASTEXITCODE)." }

    & $msbuild @buildArgs /t:Rebuild
    if ($LASTEXITCODE -ne 0) { throw "Rebuild Solution failed (exit $LASTEXITCODE)." }

    Start-Sleep -Milliseconds 1500
    try {
        $revitCmd = "`"$revit`" /language RUS"
        $res = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $revitCmd }
        if ($res.ReturnValue -ne 0) { throw "WMI Create failed with code $($res.ReturnValue)" }
    }
    catch {
        Start-Process -FilePath $revit -ArgumentList '/language', 'RUS'
    }

    # .gitnexus/ в .gitignore: на свежем клоне раннера нет, тогда бутстрап по AGENTS.md (bunx, иначе npx).
    $runner = Join-Path $PSScriptRoot '../.gitnexus/run.cjs'
    if (Test-Path $runner) {
        & node $runner analyze --index-only
    }
    elseif (Get-Command bunx -ErrorAction SilentlyContinue) {
        & bunx gitnexus@latest analyze --index-only
    }
    else {
        & npx --yes gitnexus@latest analyze --index-only
    }
    if ($LASTEXITCODE -ne 0) { throw "GitNexus analyze failed (exit $LASTEXITCODE). Revit 2023 has already been launched." }
}
finally {
    Pop-Location
}
