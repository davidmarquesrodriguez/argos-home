# Builds Argos Home for Windows as a single .exe in .\dist
# Usage:  .\publish.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# The exe carries the launcher APK. It must be signed with the release key: an APK signed with the
# debug key could not update the launcher already installed on a Fire Stick.
if (-not (Test-Path ../android/key.properties) -and -not $env:ARGOS_HOME_KEYSTORE) {
    throw 'Falta android/key.properties (la clave de firma del launcher): no se publica.'
}
Push-Location ../android
.\gradlew.bat :app:exportToWindows --console=plain
$gradleExit = $LASTEXITCODE
Pop-Location
if ($gradleExit -ne 0) { throw 'El launcher de Android no ha compilado: no se publica.' }

dotnet test tests/ArgosHome.Core.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Los tests han fallado: no se publica.' }

dotnet publish src/ArgosHome.Windows -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -o dist 2>&1 | Tee-Object -FilePath publish.log
if ($LASTEXITCODE -ne 0) { throw 'La publicación ha fallado.' }

# IntelliSense files from the WebView2 package; not needed to run the app.
Remove-Item dist/*.xml -ErrorAction SilentlyContinue

# Replace the previous build. If it is open, Windows locks the file: say so instead of keeping the old one.
try {
    [System.IO.File]::Move((Join-Path $PSScriptRoot 'dist/ArgosHome.Windows.exe'), (Join-Path $PSScriptRoot 'dist/Argos Home.exe'), $true)
}
catch {
    throw "No se puede sustituir 'dist\Argos Home.exe' (¿está abierta?). Ciérrala y vuelve a publicar. El exe nuevo está en dist\ArgosHome.Windows.exe."
}
Get-ChildItem dist | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
