param([string]$Game = $env:SPT_GAME)
$ErrorActionPreference='Stop'
if ([string]::IsNullOrWhiteSpace($Game)) {
    throw 'Pass -Game with the SPT folder containing EscapeFromTarkov.exe or set SPT_GAME.'
}
$Game = (Resolve-Path -LiteralPath $Game).Path
$built=Join-Path $PSScriptRoot 'dist\RaidReplay.dll'
$installed=Join-Path $Game 'BepInEx\plugins\RaidReplay\RaidReplay.dll'
$log=Join-Path $Game 'BepInEx\LogOutput.log'
if(!(Test-Path -LiteralPath $installed)){ Write-Output 'В этой установке нет Raid Replay'; return }
$version=[Reflection.AssemblyName]::GetAssemblyName($installed).Version
Write-Output "Raid Replay $version • $installed"
if((Test-Path -LiteralPath $built) -and (Get-FileHash $built).Hash -eq (Get-FileHash $installed).Hash) {
    Write-Output 'DLL совпадает с локальной сборкой'
} else { Write-Warning 'Установленная DLL отличается от dist или dist отсутствует' }
if(!(Test-Path -LiteralPath $log) -or (Get-Item $log).LastWriteTimeUtc -lt (Get-Item $installed).LastWriteTimeUtc) {
    Write-Output 'После установки этой DLL ещё нет нового журнала клиента'
    return
}
$lines=@(Get-Content -Encoding utf8 -LiteralPath $log | Where-Object {$_ -match 'Raid ?Replay|ReplayLoop'})
if(!$lines.Count){Write-Warning 'В журнале нет строк Raid Replay'; return}
$lines | Select-Object -Last 60
if(!($lines -match 'Готов к записи SPT 5')){Write-Warning 'Запуск записи не подтверждён'}
if(!($lines -match 'Записано •')){Write-Output 'В этом журнале ещё нет завершённой записи'}
if(!($lines -match 'Загружена локация EFT')){Write-Output 'В этом журнале ещё нет подтверждения загрузки локации'}

