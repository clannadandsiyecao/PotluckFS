using System.Diagnostics;
using System.Text;

namespace PotluckFS.Windows;

public sealed record RobocopyResult(int ExitCode, bool Success, string LogPath, string Output);

public static class RobocopyService
{
    public static RobocopyResult CopyDirectory(string source, string destination, string logPath, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        var psi = new ProcessStartInfo
        {
            FileName = "robocopy.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[]
        {
            source,
            destination,
            "/E", "/COPY:DAT", "/DCOPY:DAT", "/R:2", "/W:2", "/MT:8", "/NP", "/NFL", "/NDL", "/NJH", "/NJS",
            "/LOG:" + logPath
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        try
        {
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var registration = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            });
            process.WaitForExit();
            ct.ThrowIfCancellationRequested();
            var exit = process.ExitCode;
            return new RobocopyResult(exit, exit <= 7, logPath, output.ToString());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new RobocopyResult(-1, false, logPath, ex.Message);
        }
    }
}