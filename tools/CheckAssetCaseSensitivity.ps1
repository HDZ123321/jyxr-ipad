[CmdletBinding()]
param(
    [string]$RepoRoot
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path $PSScriptRoot -Parent
}
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

$modsRoot = Join-Path $RepoRoot 'mods'
$godotAssetsRoot = Join-Path $RepoRoot 'src/Game.Godot/assets'

function Strip-JsonComments([string]$Text) {
    # Remove single-line // comments outside strings and trailing commas for loose JSON parsing.
    $sb = [System.Text.StringBuilder]::new($Text.Length)
    $inString = $false
    $escape = $false
    $i = 0
    while ($i -lt $Text.Length) {
        $ch = $Text[$i]
        if ($inString) {
            [void]$sb.Append($ch)
            if ($escape) {
                $escape = $false
            } elseif ($ch -eq '\') {
                $escape = $true
            } elseif ($ch -eq '"') {
                $inString = $false
            }
            $i++
            continue
        }

        if ($ch -eq '"') {
            $inString = $true
            [void]$sb.Append($ch)
            $i++
            continue
        }

        if ($ch -eq '/' -and ($i + 1) -lt $Text.Length -and $Text[$i + 1] -eq '/') {
            while ($i -lt $Text.Length -and $Text[$i] -ne "`n") { $i++ }
            continue
        }

        [void]$sb.Append($ch)
        $i++
    }
    $noComments = $sb.ToString()
    return [regex]::Replace($noComments, ',(?=\s*[\}\]])', '')
}

# Build exact and case-insensitive index of all files under mods/*/assets and src/Game.Godot/assets
$exactAssetSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$ciAssetMap = [System.Collections.Generic.Dictionary[string, System.Collections.Generic.List[string]]]::new([System.StringComparer]::OrdinalIgnoreCase)

function Index-AssetTree([string]$BaseDir, [string]$SourceLabel) {
    if (-not (Test-Path -LiteralPath $BaseDir)) { return }
    $baseFull = (Resolve-Path -LiteralPath $BaseDir).Path
    Get-ChildItem -LiteralPath $baseFull -Recurse -File | ForEach-Object {
        if ($_.Extension -eq '.import' -or $_.Extension -eq '.uid') { return }
        $rel = $_.FullName.Substring($baseFull.Length + 1).Replace('\', '/')
        [void]$exactAssetSet.Add($rel)
        if (-not $ciAssetMap.ContainsKey($rel)) {
            $ciAssetMap[$rel] = [System.Collections.Generic.List[string]]::new()
        }
        $ciAssetMap[$rel].Add("$SourceLabel/$rel")
    }
}

Index-AssetTree $godotAssetsRoot 'res://assets'
Get-ChildItem -LiteralPath $modsRoot -Directory | Sort-Object Name | ForEach-Object {
    Index-AssetTree (Join-Path $_.FullName 'assets') "mods/$($_.Name)/assets"
}

$textureExts = @('.png', '.jpg', '.jpeg', '.webp', '.tres', '.res')
$audioExts = @('.ogg', '.mp3', '.wav')
$videoExts = @('.ogv')
$animExts = @('.tres', '.res')

$caseMismatches = [System.Collections.Generic.List[object]]::new()
$missingAssets = [System.Collections.Generic.List[object]]::new()
$checkedCount = 0

function Check-AssetReference([string]$Origin, [string]$RawRef, [string]$Kind) {
    if ([string]::IsNullOrWhiteSpace($RawRef)) { return }
    $ref = $RawRef.Trim()
    if (-not $ref.Contains('/')) { return }
    if ($ref.StartsWith('res://')) { return }

    $script:checkedCount++
    $assetPath = switch ($Kind) {
        'texture' { "art/$ref" }
        'audio'   { $ref }
        'video'   { $ref }
        'anim'    { "animation/$ref" }
        default   { $ref }
    }

    $exts = switch ($Kind) {
        'texture' { $textureExts }
        'audio'   { $audioExts }
        'video'   { $videoExts }
        'anim'    { $animExts }
        default   { @('') }
    }

    $fileName = ($assetPath -split '/')[-1]
    $candidates = if ([System.IO.Path]::HasExtension($fileName)) {
        @($assetPath)
    } else {
        $exts | ForEach-Object { "$assetPath$_" }
    }

    foreach ($cand in $candidates) {
        if ($exactAssetSet.Contains($cand)) {
            return
        }
    }

    foreach ($cand in $candidates) {
        if ($ciAssetMap.ContainsKey($cand)) {
            $actual = $ciAssetMap[$cand][0]
            $caseMismatches.Add([pscustomobject]@{
                Origin    = $Origin
                Reference = $RawRef
                Expected  = $cand
                Actual    = $actual
            })
            return
        }
    }

    $missingAssets.Add([pscustomobject]@{
        Origin    = $Origin
        Reference = $RawRef
        Expected  = $assetPath
    })
}

# 1. Check resources.json across all mods
Get-ChildItem -LiteralPath $modsRoot -Directory | Sort-Object Name | ForEach-Object {
    $modName = $_.Name
    $resFile = Join-Path $_.FullName 'data/resources.json'
    if (Test-Path -LiteralPath $resFile) {
        $json = Strip-JsonComments ([System.IO.File]::ReadAllText($resFile, [System.Text.Encoding]::UTF8))
        $items = $json | ConvertFrom-Json
        foreach ($item in $items) {
            if (-not $item.value) { continue }
            $val = [string]$item.value
            if (-not $val.Contains('/')) { continue }
            $kind = if ($val.StartsWith('audio/')) { 'audio' }
                    elseif ($val.StartsWith('video/')) { 'video' }
                    else { 'texture' }
            Check-AssetReference "mods/$modName/data/resources.json [$($item.id)]" $val $kind
        }
    }

    # 2. Check character models & skill animations (exact case against assets/animation)
    $charFile = Join-Path $_.FullName 'data/characters.json'
    if (Test-Path -LiteralPath $charFile) {
        $chars = (Strip-JsonComments ([System.IO.File]::ReadAllText($charFile, [System.Text.Encoding]::UTF8))) | ConvertFrom-Json
        foreach ($c in $chars) {
            if ($c.model) {
                Check-AssetReference "mods/$modName/data/characters.json [$($c.id)].model" "combatant/$($c.model)" 'anim'
            }
        }
    }

    foreach ($skillFileName in @('external-skills.json', 'internal-skills.json', 'special-skills.json', 'legend-skills.json')) {
        $sf = Join-Path $_.FullName "data/$skillFileName"
        if (Test-Path -LiteralPath $sf) {
            $skills = (Strip-JsonComments ([System.IO.File]::ReadAllText($sf, [System.Text.Encoding]::UTF8))) | ConvertFrom-Json
            foreach ($s in $skills) {
                if ($s.animation) {
                    Check-AssetReference "mods/$modName/data/$skillFileName [$($s.id)].animation" "skill/$($s.animation)" 'anim'
                }
                if ($s.formSkills) {
                    foreach ($f in $s.formSkills) {
                        if ($f.animation) {
                            Check-AssetReference "mods/$modName/data/$skillFileName [$($s.id)/$($f.id)].animation" "skill/$($f.animation)" 'anim'
                        }
                    }
                }
            }
        }
    }

    # 3. Scan all JSON, patch, and .story files for explicit relative media paths
    $textFiles = Get-ChildItem -LiteralPath $_.FullName -Recurse -File | Where-Object {
        $_.Extension -in @('.json', '.story') -and $_.Name -ne 'resources.json'
    }
    $pathRegex = [regex]'"((?:head|map|battle_bg|icon|item|ui|misc|audio|video)/[^"\\]+)"'
    foreach ($tf in $textFiles) {
        $relTf = $tf.FullName.Substring($RepoRoot.Length + 1).Replace('\', '/')
        $content = [System.IO.File]::ReadAllText($tf.FullName, [System.Text.Encoding]::UTF8)
        foreach ($m in $pathRegex.Matches($content)) {
            $val = $m.Groups[1].Value
            $kind = if ($val.StartsWith('audio/')) { 'audio' }
                    elseif ($val.StartsWith('video/')) { 'video' }
                    else { 'texture' }
            Check-AssetReference $relTf $val $kind
        }
    }
}

Write-Host "Checked $checkedCount asset references across mods."
Write-Host "Case mismatches (APFS hazards): $($caseMismatches.Count)"
Write-Host "Missing assets: $($missingAssets.Count)"

if ($caseMismatches.Count -gt 0) {
    Write-Host "`n--- CASE MISMATCHES ---"
    $caseMismatches | Format-Table -AutoSize | Out-String | Write-Host
}

if ($missingAssets.Count -gt 0) {
    Write-Host "`n--- MISSING ASSETS (first 30) ---"
    $missingAssets | Select-Object -First 30 | Format-Table -AutoSize | Out-String | Write-Host
}
