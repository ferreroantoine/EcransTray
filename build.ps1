# Compile EcransTray.exe et l'installateur EcransTray-Setup.exe avec le compilateur C# fourni avec Windows
# (aucune installation requise).
#   ./build.ps1            appli + installateur
#   ./build.ps1 -Console   appli en mode console (journal visible), sans installateur
param([switch]$Console)
$ErrorActionPreference = "Stop"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
Push-Location $PSScriptRoot
try {
    $icon = "assets\EcransTray.ico"
    if (-not (Test-Path $icon)) { & .\installer\make-icon.ps1 }

    $target = if ($Console) { "exe" } else { "winexe" }
    $out = if ($Console) { "EcransTray-console.exe" } else { "EcransTray.exe" }
    & $csc /nologo /optimize+ /platform:x64 /target:$target /codepage:65001 /win32icon:$icon /out:$out `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
    if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de $out" }
    if ($Console) { return }

    & $csc /nologo /optimize+ /platform:x64 /target:winexe /codepage:65001 /define:SETUP /win32icon:$icon `
        /resource:EcransTray.exe,EcransTray.exe /out:EcransTray-Setup.exe `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll installer\Setup.cs src\AssemblyInfo.cs
    if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de l'installateur" }
    Write-Host "OK : EcransTray.exe, EcransTray-Setup.exe"
}
finally { Pop-Location }
