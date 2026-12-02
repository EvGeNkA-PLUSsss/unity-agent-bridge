<#
.SYNOPSIS
    Клиент Agent Bridge: послать команду в запущенный редактор Unity.

.DESCRIPTION
    POST http://127.0.0.1:8787/cmd  {"cmd":"...","args":{...}}
    Порт берётся из Library\AgentBridge\status.json, иначе 8787.

.EXAMPLE
    .\tools\unity.ps1 ping
    .\tools\unity.ps1 hierarchy -ArgsJson '{"depth":3}'
    .\tools\unity.ps1 create -ArgsJson '{"name":"Cube","primitive":"Cube","position":[0,1,0]}'
    .\tools\unity.ps1 -Wait ping
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)][string]$Cmd,
    [string]$ArgsJson = '{}',
    [int]$Port = 0,
    [int]$TimeoutSec = 180,
    [switch]$Wait,
    [int]$WaitSec = 120,
    [switch]$NoPretty,
    [switch]$Raw
)

$ErrorActionPreference = 'Stop'

try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

# Файл статуса лежит в Library/AgentBridge проекта Unity — ищем его в текущей папке и рядом.
function Find-StatusFile {
    $candidates = @(
        (Join-Path (Get-Location) 'Library\AgentBridge\status.json'),
        (Join-Path $PSScriptRoot '..\Library\AgentBridge\status.json'),
        (Join-Path $PSScriptRoot '..\..\Library\AgentBridge\status.json')
    )
    foreach ($candidate in $candidates) { if (Test-Path $candidate) { return $candidate } }
    return $null
}
$statusFile = Find-StatusFile

function Get-BridgePort {
    param([int]$Explicit)
    if ($Explicit -gt 0) { return $Explicit }
    if ($statusFile -and (Test-Path $statusFile)) {
        try {
            $info = Get-Content $statusFile -Raw | ConvertFrom-Json
            if ($info.port) { return [int]$info.port }
        } catch { }
    }
    return 8787
}

function ConvertTo-PrettyJson {
    param([string]$Json)
    if ([string]::IsNullOrWhiteSpace($Json)) { return '' }
    $sb = New-Object System.Text.StringBuilder
    $indent = 0
    $inString = $false
    $escaped = $false
    foreach ($ch in $Json.ToCharArray()) {
        if ($inString) {
            [void]$sb.Append($ch)
            if ($escaped) { $escaped = $false }
            elseif ($ch -eq '\') { $escaped = $true }
            elseif ($ch -eq '"') { $inString = $false }
            continue
        }
        switch ($ch) {
            '"' { $inString = $true; [void]$sb.Append($ch) }
            '{' { [void]$sb.Append($ch); $indent++; [void]$sb.Append("`n"); [void]$sb.Append(' ' * ($indent * 2)) }
            '[' { [void]$sb.Append($ch); $indent++; [void]$sb.Append("`n"); [void]$sb.Append(' ' * ($indent * 2)) }
            '}' { $indent--; [void]$sb.Append("`n"); [void]$sb.Append(' ' * ($indent * 2)); [void]$sb.Append($ch) }
            ']' { $indent--; [void]$sb.Append("`n"); [void]$sb.Append(' ' * ($indent * 2)); [void]$sb.Append($ch) }
            ',' { [void]$sb.Append($ch); [void]$sb.Append("`n"); [void]$sb.Append(' ' * ($indent * 2)) }
            ':' { [void]$sb.Append(': ') }
            default { [void]$sb.Append($ch) }
        }
    }
    return $sb.ToString()
}

function Invoke-BridgeGet {
    param([string]$Uri, [int]$Timeout = 5)
    try {
        $response = Invoke-WebRequest -Uri $Uri -Method Get -UseBasicParsing -TimeoutSec $Timeout
        return $response.Content
    } catch {
        return $null
    }
}

$bridgePort = Get-BridgePort -Explicit $Port
$baseUri = "http://127.0.0.1:$bridgePort"

if ($Wait) {
    $deadline = (Get-Date).AddSeconds($WaitSec)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        $pingJson = Invoke-BridgeGet -Uri "$baseUri/ping" -Timeout 3
        if ($pingJson) { $ready = $true; break }
        Start-Sleep -Milliseconds 700
    }
    if (-not $ready) {
        Write-Error "Мост не поднялся за $WaitSec с на порту $bridgePort. Проверь окно Unity и Tools > Agent Bridge > Статус."
        exit 2
    }
}

if ([string]::IsNullOrWhiteSpace($Cmd)) { $Cmd = 'ping' }

$payload = '{"cmd":' + (ConvertTo-Json $Cmd -Compress) + ',"args":' + $ArgsJson + '}'
$bodyBytes = [System.Text.Encoding]::UTF8.GetBytes($payload)

try {
    $response = Invoke-WebRequest -Uri "$baseUri/cmd" -Method Post -Body $bodyBytes `
        -ContentType 'application/json; charset=utf-8' -UseBasicParsing -TimeoutSec $TimeoutSec
} catch {
    Write-Error "Не смог связаться с мостом на $baseUri : $($_.Exception.Message)"
    exit 2
}

$json = $response.Content

try { $parsed = $json | ConvertFrom-Json } catch { $parsed = $null }

if ($parsed -and $parsed.PSObject.Properties['ok'] -and (-not $parsed.ok)) {
    if ($NoPretty -or $Raw) { Write-Output $json } else { Write-Output (ConvertTo-PrettyJson $json) }
    Write-Error "Команда не выполнена: $($parsed.error)"
    exit 1
}

if ($Raw -or $NoPretty) { Write-Output $json }
else { Write-Output (ConvertTo-PrettyJson $json) }

exit 0
