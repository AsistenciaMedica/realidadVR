# Compilacion rapida en modo batch (sin construir): devuelve los errores CS del log.
param([string]$Log = "$PSScriptRoot\..\TestResults\compile-check.log")
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.23f1\Editor\Unity.exe'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$p = Start-Process -FilePath $unity -ArgumentList @('-batchmode','-quit','-projectPath',('"'+$root+'"'),'-logFile',('"'+$Log+'"')) -Wait -PassThru -WindowStyle Hidden
Select-String -LiteralPath $Log -Pattern 'error CS' | ForEach-Object { $_.Line } | Sort-Object -Unique
"exit=" + $p.ExitCode
