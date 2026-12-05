param([int]$WorkerId, [string]$ActiveProcessFile)

# نرصد الـWorker وعمليات FFmpeg التي سجلها بنفسه. العينات لا تشمل عمليات مشاريع أخرى.
while (Get-Process -Id $WorkerId -ErrorAction SilentlyContinue) {
    try {
        $file = [IO.File]::Open($ActiveProcessFile, 'Open', 'Read', 'ReadWrite')
        $reader = [IO.StreamReader]::new($file)
        try { $record = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $ownedIds = $record -split ' ' |
            Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ }
        $ids = @($WorkerId) + @($ownedIds)
        $processes = @(Get-Process -Id $ids -ErrorAction SilentlyContinue |
            Where-Object { $_.Id -eq $WorkerId -or $_.ProcessName -in @('ffmpeg','ffprobe') } |
            ForEach-Object {
                @{ id=$_.Id; name=$_.ProcessName; workingSetBytes=$_.WorkingSet64;
                   processPeakBytes=$_.PeakWorkingSet64; cpuSeconds=$_.CPU }
            })
        @{ timeMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds(); processes=$processes } |
            ConvertTo-Json -Compress -Depth 3
    } catch [System.IO.IOException] {
        # الـWorker قد يسجل انتهاء أو بدء عملية أثناء قراءة الملف.
    }
    Start-Sleep -Milliseconds 250
}
