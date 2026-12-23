using System.Diagnostics;
using System.Net.Sockets;

namespace PrintShare;

/// <summary>
/// Drukowanie: dokument → PDF (LibreOffice) → PCL XL (Ghostscript, pxlmono) → surowy strumień na port 9100 drukarki.
/// Zadania są serializowane, bo drukarka i profil LibreOffice obsługują jedno naraz.
/// </summary>
public sealed class PrintService
{
    private readonly AppSettings _settings;
    private readonly FileStore _files;
    private readonly ILogger<PrintService> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public PrintService(AppSettings settings, FileStore files, ILogger<PrintService> log)
    {
        _settings = settings;
        _files = files;
        _log = log;
    }

    public async Task<bool> IsPrinterReachableAsync(CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await tcp.ConnectAsync(_settings.PrinterHost, _settings.PrinterPort, cts.Token);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task PrintAsync(StoredFile file, int copies, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        var work = Path.Combine(_files.RootDir, "work", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var pdf = await EnsurePdfAsync(file, work, ct);

            var pxl = Path.Combine(work, "job.pxl");
            await RunAsync("gs",
                ["-q", "-dNOPAUSE", "-dBATCH", "-dSAFER", "-sDEVICE=pxlmono", "-r600",
                 $"-sOutputFile={pxl}", pdf],
                TimeSpan.FromMinutes(3), ct);

            var data = await File.ReadAllBytesAsync(pxl, ct);
            if (data.Length == 0)
                throw new InvalidOperationException("Nie udało się przygotować danych do druku.");

            // Każda kopia to osobne, kompletne zadanie, więc nie ma ryzyka sklejenia sesji PCL XL.
            for (var i = 0; i < copies; i++)
                await SendToPrinterAsync(data, ct);

            _log.LogInformation("Wydrukowano {Name} w {Copies} kopii", file.OriginalName, copies);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            _gate.Release();
        }
    }

    private async Task<string> EnsurePdfAsync(StoredFile file, string work, CancellationToken ct)
    {
        var source = _files.PathOf(file);
        if (file.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return source;

        var input = Path.Combine(work, "input" + file.Extension.ToLowerInvariant());
        File.Copy(source, input);

        var profile = Path.Combine(_files.RootDir, "lo-profile");
        await RunAsync("soffice",
            [$"-env:UserInstallation=file://{profile}", "--headless", "--norestore",
             "--convert-to", "pdf", "--outdir", work, input],
            TimeSpan.FromMinutes(3), ct);

        var pdf = Path.Combine(work, "input.pdf");
        if (!File.Exists(pdf))
            throw new InvalidOperationException("Konwersja dokumentu do PDF nie powiodła się.");
        return pdf;
    }

    private async Task SendToPrinterAsync(byte[] data, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(10));
            await tcp.ConnectAsync(_settings.PrinterHost, _settings.PrinterPort, connectCts.Token);
        }

        using var stream = tcp.GetStream();
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task RunAsync(string exe, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Nie można uruchomić: {exe}");

        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"{exe} przekroczył limit czasu.");
        }

        if (process.ExitCode != 0)
        {
            var err = (await stderr).Trim();
            _ = await stdout;
            throw new InvalidOperationException(
                $"{exe} zakończył się błędem ({process.ExitCode}): {(err.Length > 300 ? err[..300] : err)}");
        }
    }
}
