# Windows only. Compose stays unelevated. Only the firewall action requests UAC.
param(
    [Parameter(Mandatory)][ValidateSet('Start','Stop','Rules','Clear')][string]$Action,
    [Parameter(Mandatory)][ValidatePattern('^atlasnet-[a-f0-9]{12}$')][string]$Project,
    [ValidatePattern('^(\d{1,3}\.){3}\d{1,3}$')][string]$Address = '127.0.0.1',
    [ValidatePattern('^(\d{1,3}\.){3}\d{1,3}/\d{1,2}$')][string]$Subnet = '127.0.0.0/8',
    [switch]$Web
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$group = "AtlasNet Local $Project"
function Clear-AtlasRules {
    # Never edit existing Docker or Unity rules.
    Get-NetFirewallRule -PolicyStore PersistentStore |
        Where-Object { $_.Group -eq $group -and $_.Name -in "$Project-LAN-TCP","$Project-LAN-UDP" } |
        Remove-NetFirewallRule
}

if ($Action -in 'Rules','Clear') {
    try {
        Clear-AtlasRules
        if ($Action -eq 'Rules') {
            $ip = Get-NetIPAddress -AddressFamily IPv4 -IPAddress $Address -AddressState Preferred
            if (@($ip).Count -ne 1 -or $ip.PrefixLength -lt 1) { throw 'Select a single active LAN address.' }
            $bytes = ([ipaddress]$Address).GetAddressBytes()
            for ($i = 0; $i -lt 4; $i++) {
                $bits = [Math]::Min(8,[Math]::Max(0,([int]$ip.PrefixLength - 8*$i)))
                $bytes[$i] = $bytes[$i] -band (255 -shl (8-$bits))
            }
            if ($Subnet -ne "$($bytes -join '.')/$($ip.PrefixLength)") { throw 'The network has changed.' }
            $common = @{ Group=$group; Direction='Inbound'; Action='Allow'; Profile='Any'
                         LocalAddress=$Address; RemoteAddress=$Subnet; InterfaceAlias=$ip.InterfaceAlias }
            $tcp = if ($Web) { '5921','8094' } else { '5921' }
            New-NetFirewallRule @common -Name "$Project-LAN-UDP" -DisplayName "$group UDP" -Protocol UDP -LocalPort 5919 | Out-Null
            New-NetFirewallRule @common -Name "$Project-LAN-TCP" -DisplayName "$group TCP" -Protocol TCP -LocalPort $tcp | Out-Null
        }
        exit 0
    } catch {
        Clear-AtlasRules
        exit 1
    }
}

$marker = Join-Path $PWD 'lan.txt'
function Set-AtlasRules([string]$mode) {
    $arguments = "-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File ""$PSCommandPath"" -Action $mode -Project $Project -Address $Address -Subnet $Subnet"
    if ($Web) { $arguments += ' -Web' }
    $proc = Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
    if ($proc.ExitCode -ne 0) { throw 'Windows Firewall update failed. Check the adapter and retry Stop to clear rules.' }
}
function Close-AtlasLan {
    if (Test-Path -LiteralPath $marker) {
        Write-Output 'Removing project LAN firewall rules. Approve the Windows prompt.'
        Set-AtlasRules Clear
        Remove-Item -LiteralPath $marker
    }
}
$compose = @('compose','-p',$Project,'-f','compose.yaml')
if ($Action -eq 'Stop') {
    try {
        & docker @compose down --remove-orphans --volumes
        if ($LASTEXITCODE) { throw 'Compose stop failed.' }
    } finally { Close-AtlasLan }
    exit 0
}
if ($Address -eq '127.0.0.1') { Close-AtlasLan }
else {
    Write-Output "Opening project LAN rules on $Address for $Subnet. Approve the Windows prompt."
    # Track cleanup even if the parent process is interrupted.
    if (!(Test-Path -LiteralPath $marker)) { Set-Content -LiteralPath $marker -Value 'pending' -Encoding ascii }
    Set-AtlasRules Rules
    Set-Content -LiteralPath $marker -Value $Address -Encoding ascii
}
try {
    & docker @compose up -d --build --force-recreate --remove-orphans --wait --wait-timeout 100
    if ($LASTEXITCODE) { throw 'Compose startup failed.' }
} catch {
    if (Test-Path -LiteralPath $marker) {
        try { & docker @compose down --remove-orphans } finally { Close-AtlasLan }
    }
    throw
}
