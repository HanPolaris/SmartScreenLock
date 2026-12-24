using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Platform.Startup;

public sealed class StartupService : IStartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "SmartScreenLock";
    private const string TaskName = "SmartScreenLock_AutoStart";
    private static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("无法定位应用程序");

    public bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public void RestartElevated()
    {
        using var process = Process.Start(new ProcessStartInfo(Executable)
        {
            UseShellExecute = true, Verb = "runas", Arguments = "--restart"
        }) ?? throw new InvalidOperationException("无法启动管理员实例");
    }

    internal static ProcessStartInfo TaskCommand(bool create, string command)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        string[] args = create
            ? ["/create", "/tn", TaskName, "/tr", command, "/sc", "onlogon", "/rl", "highest", "/f"]
            : ["/delete", "/tn", TaskName, "/f"];
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    public async Task ConfigureAsync(bool enabled, bool elevated, bool wasElevated, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var command = $"\"{Executable}\" --minimized";
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (elevated != wasElevated)
        {
            using var task = Process.Start(TaskCommand(elevated, command))
                ?? throw new InvalidOperationException("无法启动任务计划程序");
            // Once approved, finish the transition even if the settings page closes.
            await task.WaitForExitAsync(CancellationToken.None);
            if (task.ExitCode != 0) throw new InvalidOperationException($"计划任务操作失败，退出码 {task.ExitCode}");
        }
        if (enabled && !elevated) key.SetValue(Name, command, RegistryValueKind.String);
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
