<#
.SYNOPSIS
    Builds 1.7\Corrections\French.xml from two copies of the official French translation.
.DESCRIPTION
    -Official  : folder laid out like the Ludeon/RimWorld-fr repository (Core\Keyed\..., Odyssey\DefInjected\...),
                 holding the texts shipped with the game.
    -Corrected : same layout, with the pull requests merged. Only files present here are compared.
    Every text that differs is written with its old and its new value: the mod replaces a text only
    when the game still ships the old value.
#>
param(
    [Parameter(Mandatory)][string]$Official,
    [Parameter(Mandatory)][string]$Corrected,
    [string]$OutFile
)
$ErrorActionPreference = 'Stop'
if (-not $OutFile) { $OutFile = Join-Path $PSScriptRoot '..\1.7\Corrections\French.xml' }
Add-Type -AssemblyName System.Xml.Linq
$Official = (Resolve-Path $Official).ProviderPath.TrimEnd('\')
$Corrected = (Resolve-Path $Corrected).ProviderPath.TrimEnd('\')

function New-Element([string]$Name) { New-Object System.Xml.Linq.XElement ([System.Xml.Linq.XName]::Get($Name)) }
function Set-Attr($Element, [string]$Name, [string]$Value) { $Element.SetAttributeValue([System.Xml.Linq.XName]::Get($Name), $Value) }

# Same parsing as DefInjectionPackage.AddDataFromFile / DirectXmlLoaderSimple: string, or string[] for a list
function Read-Entries([string]$Path) {
    $map = New-Object System.Collections.Specialized.OrderedDictionary  # case-sensitive
    if (-not (Test-Path -LiteralPath $Path)) { return $map }
    $doc = [System.Xml.Linq.XDocument]::Load($Path)
    foreach ($node in $doc.Root.Elements()) {
        $key = $node.Name.ToString()
        if ($key -eq 'rep') { throw "Old <rep> syntax not supported: $Path" }
        if ($node.HasElements) {
            if ($key.EndsWith('.slateRef')) { throw "slateRef with child elements not supported: $key" }
            $items = @($node.Elements() | ForEach-Object { $_.Value.Replace('\n', "`n") })
            $map[$key] = [string[]]$items
        }
        else { $map[$key] = $node.Value.Replace('\n', "`n") }
    }
    return $map
}

# Same parsing as GenText.LinesFromString
function Read-Lines([string]$Path) {
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($raw in ([IO.File]::ReadAllText($Path) -split "`r`n|`n")) {
        if ($raw.Length -eq 0) { continue }
        $line = $raw.Trim()
        if ($line.StartsWith('//')) { continue }
        $line = ($line -split '//', 0, 'SimpleMatch')[0]
        if ($line.Length) { $lines.Add($line) }
    }
    return , $lines.ToArray()
}

function Test-Same($A, $B) {
    if ($null -eq $A -or $null -eq $B) { return $false }
    if (($A -is [array]) -ne ($B -is [array])) { return $false }
    if ($A -isnot [array]) { return [string]::Equals($A, $B, 'Ordinal') }
    if ($A.Count -ne $B.Count) { return $false }
    for ($i = 0; $i -lt $A.Count; $i++) { if (-not [string]::Equals($A[$i], $B[$i], 'Ordinal')) { return $false } }
    return $true
}

function Add-Value($Parent, [string]$Name, $Value) {
    if ($null -eq $Value) { return }
    $e = New-Element $Name
    if ($Value -is [array]) { foreach ($v in $Value) { $li = New-Element 'li'; $li.Value = $v; $e.Add($li) } }
    else { $e.Value = $Value }
    $Parent.Add($e)
}

$root = New-Element 'Corrections'
$count = @{ Keyed = 0; Text = 0; List = 0; Strings = 0 }
foreach ($file in Get-ChildItem -LiteralPath $Corrected -Recurse -File | Sort-Object FullName) {
    $rel = $file.FullName.Substring($Corrected.Length + 1)
    $before = Join-Path $Official $rel
    $parts = $rel -split '\\'
    $module = $parts[0]
    if ($parts[1] -eq 'Strings') {
        $new = Read-Lines $file.FullName
        $old = $null
        if (Test-Path -LiteralPath $before) { $old = Read-Lines $before }
        if (Test-Same $old $new) { continue }
        $e = New-Element 'Strings'
        Set-Attr $e 'module' $module
        Set-Attr $e 'key' ((($parts[2..($parts.Count - 1)]) -join '/') -replace '\.txt$', '')
        Add-Value $e 'old' $old; Add-Value $e 'new' $new
        $root.Add($e); $count.Strings++
        continue
    }
    if ($file.Extension -ne '.xml' -or $parts[1] -notin 'Keyed', 'DefInjected') { throw "Unexpected file: $rel" }
    $oldMap = Read-Entries $before
    $newMap = Read-Entries $file.FullName
    foreach ($key in $oldMap.Keys) { if (-not $newMap.Contains($key)) { Write-Warning "Key removed, ignored: $rel $key" } }
    foreach ($key in $newMap.Keys) {
        $old = $oldMap[$key]; $new = $newMap[$key]
        if (Test-Same $old $new) { continue }
        if ($parts[1] -eq 'Keyed') { $e = New-Element 'Keyed'; $count.Keyed++ }
        else {
            $e = New-Element 'Def'; Set-Attr $e 'type' $parts[2]
            if ($new -is [array]) { $count.List++ } else { $count.Text++ }
        }
        Set-Attr $e 'module' $module
        Set-Attr $e 'key' $key
        if ($null -eq $old) { Write-Warning "New key: $rel $key" }
        Add-Value $e 'old' $old; Add-Value $e 'new' $new
        $root.Add($e)
    }
}
$out = [IO.Path]::GetFullPath($OutFile)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))
$document = New-Object System.Xml.Linq.XDocument
$document.Add($root)
$document.Save($out)
"{0}: Keyed {1}, texts {2}, lists {3}, word files {4}" -f $out, $count.Keyed, $count.Text, $count.List, $count.Strings
