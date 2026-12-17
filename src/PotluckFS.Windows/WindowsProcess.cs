using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace PotluckFS.Windows;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;
    public string Combined => string.IsNullOrWhiteSpace(StdErr) ? StdOut : (string.IsNullOrWhiteSpace(StdOut) ? StdErr : StdOut + Environment.NewLine + StdErr);
}

public static class WindowsProcess
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string CurrentUserAccount()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.Name;
        }
        catch
        {
            return Environment.UserName;
        }
    }

    public static string CurrentUserDisplayName() => Environment.UserName;

    public static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    public static CommandResult Run(string fileName, IEnumerable<string> arguments, int timeoutMs = 120000, string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        foreach (var arg in arguments) psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                return new CommandResult(-1, stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty, "命令执行超时。");
            }
            process.WaitForExit();
            return new CommandResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
        }
        catch (Exception ex)
        {
            return new CommandResult(-1, string.Empty, ex.Message);
        }
    }

    public static CommandResult RunPowerShell(string script, int timeoutMs = 120000)
    {
        // Windows PowerShell 5.1 从 stdin 读取脚本时按控制台代码页解码，中文会乱码；
        // 改为 UTF-16LE + Base64 的 -EncodedCommand，并强制子进程用 UTF-8 输出，保证中文判断与报错可读。
        var prelude = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n$OutputEncoding = [System.Text.Encoding]::UTF8\n$ProgressPreference = 'SilentlyContinue'\n";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(prelude + script));
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                return new CommandResult(-1, stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty, "PowerShell 执行超时。");
            }
            process.WaitForExit();
            return new CommandResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
        }
        catch (Exception ex)
        {
            return new CommandResult(-1, string.Empty, ex.Message);
        }
    }
}