using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace InkCompanion;

internal static class Integration
{
    private static ProcessStartInfo Start(string file) => new(file) {
        UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
        RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
    };

    public static async Task<string> Git(string path, params string[] args)
    {
        if (!Directory.Exists(path)) throw new IOException("请选择有效的本地 Git 目录。");
        var info = Start("git.exe");
        info.WorkingDirectory = path;
        foreach (string arg in args) info.ArgumentList.Add(arg);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var proc = Process.Start(info)!;
        var text = proc.StandardOutput.ReadToEndAsync();
        var error = proc.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { proc.Kill(true); throw new IOException("Git 查询超时。"); }
        if (proc.ExitCode != 0) throw new IOException("Git 查询失败，请检查仓库是否有提交并已设置 user.email。 " + (await error).Trim());
        return (await text).Trim();
    }

    public static async Task<string[]> Today(string path, DateTime now)
    {
        var email = await Git(path, "config", "--get", "user.email");
        if (email.Length == 0) throw new IOException("未设置 Git user.email");
        var since = new DateTimeOffset(now.Date).ToUnixTimeSeconds();
        var until = new DateTimeOffset(now.Date.AddDays(1)).ToUnixTimeSeconds() - 1;
        var log = await Git(path, "log", "--no-merges", "--since=@" + since, "--until=@" + until, "--format=%H%x09%ce", "HEAD");
        return log.Split('\n').Select(s => s.Trim().Split('\t')).Where(p => p.Length == 2 &&
            string.Equals(email, p[1], StringComparison.OrdinalIgnoreCase)).Select(p => p[0]).Distinct().ToArray();
    }

    public static async Task<string> Ble(string id, string? binding, byte[]? data, Action<string> report)
    {
        if (!Regex.IsMatch(id, "^[A-Fa-f0-9]{4}$")) throw new ArgumentException("请输入蓝牙设备名最后 4 位十六进制 ID。");
        if (data != null && string.IsNullOrEmpty(binding)) throw new IOException("请先绑定设备。");
        var info = Start(Path.Combine(AppContext.BaseDirectory, "InkBle.exe"));
        info.ArgumentList.Add(id);
        info.RedirectStandardInput = true;
        if (data != null) info.ArgumentList.Add(binding!);
        using var proc = Process.Start(info)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(data == null ? 45 : 300));
        var ct = timeout.Token;
        string? device = null;
        string last = "";
        var error = proc.StandardError.ReadToEndAsync();
        try
        {
            if (data != null) await proc.StandardInput.BaseStream.WriteAsync(data, ct);
            proc.StandardInput.Close();
            while (await proc.StandardOutput.ReadLineAsync(ct) is { } s)
            {
                last = s;
                if (s.StartsWith("DEVICE ")) device = s[7..];
                else report(s);
            }
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0 || device == null || (data != null && last != "REFRESH"))
                throw new IOException(last.StartsWith("ERROR ") ? last[6..] : "蓝牙连接中断。 " + (await error).Trim());
            return device;
        }
        catch (OperationCanceledException) { throw new IOException("蓝牙超时，未确认刷新。"); }
        finally { if (!proc.HasExited) proc.Kill(true); }
    }
}
