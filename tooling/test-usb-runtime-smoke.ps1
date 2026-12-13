[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Port,
    [Parameter(Mandatory=$true)][string]$Output,
    [ValidateRange(65,3600)][int]$DurationSeconds=65,
    [ValidateSet('RuntimeSmoke','UartHardwareLoopback','GpioIrqLoopback','GpioBlink','SpiLoopback','SpiDmaLoopback','SpiDmaRecovery')][string]$Application='RuntimeSmoke',
    [string]$BoardId='olimex-rp2350-pico2-xl',
    [switch]$LiveLog
)
# Opens an existing CDC port at 115200 with DTR. Does not flash or reset devices.
$ErrorActionPreference='Stop'
$Output=[IO.Path]::GetFullPath($Output)
$repo=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if ($Output.StartsWith($repo+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $Output -eq $repo) { throw 'Evidence must stay outside checkout' }
if (Test-Path -LiteralPath "$Output/usb.log") { throw 'Use a fresh output directory to preserve previous evidence' }
if ($LiveLog -and (Test-Path -LiteralPath "$Output/usb-live.log")) { throw 'Use a fresh directory to preserve the partial live capture' }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$serial=[IO.Ports.SerialPort]::new($Port,115200,[IO.Ports.Parity]::None,8,[IO.Ports.StopBits]::One)
$serial.DtrEnable=$true
$serial.Handshake=[IO.Ports.Handshake]::None
$serial.ReadTimeout=300
$raw=[Text.StringBuilder]::new()
$records=[Collections.Generic.List[object]]::new()
$errors=[Collections.Generic.List[string]]::new()
$pending=''; $partialFirstLineSkipped=$false
$prefix=if ($Application -eq 'GpioBlink') { 'NilFramework GpioBlink board=' } else { 'NilFramework board=' }
if ($Application -eq 'SpiLoopback') { $prefix='NilFramework SpiLoopback board=' }
if ($Application -eq 'SpiDmaLoopback') { $prefix='NilFramework SpiDmaLoopback board=' }
if ($Application -eq 'SpiDmaRecovery') { $prefix='NilFramework SpiDmaRecovery iteration=' }
if ($Application -eq 'GpioIrqLoopback') { $prefix='NilFramework GpioIrqLoopback iteration=' }
if ($Application -eq 'UartHardwareLoopback') { $prefix='NilFramework UartHardwareLoopback iteration=' }
$started=[DateTime]::UtcNow
$timer=[Diagnostics.Stopwatch]::StartNew()
$progressAt=10
try {
    $serial.Open()
    while ($timer.Elapsed.TotalSeconds -lt $DurationSeconds) {
        $chunk=$serial.ReadExisting()
        if ($chunk) {
            if ($LiveLog) { [IO.File]::AppendAllText("$Output/usb-live.log",$chunk,[Text.UTF8Encoding]::new($false)) }
            [void]$raw.Append($chunk); $pending+=$chunk
            while (($newline=$pending.IndexOf("`n")) -ge 0) {
                $line=$pending.Substring(0,$newline).Trim(); $pending=$pending.Substring($newline+1)
                if (!$line) { continue }
                $knownPerf=$Application -eq 'SpiDmaRecovery' -and $line.StartsWith('NilFramework Perf ')
                if ($records.Count -eq 0 -and !$line.StartsWith($prefix) -and !$knownPerf -and !$partialFirstLineSkipped) { $partialFirstLineSkipped=$true; continue }
                $records.Add([PSCustomObject]@{seconds=$timer.Elapsed.TotalSeconds;utc=[DateTime]::UtcNow.ToString('o');line=$line})
                if ($records.Count -eq 1) { Write-Output $line }
            }
        }
        if ($timer.Elapsed.TotalSeconds -ge $progressAt) {
            Write-Output ("USB capture: {0}s, {1} complete lines" -f [int]$timer.Elapsed.TotalSeconds,$records.Count)
            $progressAt+=10
        }
        Start-Sleep -Milliseconds 50
    }
} catch { $errors.Add($_.Exception.Message) }
finally {
    if ($serial.IsOpen) { $serial.Close() }; $serial.Dispose()
    [IO.File]::WriteAllText("$Output/usb.log",$raw.ToString(),[Text.UTF8Encoding]::new($false))
}
if ($Application -in @('SpiDmaRecovery','GpioIrqLoopback','UartHardwareLoopback')) {
    [IO.File]::WriteAllText("$Output/timestamps.json",(ConvertTo-Json -InputObject $records.ToArray() -Depth 5),[Text.UTF8Encoding]::new($false))
    $capture=[ordered]@{startedUtc=$started.ToString('o');completedUtc=[DateTime]::UtcNow.ToString('o');durationSeconds=$timer.Elapsed.TotalSeconds;port=$Port;errors=$errors.ToArray()}
    [IO.File]::WriteAllText("$Output/capture-status.json",(ConvertTo-Json $capture -Depth 5),[Text.UTF8Encoding]::new($false))
    $analyzer=if ($Application -eq 'GpioIrqLoopback') { 'analyze-gpio-irq.py' } elseif ($Application -eq 'UartHardwareLoopback') { 'analyze-uart-loopback.py' } else { 'analyze-dma-recovery.py' }
    & python "$PSScriptRoot/$analyzer" --capture $Output
    if ($LASTEXITCODE -ne 0) { throw "$Application hardware validation failed; see saved evidence" }
    return
}
$pattern='^NilFramework board='+[regex]::Escape($BoardId)+' ABI=5 iteration=(\d+) checks=255/255 exception=0 stress=([01]) gc=PASS collections=(\d+) allocations=(\d+) reclaimed=(\d+) live=(\d+) PASS$'
if ($Application -eq 'GpioBlink') { $pattern='^NilFramework GpioBlink board='+[regex]::Escape($BoardId)+' iteration=(\d+) pin=25 led=(ON|OFF) read=([01]) output=1 sio=1 exception=0 gc=0 PASS$' }
if ($Application -eq 'SpiLoopback') { $pattern='^NilFramework SpiLoopback board='+[regex]::Escape($BoardId)+' iteration=(\d+) bus=0 hz=1000000 bytes=256 mismatches=0 exception=0 gc=0 PASS$' }
if ($Application -eq 'SpiDmaLoopback') { $pattern='^NilFramework SpiDmaLoopback board='+[regex]::Escape($BoardId)+' iteration=(\d+) bus=0 hz=1000000 bytes=1025 mismatches=0 pending=(\d+) dma_tx=1 dma_rx=1 pinned=2 pending_gc=(\d+) transferred=1025 released=1 stress=([01]) exception=0 gc=0 PASS$' }
$passed=[Collections.Generic.List[object]]::new()
$previous=$null; $normal=0; $stress=0; $maxGap=0.0
foreach ($record in $records) {
    if ($record.line -notmatch $pattern) { $errors.Add('Unexpected/failed line: '+$record.line); continue }
    $iteration=[long]$Matches[1]
    if ($Application -eq 'SpiDmaLoopback') {
        $mode=[int]$Matches[4]
        if ($mode -ne ($iteration -band 1) -or [long]$Matches[2] -le 0 -or [long]$Matches[3] -le 0) { $errors.Add('DMA pending/GC/stress evidence missing at '+$iteration) }
        $passed.Add([PSCustomObject]@{iteration=$iteration;bytes=1025;mismatches=0;pending=[long]$Matches[2];pendingGc=[long]$Matches[3];stress=$mode})
    } elseif ($Application -eq 'SpiLoopback') {
        $mode=[int]($iteration -band 1)
        $passed.Add([PSCustomObject]@{iteration=$iteration;bytes=256;mismatches=0})
    } elseif ($Application -eq 'GpioBlink') {
        $mode=[int]($Matches[2] -eq 'ON'); $actual=[int]$Matches[3]
        if ($mode -ne (1-($iteration -band 1)) -or $actual -ne $mode) { $errors.Add('GPIO25 LED state/readback mismatch at '+$iteration) }
        $passed.Add([PSCustomObject]@{iteration=$iteration;led=$Matches[2];read=$actual})
    } else {
        $mode=[int]$Matches[2]
        if ($mode -ne ($iteration -band 1)) { $errors.Add('GC mode did not alternate at '+$iteration) }
        if ([long]$Matches[3] -le 0 -or [long]$Matches[4] -le 0 -or [long]$Matches[5] -le 0) { $errors.Add('GC did not report allocation/collection/reclamation at '+$iteration) }
        $passed.Add([PSCustomObject]@{iteration=$iteration;stress=$mode;collections=[long]$Matches[3];allocations=[long]$Matches[4];reclaimed=[long]$Matches[5];live=[long]$Matches[6]})
    }
    if ($null -ne $previous) {
        if ($iteration -ne ($previous.iteration+1)) { $errors.Add('Iteration gap or reset at '+$iteration) }
        $maxGap=[Math]::Max($maxGap,$record.seconds-$previous.seconds)
    }
    $previous=[PSCustomObject]@{iteration=$iteration;seconds=$record.seconds}
    if ($mode) { $stress++ } else { $normal++ }
}
$span=0.0
if ($records.Count -ge 2) { $span=$records[$records.Count-1].seconds-$records[0].seconds }
if ($span -lt 60 -or $passed.Count -lt 60 -or !$normal -or !$stress) { $errors.Add('Need >=60 seconds of passing, consecutive output in both modes/states') }
if ($maxGap -gt 5) { $errors.Add('USB output gap exceeded 5 seconds') }
$report=[ordered]@{boardId=$BoardId;port=$Port;startedUtc=$started.ToString('o');completedUtc=[DateTime]::UtcNow.ToString('o');hardwareValidated=($errors.Count -eq 0);scope='C# runtime/GC smoke and USB CDC only; no GPIO/SPI/I2C/DMA';captureDurationSeconds=$timer.Elapsed.TotalSeconds;observedSpanSeconds=$span;completeLines=$records.Count;passingLines=$passed.Count;normalGcLines=$normal;stressGcLines=$stress;maxArrivalGapSeconds=$maxGap;partialFirstLineSkipped=$partialFirstLineSkipped;first=$null;last=$null;errors=$errors.ToArray()}
$report['application']=$Application
if ($Application -eq 'GpioBlink') {
    $report.scope='C# GPIO25 LED write and actual pad readback, output direction/SIO function, GC and USB; optical LED state not observed'
    $report.normalGcLines=$null; $report.stressGcLines=$null
    $report['onLines']=$stress; $report['offLines']=$normal
}
if ($Application -eq 'SpiLoopback') {
    $report.scope='C# SPI0 synchronous full-duplex through external MOSI7-to-MISO4 wire, byte comparison, GC and USB; no internal loopback or SDK doubles'
    $report.normalGcLines=$null; $report.stressGcLines=$null
    $report['spiBus']=0; $report['clockHz']=1000000; $report['verifiedBytes']=$passed.Count*256
}
if ($Application -eq 'SpiDmaLoopback') {
    $report.scope='C# Begin/Poll SPI0 external loopback; actual DMA BUSY/DREQ/FIFO observation in TX/RX, GC with two active buffer handles, normal/stress GC, release verification'
    $report['spiBus']=0; $report['clockHz']=1000000; $report['verifiedBytes']=$passed.Count*1025
    $report['pendingGcCollections']=[long](($passed | Measure-Object -Property pendingGc -Sum).Sum)
}
if ($passed.Count) { $report.first=$passed[0]; $report.last=$passed[$passed.Count-1] }
[IO.File]::WriteAllText("$Output/timestamps.json",(ConvertTo-Json -InputObject $records.ToArray() -Depth 5),[Text.UTF8Encoding]::new($false))
$json=ConvertTo-Json -InputObject $report -Depth 6
[IO.File]::WriteAllText("$Output/report.json",$json,[Text.UTF8Encoding]::new($false))
Write-Output $json
if ($errors.Count) { throw 'Hardware USB smoke failed; see saved report and raw log' }
