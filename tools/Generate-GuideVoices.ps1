# Voz guia de la practica guiada en el visor: sintesis local de Windows (Windows.Media.SpeechSynthesis, voz Microsoft Sabina).
# Lee Assets/_Project/Resources/Guide/GuideSteps.json (titulo + texto de visor de cada paso), genera un WAV por paso en
# Assets/_Project/Resources/Audio/Guide/ y escribe el manifiesto GuideVoices.json con la transcripcion exacta.
# El juego solo reproduce un clip si la transcripcion del manifiesto coincide con el texto actual del paso.
# No introduce contenido clinico: el texto es el del paso, en revision del cliente (CLIENT_REVIEW).
param([switch]$Force, [string]$PatientName = 'Daniel')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$resources = Join-Path $projectRoot 'Assets/_Project/Resources'
$source = Get-Content -Raw -Encoding UTF8 (Join-Path $resources 'Guide/GuideSteps.json') | ConvertFrom-Json
$out = Join-Path $resources 'Audio/Guide'
New-Item -ItemType Directory -Force $out | Out-Null
$manifestPath = Join-Path $out 'GuideVoices.json'

$lines = New-Object System.Collections.Generic.List[object]
foreach ($step in $source.steps) {
    $title = ([string]$step.title).Replace('{p}', $PatientName)
    $text = ($title.TrimEnd('.') + '. ' + ([string]$step.vr).Replace('{p}', $PatientName)).Trim()
    $lines.Add([pscustomobject]@{ id = $step.id; text = $text; resource = 'Audio/Guide/' + $step.id; voice = 'Microsoft Sabina' })
}

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.DataReader, Windows.Storage.Streams, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($operation, [Type]$type) { $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation)); if (-not $task.Wait(60000)) { throw 'La sintesis supero 60 s.' }; $task.Result }
$synth = New-Object Windows.Media.SpeechSynthesis.SpeechSynthesizer
$voice = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices | Where-Object { $_.DisplayName -eq 'Microsoft Sabina' } | Select-Object -First 1
if ($null -eq $voice) { throw 'Voz no instalada: Microsoft Sabina' }
$synth.Voice = $voice

# Un clip solo se regenera si falta, si se pide -Force o si cambio la transcripcion respecto al manifiesto anterior.
$previous = @{}
if (Test-Path -LiteralPath $manifestPath) { foreach ($old in (Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json).lines) { $previous[$old.id] = $old.text } }
$generated = 0
foreach ($line in $lines) {
    $file = Join-Path $resources ($line.resource + '.wav')
    $stale = -not $previous.ContainsKey($line.id) -or $previous[$line.id] -cne $line.text
    if (!(Test-Path -LiteralPath $file) -or $Force -or $stale) {
        $escaped = [System.Security.SecurityElement]::Escape($line.text)
        $ssml = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='$($voice.Language)'><prosody rate='-2%' volume='95'>$escaped</prosody></speak>"
        $stream = Await ($synth.SynthesizeSsmlToStreamAsync($ssml)) ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])
        $reader = New-Object Windows.Storage.Streams.DataReader($stream.GetInputStreamAt(0))
        $size = [uint32]$stream.Size
        Await ($reader.LoadAsync($size)) ([uint32]) | Out-Null
        $bytes = New-Object byte[] $size
        $reader.ReadBytes($bytes)
        [IO.File]::WriteAllBytes($file, $bytes)
        $generated++
    }
    if (!(Test-Path -LiteralPath ($file + '.meta'))) {
        $guid = [guid]::NewGuid().ToString('N')
        $metadata = @"
fileFormatVersion: 2
guid: $guid
AudioImporter:
  externalObjects: {}
  serializedVersion: 8
  defaultSettings:
    serializedVersion: 2
    loadType: 1
    sampleRateSetting: 1
    sampleRateOverride: 22050
    compressionFormat: 1
    quality: 0.65
    conversionMode: 0
    preloadAudioData: 0
  platformSettingOverrides: {}
  forceToMono: 1
  normalize: 1
  loadInBackground: 0
  ambisonic: 0
  3D: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        [IO.File]::WriteAllText($file + '.meta', $metadata.TrimEnd() + "`n", (New-Object Text.UTF8Encoding($false)))
    }
}
$manifest = [pscustomobject]@{ note = 'Voz sintetica en espanol generada en local con Windows SpeechSynthesis (Microsoft Sabina). La transcripcion es titulo + texto de visor de Resources/Guide/GuideSteps.json; el juego solo reproduce un clip si coincide exactamente.'; lines = $lines.ToArray() }
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
Write-Output ('GUIDE_VOICES_OK clips={0} regenerados={1}' -f $lines.Count, $generated)
