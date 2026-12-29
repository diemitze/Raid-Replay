param([string]$Game = $env:SPT_GAME, [switch]$Test, [switch]$Install)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Game)) {
    throw 'Pass -Game with the SPT folder containing EscapeFromTarkov.exe or set SPT_GAME.'
}
$Game = (Resolve-Path -LiteralPath $Game).Path
$core = Join-Path $Game 'BepInEx\plugins\sptushonka\SPTushonka.Core.dll'
if (!(Test-Path "$Game\BepInEx\interop\Assembly-CSharp.dll") -or
    !(Test-Path -LiteralPath $core) -or
    (Get-Item "$Game\EscapeFromTarkov.exe").VersionInfo.FileVersion -notmatch '\.48982$'){
    throw 'Нужна установка SPT 5.0.1 (48982) после первого запуска.'
}
Write-Output "Сборка Raid Replay для SPT $((Get-Item -LiteralPath $core).VersionInfo.FileVersion) • EFT 48982"
$dll = "$PSScriptRoot\dist\RaidReplay.dll"
$previousTelemetry=$env:DOTNET_CLI_TELEMETRY_OPTOUT
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    & dotnet build --disable-build-servers "$PSScriptRoot\RaidReplay.csproj" -c Release "-p:Game=$Game" --nologo -v:q
    if ($LASTEXITCODE) {throw 'Ошибка сборки Raid Replay'}
}
finally { $env:DOTNET_CLI_TELEMETRY_OPTOUT=$previousTelemetry }
if ($Test -or $Install) {
    & "$PSScriptRoot\tests\Run.ps1" -Game $Game -Dll $dll
}
if ($Install) {
    $target = Join-Path $Game 'BepInEx\plugins\RaidReplay'
    if (Get-Process -Name EscapeFromTarkov -ErrorAction SilentlyContinue) {throw 'Сначала закройте игру.'}
    if ((Test-Path -LiteralPath $target) -and ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Ссылка вместо каталога плагина'
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    if ((Test-Path "$target\RaidReplay.dll") -and ((Get-Item "$target\RaidReplay.dll").Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Ссылка вместо DLL'
    }
    Copy-Item -LiteralPath $dll -Destination $target -Force
    if ((Get-FileHash $dll).Hash -ne (Get-FileHash "$target\RaidReplay.dll").Hash) {throw 'Ошибка установки'}
    Write-Output "Installed $target\RaidReplay.dll"
}
Get-FileHash -LiteralPath $dll
