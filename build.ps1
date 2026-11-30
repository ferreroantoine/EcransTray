# Compile EcransTray.exe avec le compilateur C# fourni avec Windows (aucune installation requise)
param([switch]$Console)
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$target = if ($Console) { "exe" } else { "winexe" }
$out = if ($Console) { "EcransTray-console.exe" } else { "EcransTray.exe" }
Push-Location $PSScriptRoot
& $csc /nologo /optimize+ /platform:x64 /target:$target /codepage:65001 /out:$out `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
Pop-Location
