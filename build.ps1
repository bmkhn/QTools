param([string]$AutoCAD)
$ErrorActionPreference = 'Stop'

if (!$AutoCAD) {
    $installs = @(Get-ChildItem "$env:ProgramFiles\Autodesk" -Directory -Filter 'AutoCAD *' -ErrorAction SilentlyContinue |
        Where-Object {
            $api = Get-Item -LiteralPath (Join-Path $_.FullName 'acmgd.dll') -ErrorAction SilentlyContinue
            $api.VersionInfo.FileMajorPart -eq 24
        })
    if ($installs.Count -ne 1) {
        throw 'Specify one AutoCAD 24.x installation folder using -AutoCAD.'
    }
    $AutoCAD = $installs[0].FullName
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library "/reference:$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" "/reference:$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" /platform:x64 /reference:System.IO.Compression.dll "/out:$PSScriptRoot\QTools.dll" "/reference:$AutoCAD\accoremgd.dll" "/reference:$AutoCAD\acdbmgd.dll" "/reference:$AutoCAD\acmgd.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "$PSScriptRoot\Viewport.cs" "$PSScriptRoot\InPlace.cs" "$PSScriptRoot\MapEditor.cs" "$PSScriptRoot\QVICINITY.cs" "$PSScriptRoot\QKMZ.cs" "$PSScriptRoot\PlanList.cs"
if ($LASTEXITCODE) { throw 'Compilation failed.' }
