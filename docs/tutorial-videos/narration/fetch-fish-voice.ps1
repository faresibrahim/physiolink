<#
    Downloads narration made with Fish Audio and puts it where the capture and the builder read it,
    in the same layout make-draft-voice.ps1 writes.

    Fish makes each line (text_to_speech, with the line's text from narration/<video>.json) and returns
    a link per line. Put those links in narration/fish/<video>.json as { "<line id>": "<audio_url>" },
    then:
        powershell -File docs/tutorial-videos/narration/fetch-fish-voice.ps1 v01-getting-started

    Writes docs/tutorial-videos/out/narration/<video>/<line id>.wav (48 kHz mono, 16-bit) and lines.json
    (id, text, file, duration in seconds). Needs ffmpeg and ffprobe.
#>
param(
    [Parameter(Mandatory = $true, Position = 0)] [string]$Video,
    [string]$Voice = 'Fish Audio'
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$narration = [IO.File]::ReadAllText((Join-Path $here "$Video.json"), [Text.Encoding]::UTF8) | ConvertFrom-Json
$links = [IO.File]::ReadAllText((Join-Path $here "fish\$Video.json"), [Text.Encoding]::UTF8) | ConvertFrom-Json
$outDir = Join-Path $here "..\out\narration\$Video"
New-Item -ItemType Directory -Force $outDir | Out-Null
$outDir = (Resolve-Path $outDir).Path

$lines = @()
foreach ($line in $narration.lines) {
    $url = $links.($line.id)
    if (-not $url) { throw "No Fish link for line '$($line.id)' in fish\$Video.json" }
    $mp3 = Join-Path $outDir "$($line.id).mp3"
    $wav = Join-Path $outDir "$($line.id).wav"
    Invoke-WebRequest -Uri $url -OutFile $mp3 -UseBasicParsing
    # Fish's voice comes out quiet (about -25 LUFS); +8 dB with a limiter brings it near -19 LUFS,
    # which sits a clear step above the music bed in the finished mix.
    & ffmpeg -hide_banner -loglevel error -y -i $mp3 -af "volume=8dB,alimiter=limit=0.89:level=disabled" -ar 48000 -ac 1 -c:a pcm_s16le $wav
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed on $($line.id)" }
    Remove-Item $mp3
    $duration = [math]::Round(((Get-Item $wav).Length - 44) / 96000, 3)
    $lines += [pscustomobject]@{ id = $line.id; text = $line.text; file = "$($line.id).wav"; duration = $duration }
    Write-Output ('{0,-14} {1,5:N2} s' -f $line.id, $duration)
}

$json = @{ video = $Video; voice = $Voice; draft = $false; lines = $lines } | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $outDir 'lines.json'), $json, (New-Object Text.UTF8Encoding($false)))
