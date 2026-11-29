$outFile = "C:\Users\pulki\Interior 2\scripts.md"
$timestamp = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("# Complete Project Scripts Archive")
[void]$sb.AppendLine("Last updated: $timestamp")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("## Table of Contents")
[void]$sb.AppendLine("1. [Assets/Scripts/InteriorPrototype.cs](#1-assetsscriptsinteriorprototypecs)")
[void]$sb.AppendLine("2. [Assets/Scripts/InteriorPrototype.Project.cs](#2-assetsscriptsinteriorprototypeprojectcs)")
[void]$sb.AppendLine("3. [Assets/Scripts/SolarMath.cs](#3-assetsscriptssolarmathcs)")
[void]$sb.AppendLine("4. [Assets/Scripts/SunlightController.cs](#4-assetsscriptssunlightcontrollercs)")
[void]$sb.AppendLine("5. [Assets/Scripts/WalkthroughController.cs](#5-assetsscriptswalkthroughcontrollercs)")
[void]$sb.AppendLine("6. [Assets/Scripts/LightingAtmosphereController.cs](#6-assetsscriptslightingatmospherecontrollercs)")
[void]$sb.AppendLine("7. [Assets/Scripts/TowerStacker.cs](#7-assetsscriptstowerstackercs)")
[void]$sb.AppendLine("8. [Assets/Scripts/SocietyLayoutController.cs](#8-assetsscriptssocietylayoutcontrollercs)")
[void]$sb.AppendLine("9. [Assets/Scripts/SunlightAuditUtility.cs](#9-assetsscriptssunlightauditutilitycs)")
[void]$sb.AppendLine("10. [Assets/Scripts/EditorUIManager.cs](#10-assetsscriptseditoruimanagercs)")
[void]$sb.AppendLine("11. [Assets/Scripts/FloorPlanEditor.cs](#11-assetsscriptsfloorplaneditorcs)")
[void]$sb.AppendLine("12. [Assets/Editor/SetupPrototypeScene.cs](#12-assetseditorsetupprototypescenecs)")
[void]$sb.AppendLine("13. [Assets/Editor/Phase1VerifyTools.cs](#13-assetseditorphase1verifytoolscs)")
[void]$sb.AppendLine("14. [Assets/Editor/Phase2VerifyTools.cs](#14-assetseditorphase2verifytoolscs)")
[void]$sb.AppendLine("15. [Assets/Editor/Phase3VerifyTools.cs](#15-assetseditorphase3verifytoolscs)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("---")
[void]$sb.AppendLine("")

$files = @(
    @{ Title = "1. Assets/Scripts/InteriorPrototype.cs"; Path = "InteriorPrototype\Assets\Scripts\InteriorPrototype.cs" },
    @{ Title = "2. Assets/Scripts/InteriorPrototype.Project.cs"; Path = "InteriorPrototype\Assets\Scripts\InteriorPrototype.Project.cs" },
    @{ Title = "3. Assets/Scripts/SolarMath.cs"; Path = "InteriorPrototype\Assets\Scripts\SolarMath.cs" },
    @{ Title = "4. Assets/Scripts/SunlightController.cs"; Path = "InteriorPrototype\Assets\Scripts\SunlightController.cs" },
    @{ Title = "5. Assets/Scripts/WalkthroughController.cs"; Path = "InteriorPrototype\Assets\Scripts\WalkthroughController.cs" },
    @{ Title = "6. Assets/Scripts/LightingAtmosphereController.cs"; Path = "InteriorPrototype\Assets\Scripts\LightingAtmosphereController.cs" },
    @{ Title = "7. Assets/Scripts/TowerStacker.cs"; Path = "InteriorPrototype\Assets\Scripts\TowerStacker.cs" },
    @{ Title = "8. Assets/Scripts/SocietyLayoutController.cs"; Path = "InteriorPrototype\Assets\Scripts\SocietyLayoutController.cs" },
    @{ Title = "9. Assets/Scripts/SunlightAuditUtility.cs"; Path = "InteriorPrototype\Assets\Scripts\SunlightAuditUtility.cs" },
    @{ Title = "10. Assets/Scripts/EditorUIManager.cs"; Path = "InteriorPrototype\Assets\Scripts\EditorUIManager.cs" },
    @{ Title = "11. Assets/Scripts/FloorPlanEditor.cs"; Path = "InteriorPrototype\Assets\Scripts\FloorPlanEditor.cs" },
    @{ Title = "12. Assets/Editor/SetupPrototypeScene.cs"; Path = "InteriorPrototype\Assets\Editor\SetupPrototypeScene.cs" },
    @{ Title = "13. Assets/Editor/Phase1VerifyTools.cs"; Path = "InteriorPrototype\Assets\Editor\Phase1VerifyTools.cs" },
    @{ Title = "14. Assets/Editor/Phase2VerifyTools.cs"; Path = "InteriorPrototype\Assets\Editor\Phase2VerifyTools.cs" },
    @{ Title = "15. Assets/Editor/Phase3VerifyTools.cs"; Path = "InteriorPrototype\Assets\Editor\Phase3VerifyTools.cs" }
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
