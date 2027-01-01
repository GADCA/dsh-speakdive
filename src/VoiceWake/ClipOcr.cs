using System.Diagnostics;
using System.Text;

namespace VoiceWake;

/// <summary>
/// Windows PowerShell 5.1 supplies the in-box WinRT projections. A fixed worker
/// receives only the file bytes over stdin. Paths, image contents
/// and OCR results never enter the command line, a temporary file or the log.
/// </summary>
internal static class ClipOcr
{
    private const string Worker = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
        $null = [Windows.Data.Pdf.PdfDocument, Windows.Foundation, ContentType=WindowsRuntime]
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
        if (!$engine) { exit 20 }
        $method = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
            $_.GetGenericArguments().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -like 'IAsyncOperation?1'
        } | Select-Object -First 1
        $actionMethod = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and !$_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'
        } | Select-Object -First 1
        function Receive-Result($operation, [type]$type) {
            $task = $method.MakeGenericMethod($type).Invoke($null, @($operation))
            $task.GetAwaiter().GetResult()
        }
        $result = [Text.StringBuilder]::new()
        function Read-PageText($stream) {
            $stream.Seek(0)
            $decoder = Receive-Result ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
            $side = [Math]::Min(10000, [int][Windows.Media.Ocr.OcrEngine]::MaxImageDimension)
            if ($decoder.PixelWidth -gt $side -or $decoder.PixelHeight -gt $side -or
                [long]$decoder.PixelWidth * $decoder.PixelHeight -gt 20000000) { exit 21 }
            $bitmap = Receive-Result ($decoder.GetSoftwareBitmapAsync(
                [Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8,
                [Windows.Graphics.Imaging.BitmapAlphaMode]::Ignore)) ([Windows.Graphics.Imaging.SoftwareBitmap])
            try {
                $pageText = Receive-Result ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
                foreach ($line in $pageText.Lines) {
                    [void]$result.AppendLine($line.Text)
                    if ($result.Length -gt 66000) { exit 22 }
                }
            } finally { $bitmap.Dispose() }
        }
        $pipe = [Console]::OpenStandardInput()
        $buffer = [IO.MemoryStream]::new()
        $pipe.CopyTo($buffer)
        $buffer.Position = 0
        $source = [IO.WindowsRuntimeStreamExtensions]::AsRandomAccessStream($buffer)
        if ($isPdf -eq 1) {
            try {
                $pdf = Receive-Result ([Windows.Data.Pdf.PdfDocument]::LoadFromStreamAsync($source)) ([Windows.Data.Pdf.PdfDocument])
                if ($pdf.PageCount -gt 24) { exit 23 }
                for ($i=0; $i -lt $pdf.PageCount; $i++) {
                    $page = $pdf.GetPage($i)
                    $render = [Windows.Storage.Streams.InMemoryRandomAccessStream]::new()
                    try {
                        $options = [Windows.Data.Pdf.PdfPageRenderOptions]::new()
                        # Render ordinary sheets at 2x their logical size and bound both tiny and oversized pages.
                        $longSide = [Math]::Max($page.Size.Width, $page.Size.Height)
                        $pixels = [Math]::Min(2400, [Math]::Max(1600, [int]($longSide * 2)))
                        if ($page.Size.Width -ge $page.Size.Height) { $options.DestinationWidth = $pixels }
                        else { $options.DestinationHeight = $pixels }
                        $action = $page.RenderToStreamAsync($render, $options)
                        [void]$actionMethod.Invoke($null, @($action)).GetAwaiter().GetResult()
                        Read-PageText $render
                        [void]$result.AppendLine()
                    } finally { $render.Dispose(); $page.Dispose() }
                }
            } catch { exit 24 }
        } else {
            try { Read-PageText $source } catch { exit 25 }
        }
        [Console]::Write($result.ToString())
        """;

    internal static async Task<string> ReadAsync(byte[] bytes, bool pdf, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
            "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false)
        };
        string command = (pdf ? "$isPdf=1\n" : "$isPdf=0\n") + Worker;
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Mta", "-Command", command })
            start.ArgumentList.Add(arg);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(pdf ? 90 : 25));
        using var worker = new Process { StartInfo = start };
        const string unavailable = "无法启动本机文字识别，请检查 Windows PowerShell 和系统 OCR 语言包。";
        try { if (!worker.Start()) throw new InvalidOperationException(unavailable); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException(unavailable); }

        using var stop = timeout.Token.Register(() =>
        {
            try { worker.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var output = worker.StandardOutput.ReadToEndAsync();
        var error = worker.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            using var stdin = worker.StandardInput;
            await stdin.BaseStream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
        }
        catch (IOException) { /* Startup or cancellation may have closed the input pipe. Check the exit code. */ }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        await worker.WaitForExitAsync().ConfigureAwait(false);
        await error.ConfigureAwait(false);
        string text = (await output.ConfigureAwait(false)).Trim();
        ct.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested) throw new InvalidOperationException("文字识别超时，请缩小图片或减少 PDF 页数后重试。");
        if (worker.ExitCode != 0) throw new InvalidOperationException(worker.ExitCode switch
        {
            20 => "缺少本机 OCR 语言包，请在 Windows 语言设置中安装文字识别。",
            21 => "图片超过本机识别限制，请缩小至 2000 万像素以内，单边不超过 10000 像素。",
            22 => "识别出的文字太长，请分段导入。",
            23 => "PDF 一次最多识别 24 页，请拆分后重试。",
            24 => "无法识别 PDF，请检查文件是否加密或损坏。",
            25 => "无法识别图片，请换一张清晰的图片或检查 OCR 语言包。",
            _ => unavailable
        });
        if (text.Length == 0) throw new InvalidOperationException("没有识别出文字，请检查清晰度及 Windows 文字识别语言。");
        // Windows separates every OCR token with a space, including single Chinese characters.
        return System.Text.RegularExpressions.Regex.Replace(text, @"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])", "");
    }
}
