param(
    [string]$Version = "0.1.0"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\SoundScrollHub\SoundScrollHub.csproj"
$distRoot = Join-Path $repoRoot "dist"
$stageDir = Join-Path $distRoot "SoundScrollHub"
$zipName = "SoundScrollHub-v$Version-win-x64.zip"
$zipPath = Join-Path $distRoot $zipName

Write-Host "Building SoundScrollHub v$Version (win-x64 self-contained single-file)..." -ForegroundColor Cyan

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $stageDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Create ready-to-use themes/ directory next to SoundScrollHub.exe
$themesDir = Join-Path $stageDir "themes"
New-Item -ItemType Directory -Path $themesDir -Force | Out-Null

$themesReadme = @"
SoundScrollHub - Themes (Resource Packs)
========================================

Drop theme pack folders here, just like Minecraft resource packs!

Example structure:
  themes/
    MyTheme/
      pack.png                  (optional pack thumbnail)
      theme.json                (optional colors, font, sizes, animation timings)
      icons/
        mixer.png               (optional custom icon overrides)
        settings.png
        exit.png
        pin.png
        cursor.png
        power.png
        shield.png
        step.png
        theme.png
        animation.png
        appear.png
        popout.png
        trigger.png
        tap1.png
        tap2.png
        hold.png
        check.png
        cross.png
        back.png
      petals/
        petal.png               (optional drawn top petal, rotated across all 8 slots)
        petal_active.png        (optional active petal state)
        petal_1.png .. petal_8.png
        center.png              (optional center circle image)

Tip: Right-click the SoundScrollHub tray icon -> "Create Template Theme"
to generate a ready-to-edit starter pack automatically!
"@

Set-Content -Path (Join-Path $themesDir "README.txt") -Value $themesReadme -Encoding UTF8

# Package ZIP archive
Compress-Archive -Path $stageDir -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host ""
Write-Host "Release ready:" -ForegroundColor Green
Write-Host "  Folder:  $stageDir"
Write-Host "  Archive: $zipPath"
