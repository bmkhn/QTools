param([string]$AutoCAD = 'C:\Program Files\Autodesk\AutoCAD 2021')
$ErrorActionPreference = 'Stop'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library "/reference:$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" "/reference:$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" /platform:x64 /reference:System.IO.Compression.dll "/out:$PSScriptRoot\QVICINITY.dll" "/reference:$AutoCAD\accoremgd.dll" "/reference:$AutoCAD\acdbmgd.dll" "/reference:$AutoCAD\acmgd.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "$PSScriptRoot\Viewport.cs" "$PSScriptRoot\InPlace.cs" "$PSScriptRoot\MapEditor.cs" "$PSScriptRoot\QVICINITY.cs" "$PSScriptRoot\QKMZ.cs"
if ($LASTEXITCODE) { throw 'Compilation failed.' }
