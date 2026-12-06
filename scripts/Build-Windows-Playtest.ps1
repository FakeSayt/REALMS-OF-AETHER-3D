param(
    [string]$UnityEditorPath = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot
$unityProject = Join-Path $repoRoot "unity-client"
$buildPath = Join-Path $unityProject "Builds/Windows/REALMS_OF_AETHER_3D.exe"
$logPath = Join-Path $repoRoot "unity-windows-build.log"

if ([string]::IsNullOrWhiteSpace($UnityEditorPath)) {
    $candidate = Get-Command Unity.exe -ErrorAction SilentlyContinue
    if ($candidate) {
        $UnityEditorPath = $candidate.Source
    } else {
        $hubEditors = Join-Path $env:ProgramFiles "Unity/Hub/Editor"
        $editor = Get-ChildItem $hubEditors -Filter Unity.exe -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\Editor\\Unity\.exe$" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($editor) { $UnityEditorPath = $editor.FullName }
    }
}

if ([string]::IsNullOrWhiteSpace($UnityEditorPath) -or -not (Test-Path $UnityEditorPath)) {
    throw "Unity Editor was not found. Install Unity 6 with Windows Build Support (IL2CPP or Mono), or pass -UnityEditorPath 'C:\Path\To\Unity.exe'."
}

Write-Host "Unity Editor: $UnityEditorPath"
Write-Host "Project: $unityProject"
Write-Host "Generating the scene and building Windows x86_64. First import may take several minutes."

& $UnityEditorPath -batchmode -quit -accept-apiupdate -projectPath $unityProject -executeMethod "RealmsOfAether.Editor.WorldMapPrototypeSceneBuilder.BuildWindowsPlaytest" -logFile $logPath
$unityExit = $LASTEXITCODE

if ($unityExit -ne 0) {
    Write-Host "Unity build failed. Review: $logPath"
    throw "Unity Editor exited with code $unityExit."
}

if (-not (Test-Path $buildPath)) {
    throw "Unity returned success but the expected executable was not found: $buildPath"
}

Write-Host ""
Write-Host "Windows playtest build created:"
Write-Host $buildPath
Write-Host "Keep the local backend running with scripts/Start-Local-Playtest.ps1 before launching the game."
