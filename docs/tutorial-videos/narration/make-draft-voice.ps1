<#
    Speaks a narration file with a Windows voice, as a DRAFT: it fixes the timing of the
    picture and the captions until a person records the real (Arabic and English) voice.
    Replacing a line's .wav later keeps everything else; re-shoot only if its length changes a lot.

    Usage (from the repo root, Windows PowerShell):
        powershell -File docs/tutorial-videos/narration/make-draft-voice.ps1 v01-getting-started

    Writes docs/tutorial-videos/out/narration/<video>/<line id>.wav and lines.json
    (id, text, file, duration in seconds), which capture.mjs and build-scene.js read.
#>
param(
    [Parameter(Mandatory = $true, Position = 0)] [string]$Video,
    [string]$Voice = 'Microsoft Zira Desktop',
    [int]$Rate = -1
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Speech

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = Join-Path $here "$Video.json"
$outDir = Join-Path $here "..\out\narration\$Video"
New-Item -ItemType Directory -Force $outDir | Out-Null
$outDir = (Resolve-Path $outDir).Path

$narration = [IO.File]::ReadAllText($source, [Text.Encoding]::UTF8) | ConvertFrom-Json
$synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
$synth.SelectVoice($Voice)
$synth.Rate = $Rate
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(48000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)

$lines = @()
foreach ($line in $narration.lines) {
    $file = Join-Path $outDir "$($line.id).wav"
    $synth.SetOutputToWaveFile($file, $format)
    $synth.Speak($line.text)
    $synth.SetOutputToNull()
    # The WAV header gives the length: data bytes / (48000 samples * 2 bytes).
    $bytes = (Get-Item $file).Length - 44
    $duration = [math]::Round($bytes / 96000, 3)
    $lines += [pscustomobject]@{ id = $line.id; text = $line.text; file = "$($line.id).wav"; duration = $duration }
    Write-Output ('{0,-14} {1,5:N2} s' -f $line.id, $duration)
}
$synth.Dispose()

$json = @{ video = $Video; voice = $Voice; draft = $true; lines = $lines } | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $outDir 'lines.json'), $json, (New-Object Text.UTF8Encoding($false)))
