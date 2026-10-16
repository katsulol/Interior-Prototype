$outFile = "C:\Users\pulki\Interior 2\scripts.md"
$timestamp = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("# Complete Project Scripts Archive")
[void]$sb.AppendLine("Last updated: $timestamp")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("## Table of Contents")
[void]$sb.AppendLine("1. [Assets/Scripts/InteriorPrototype.cs](#1-assetsscriptsinteriorprototypecs)")
[void]$sb.AppendLine("2. [Assets/Scripts/InteriorPrototype.Project.cs](#2-assetsscriptsinteriorprototypeprojectcs)")
[void]$sb.AppendLine("3. [Assets/Scripts/EditorUIManager.cs](#3-assetssscriptseditoruimanagercs)")
[void]$sb.AppendLine("4. [Assets/Scripts/FloorPlanEditor.cs](#4-assetsscriptsfloorplaneditorcs)")
[void]$sb.AppendLine("5. [Assets/Editor/SetupPrototypeScene.cs](#5-assetseditorsetupprototypescenecs)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("---")
[void]$sb.AppendLine("")

$files = @(
    @{ Title = "1. Assets/Scripts/InteriorPrototype.cs"; Path = "InteriorPrototype\Assets\Scripts\InteriorPrototype.cs" },
    @{ Title = "2. Assets/Scripts/InteriorPrototype.Project.cs"; Path = "InteriorPrototype\Assets\Scripts\InteriorPrototype.Project.cs" },
    @{ Title = "3. Assets/Scripts/EditorUIManager.cs"; Path = "InteriorPrototype\Assets\Scripts\EditorUIManager.cs" },
    @{ Title = "4. Assets/Scripts/FloorPlanEditor.cs"; Path = "InteriorPrototype\Assets\Scripts\FloorPlanEditor.cs" },
    @{ Title = "5. Assets/Editor/SetupPrototypeScene.cs"; Path = "InteriorPrototype\Assets\Editor\SetupPrototypeScene.cs" }
)

foreach ($f in $files) {
    [void]$sb.AppendLine("## $($f.Title)")
    [void]$sb.AppendLine('```csharp')
    $content = [System.IO.File]::ReadAllText((Resolve-Path $f.Path))
    [void]$sb.AppendLine($content)
    [void]$sb.AppendLine('```')
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("---")
    [void]$sb.AppendLine("")
}

[System.IO.File]::WriteAllText($outFile, $sb.ToString(), [System.Text.Encoding]::UTF8)
Write-Output "Wrote scripts.md successfully. Size: $((Get-Item $outFile).Length) bytes"
