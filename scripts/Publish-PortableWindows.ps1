[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$Version = '0.1.4',

    [string]$OutputDirectory,

    [switch]$SkipNpmCi,

    [ValidatePattern('^[0-9a-fA-F]{7,40}$')]
    [string]$SourceCommit,

    [string]$SourceBranch,

    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$CertifiedFunctionalCommit = 'a402defcf32f983528da029aeccdf1fd5a3aaf07',

    [ValidateSet('passed', 'blocked', 'not-run')]
    [string]$NpmAuditStatus = 'not-run',

    [ValidateSet('passed', 'blocked', 'not-run')]
    [string]$NuGetAuditStatus = 'not-run',

    [ValidateSet('passed', 'blocked', 'not-run')]
    [string]$ReactDoctorStatus = 'not-run'
)

$ErrorActionPreference = 'Stop'

function Invoke-CheckedCommand {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    Write-Host "> $Name $($Arguments -join ' ')"
    & $Name @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code $LASTEXITCODE`: $Name"
    }
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$frontendDirectory = Join-Path $repositoryRoot 'src\frontend'
$launcherProject = Join-Path $repositoryRoot 'src\DeveloperControlCenter.Launcher\DeveloperControlCenter.Launcher.csproj'
$outputRoot = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    Join-Path $repositoryRoot '.artifacts\distribution'
} else {
    $OutputDirectory
}
$outputRoot = [System.IO.Path]::GetFullPath($outputRoot)
$null = New-Item -ItemType Directory -Path $outputRoot -Force

$archiveName = "DeveloperControlCenter-win-x64-$Version.zip"
$archivePath = Join-Path $outputRoot $archiveName
if (Test-Path -LiteralPath $archivePath) {
    throw "Refusing to overwrite existing package: $archivePath"
}

$workingRoot = Join-Path $outputRoot ('.dcc-portable-' + [guid]::NewGuid().ToString('N'))
$packageRoot = Join-Path $workingRoot 'DeveloperControlCenter'
$null = New-Item -ItemType Directory -Path $packageRoot -Force
$temporaryArchive = Join-Path $workingRoot $archiveName
$externalManifestPath = Join-Path $outputRoot "DeveloperControlCenter-win-x64-$Version.manifest.json"
$shaFilePath = Join-Path $outputRoot "$archiveName.sha256"
if ((Test-Path -LiteralPath $externalManifestPath) -or (Test-Path -LiteralPath $shaFilePath)) {
    throw "Refusing to overwrite existing distribution metadata for version $Version."
}
$frontendLocationPushed = $false

try {
    Push-Location -LiteralPath $frontendDirectory
    $frontendLocationPushed = $true

    $lockPath = Join-Path $frontendDirectory 'package-lock.json'
    $lockHashBefore = (Get-FileHash -LiteralPath $lockPath -Algorithm SHA256).Hash
    if (-not $SkipNpmCi) {
        Invoke-CheckedCommand -Name 'npm' -Arguments @('ci')
    }
    $lockHashAfterRestore = (Get-FileHash -LiteralPath $lockPath -Algorithm SHA256).Hash
    if ($lockHashBefore -ne $lockHashAfterRestore) {
        throw 'npm ci unexpectedly changed package-lock.json.'
    }
    Invoke-CheckedCommand -Name 'npm' -Arguments @('run', 'build')
    $lintSources = @(Get-ChildItem -LiteralPath (Join-Path $frontendDirectory 'src') -File -Recurse |
        Where-Object { $_.Extension -in @('.js', '.jsx', '.ts', '.tsx') } |
        ForEach-Object { $_.FullName })
    if ($lintSources.Count -eq 0) {
        throw 'React lint did not find JavaScript or TypeScript source files.'
    }
    $lintArguments = @('run', 'lint', '--') + $lintSources
    Invoke-CheckedCommand -Name 'npm' -Arguments $lintArguments

    Pop-Location
    $frontendLocationPushed = $false

    if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot 'src\DeveloperControlCenter.Api\wwwroot\index.html'))) {
        throw 'React production build did not generate API wwwroot/index.html.'
    }

    Invoke-CheckedCommand -Name 'dotnet' -Arguments @(
        'restore', $launcherProject, '--runtime', 'win-x64',
        '-p:RestoreUseStaticGraphEvaluation=true', "-p:Version=$Version"
    )
    Invoke-CheckedCommand -Name 'dotnet' -Arguments @(
        'publish', $launcherProject, '--configuration', 'Release', '--runtime', 'win-x64',
        '--self-contained', 'true', '--no-restore', '--output', $packageRoot,
        '-p:ContinuousIntegrationBuild=true', '-p:Deterministic=true', "-p:Version=$Version"
    )

    $developmentSettingsPath = Join-Path $packageRoot 'appsettings.Development.json'
    if (Test-Path -LiteralPath $developmentSettingsPath -PathType Leaf) {
        Remove-Item -LiteralPath $developmentSettingsPath -Force
    }
    if (Test-Path -LiteralPath $developmentSettingsPath) {
        throw 'Portable package must not contain Development settings.'
    }

    $requiredFiles = @(
        'DeveloperControlCenter.Launcher.exe',
        'DeveloperControlCenter.Launcher.dll',
        'DeveloperControlCenter.Launcher.deps.json',
        'DeveloperControlCenter.Launcher.runtimeconfig.json',
        'appsettings.json',
        'appsettings.Production.json',
        'wwwroot\index.html'
    )
    foreach ($relativePath in $requiredFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $packageRoot $relativePath) -PathType Leaf)) {
            throw "Published package is missing required file: $relativePath"
        }
    }

    $indexPath = Join-Path $packageRoot 'wwwroot\index.html'
    $indexContent = [System.IO.File]::ReadAllText($indexPath)
    $assetReferences = [regex]::Matches($indexContent, '(?:src|href)="(/assets/[^"?#]+)"')
    if ($assetReferences.Count -lt 2) {
        throw 'React index.html must reference its versioned JavaScript and CSS assets.'
    }
    foreach ($assetReference in $assetReferences) {
        $relativeAssetPath = $assetReference.Groups[1].Value.TrimStart('/').Replace('/', '\')
        if (-not (Test-Path -LiteralPath (Join-Path $packageRoot (Join-Path 'wwwroot' $relativeAssetPath)) -PathType Leaf)) {
            throw "React asset referenced by index.html is missing: $relativeAssetPath"
        }
    }

    $runtimeConfig = Get-Content -LiteralPath (Join-Path $packageRoot 'DeveloperControlCenter.Launcher.runtimeconfig.json') -Raw | ConvertFrom-Json
    $includedFrameworkNames = @($runtimeConfig.runtimeOptions.includedFrameworks | ForEach-Object { $_.name })
    foreach ($frameworkName in @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App', 'Microsoft.AspNetCore.App')) {
        if ($includedFrameworkNames -notcontains $frameworkName) {
            throw "Publish is not self-contained: included runtime $frameworkName is missing."
        }
    }

    $productionSettingsPath = Join-Path $packageRoot 'appsettings.Production.json'
    $productionSettings = [System.IO.File]::ReadAllText($productionSettingsPath)
    if ($productionSettings -notmatch '"Profile"\s*:\s*"Personal"' -or
        $productionSettings -match '"PersonalPath"\s*:') {
        throw 'Production settings must select Personal without embedding a machine-specific database path.'
    }

    Get-ChildItem -LiteralPath $packageRoot -Filter '*.pdb' -File -Recurse | Remove-Item -Force

    $readme = @"
# Developer Control Center — Portable Windows x64

Versión: $Version

## Uso

Ejecuta `DeveloperControlCenter.Launcher.exe`. DCC inicia su API exclusivamente en `http://127.0.0.1:5191`, sirve React desde `wwwroot` y abre el navegador. El icono de bandeja permite abrir DCC y salir. Usa **Salir** para detener el host y liberar SQLite.

Este paquete incluye el runtime de .NET y no requiere Visual Studio, .NET SDK, Node.js, npm, Vite, IIS, Docker ni un servicio de Windows.

Consulta `PORTABLE-GUIDE.md` para respaldo, actualización y recuperación. Las notas de esta versión están en `RELEASE-NOTES.md`.

## Actualización desde 0.1.2 o 0.1.3

La versión $Version conserva el esquema de 19 migraciones de 0.1.3; 0.1.2 solo conoce 14. Antes de actualizar, cierra DCC y crea/verifica un backup SQLite consistente. La aplicación conserva la ubicación de datos y la entrada de Windows Credential Manager. No abras una base migrada a 19 con 0.1.2. Para volver a 0.1.3, cierra DCC y conserva la base y el backup; si necesitas volver a 0.1.2, usa una copia compatible anterior a la migración siguiendo la guía. Nunca se restaura automáticamente.

## Datos locales

La base Personal se guarda en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`. Los logs locales del launcher se guardan bajo `%LOCALAPPDATA%\DeveloperControlCenter\logs`. No muevas, borres ni copies la base activa mientras DCC esté abierto.

## Recuperación

Si DCC no inicia, conserva el mensaje de error y consulta el log local. No borres archivos `-wal`, `-shm`, backups ni la base para intentar recuperar el arranque. Detén DCC y sigue el procedimiento de respaldo/restauración documentado en la guía portable del proyecto.
"@
    Set-Content -LiteralPath (Join-Path $packageRoot 'README.md') -Value $readme -Encoding UTF8

    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'docs\distribution\windows-portable.md') -Destination (Join-Path $packageRoot 'PORTABLE-GUIDE.md')
    $releaseNotesPath = Join-Path $repositoryRoot "docs\release\RELEASE-NOTES-$Version.md"
    if (-not (Test-Path -LiteralPath $releaseNotesPath -PathType Leaf)) {
        throw "Version-specific release notes are missing: RELEASE-NOTES-$Version.md"
    }
    Copy-Item -LiteralPath $releaseNotesPath -Destination (Join-Path $packageRoot 'RELEASE-NOTES.md')

    if ([string]::IsNullOrWhiteSpace($SourceCommit)) {
        $gitCommitOutput = & git -C $repositoryRoot rev-parse --short HEAD 2>$null
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($gitCommitOutput -join '').Trim())) {
            throw 'SourceCommit is required when packaging a source snapshot without Git metadata.'
        }
        $commit = ($gitCommitOutput -join '').Trim()
    } else {
        $commit = $SourceCommit.ToLowerInvariant()
    }
    if ([string]::IsNullOrWhiteSpace($SourceBranch)) {
        $gitBranchOutput = & git -C $repositoryRoot branch --show-current 2>$null
        if ($LASTEXITCODE -eq 0) { $SourceBranch = ($gitBranchOutput -join '').Trim() }
    }
    if ([string]::IsNullOrWhiteSpace($SourceBranch)) {
        throw 'SourceBranch is required when packaging a source snapshot without Git metadata.'
    }
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($sdkVersion)) { throw 'Could not determine the .NET SDK version.' }
    $manifest = [ordered]@{
        product = 'Developer Control Center'
        version = $Version
        runtimeIdentifier = 'win-x64'
        selfContained = $true
        configuration = 'Release'
        sourceCommit = $commit
        sourceBranch = $SourceBranch
        sdkVersion = $sdkVersion
        generatedAtUtc = [DateTime]::UtcNow.ToString('O')
        databaseIncluded = $false
    }
    $manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $packageRoot 'build-info.json') -Encoding UTF8

    $forbiddenFilePatterns = @(
        '*.db', '*.db-*', '*.sqlite', '*.sqlite3', '*.sqlite-*', '*.wal', '*.shm',
        '*.log', '*.pdb', '*.pem', '*.pfx', '*.p12', '*.key', '.env', '.env.*', 'secrets.json',
        'appsettings.Development.json'
    )
    $publishedFiles = @(Get-ChildItem -LiteralPath $packageRoot -File -Recurse)
    foreach ($file in $publishedFiles) {
        foreach ($pattern in $forbiddenFilePatterns) {
            if ($file.Name -like $pattern) {
                throw "Forbidden file found in package: $($file.FullName)"
            }
        }
    }

    foreach ($jsonPath in @(Get-ChildItem -LiteralPath $packageRoot -Filter 'appsettings*.json' -File -Recurse)) {
        $jsonText = [System.IO.File]::ReadAllText($jsonPath.FullName)
        if ($jsonText -match '(?i)"(ApiToken|AccessToken|ClientSecret|PrivateKey|Password)"\s*:') {
            throw "Potential secret-bearing setting found in package configuration: $($jsonPath.Name)"
        }
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Compress-Archive -LiteralPath $packageRoot -DestinationPath $temporaryArchive -CompressionLevel Optimal
    $zip = [System.IO.Compression.ZipFile]::OpenRead($temporaryArchive)
    try {
        $zipEntries = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        foreach ($requiredEntry in @(
            'DeveloperControlCenter/DeveloperControlCenter.Launcher.exe',
            'DeveloperControlCenter/appsettings.Production.json',
            'DeveloperControlCenter/wwwroot/index.html',
            'DeveloperControlCenter/README.md',
            'DeveloperControlCenter/PORTABLE-GUIDE.md',
            'DeveloperControlCenter/RELEASE-NOTES.md',
            'DeveloperControlCenter/build-info.json'
        )) {
            if ($zipEntries -notcontains $requiredEntry) {
                throw "ZIP is missing required entry: $requiredEntry"
            }
        }
        foreach ($entry in $zipEntries) {
            if ($entry -match '(?i)(^|/)([^/]+\.db(?:-[^/]*)?|[^/]+\.sqlite(?:3)?|[^/]+\.log|[^/]+\.pem|[^/]+\.pfx|[^/]+\.p12|[^/]+\.key|\.env(?:\..*)?|secrets\.json|[^/]+\.trx|testhost\.exe|[^/]+\.Tests\.dll)$') {
                throw "ZIP contains a prohibited file entry: $entry"
            }
        }
    }
    finally {
        $zip.Dispose()
    }

    Move-Item -LiteralPath $temporaryArchive -Destination $archivePath

    $archiveHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash
    $archiveInfo = Get-Item -LiteralPath $archivePath
    $zipForCount = [System.IO.Compression.ZipFile]::OpenRead($archivePath)
    try { $entryCount = $zipForCount.Entries.Count } finally { $zipForCount.Dispose() }
    $distributionManifest = [ordered]@{
        product = 'Developer Control Center'
        version = $Version
        fileName = $archiveName
        sourceCommit = $commit
        sourceBranch = $SourceBranch
        certifiedFunctionalCommit = $CertifiedFunctionalCommit.ToLowerInvariant()
        sdkVersion = $sdkVersion
        runtime = @($runtimeConfig.runtimeOptions.includedFrameworks | ForEach-Object {
            [ordered]@{ name = $_.name; version = $_.version }
        })
        runtimeIdentifier = 'win-x64'
        selfContained = $true
        configuration = 'Release'
        generatedAtUtc = [DateTime]::UtcNow.ToString('O')
        sizeBytes = $archiveInfo.Length
        fileCount = $entryCount
        sha256 = $archiveHash
        npmCi = [bool](-not $SkipNpmCi)
        reactBuild = 'passed'
        reactLint = 'passed'
        dotnetPublish = 'passed'
        npmAudit = $NpmAuditStatus
        nugetAudit = $NuGetAuditStatus
        reactDoctor = $ReactDoctorStatus
        databaseIncluded = $false
        knownRestrictions = @(
            'Candidate only; portable runtime certification and public distribution approval are pending.',
            'Corporate GitHub App real-data certification remains pending.',
            'SQLite writer-cancellation integration test was intermittent in initial runs; later isolated and full manual Windows runs passed, with cause undetermined.',
            'The durable 276-repository benchmark previously showed latency above the historical baseline; it was not repeated for this SQLite-only fix.'
        )
    }
    $distributionManifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $externalManifestPath -Encoding UTF8
    Set-Content -LiteralPath $shaFilePath -Value "$archiveHash  $archiveName" -Encoding ASCII

    $resolvedOutputRoot = [System.IO.Path]::GetFullPath($outputRoot).TrimEnd('\') + '\'
    $resolvedWorkingRoot = [System.IO.Path]::GetFullPath($workingRoot)
    if (-not $resolvedWorkingRoot.StartsWith($resolvedOutputRoot, [System.StringComparison]::OrdinalIgnoreCase) -or
        -not (Split-Path -Leaf $resolvedWorkingRoot).StartsWith('.dcc-portable-', [System.StringComparison]::Ordinal)) {
        throw 'Refusing to remove a staging folder outside this build output.'
    }
    Remove-Item -LiteralPath $resolvedWorkingRoot -Recurse -Force

    Write-Host "Portable package: $archivePath"
    Write-Host "SHA-256: $archiveHash"
    Write-Host "Source commit: $commit"
    Write-Host "Manifest: $externalManifestPath"
    Write-Host "SHA-256 file: $shaFilePath"
}
finally {
    if ($frontendLocationPushed) {
        Pop-Location
    }
}
