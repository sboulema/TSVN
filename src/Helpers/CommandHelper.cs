using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Shell;
using Microsoft.Win32;
using System.Diagnostics;

namespace TSVN.Helpers;

public class CommandHelper(
    VisualStudioExtensibility extensibility,
    FileHelper fileHelper)
{
    private const string DEFAULT_PROC_PATH = @"C:\Program Files\TortoiseSVN\bin\TortoiseProc.exe";
    private readonly string _tortoiseProcPath = GetTortoiseSvnProc();

    public async Task RunTortoiseSvnCommand(IClientContext clientContext,
        string command, string args = "",
        bool isFileCommand = false,
        CancellationToken cancellationToken = default)
    {
        string? path;

        if (isFileCommand)
        {
            path = await FileHelper.GetPath(clientContext, cancellationToken);
        }
        else
        {
            path = await fileHelper.GetRepositoryRoot(clientContext, cancellationToken: cancellationToken);
        }

        await RunTortoiseSvnCommand(path, command, args, cancellationToken);
    }

    public async Task RunTortoiseSvnCommand(string path,
        string command, string args = "",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var options = await OptionsHelper.GetOptions(extensibility, cancellationToken);
        var closeOnEnd = options.CloseOnEnd ? 1 : 0;

        await StartProcess(
            _tortoiseProcPath,
            $"/command:{command} /path:\"{path}\" {args} /closeonend:{closeOnEnd}",
            cancellationToken);
    }

    /// <summary>
    /// Runs <c>svn.exe</c> directly, without a console window and without going through <c>cmd.exe</c>,
    /// so that paths with spaces are passed correctly.
    /// </summary>
    /// <param name="arguments">The command line arguments. Each one is quoted as needed.</param>
    /// <returns>The exit code, standard output and standard error of the process.</returns>
    public async Task<(int ExitCode, string Output, string Error)> RunSvn(CancellationToken cancellationToken, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _tortoiseProcPath.Replace("TortoiseProc.exe", "svn.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        arguments.ToList().ForEach(startInfo.ArgumentList.Add);

        using var proc = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Unable to start svn.exe");

        // Read both streams concurrently so neither can fill up and block the process
        var errorTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        var output = await proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = await errorTask;

        await proc.WaitForExitAsync(cancellationToken);

        return (proc.ExitCode, output, error);
    }

    public async Task StartProcess(string application, string args, CancellationToken cancellationToken)
    {
        try
        {
            Process.Start(application, args);
        }
        catch (Exception)
        {
            await extensibility.Shell()
                .ShowPromptAsync("TortoiseSVN not found. Did you install TortoiseSVN?",
                     PromptOptions.OK, cancellationToken);
        }
    }

    private static string GetTortoiseSvnProc()
    {
        var path = GetRegKeyValue();

        return !string.IsNullOrEmpty(path)
            ? path : DEFAULT_PROC_PATH;
    }

    private static string GetRegKeyValue()
    {
        var localMachineKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);

        return localMachineKey
            .OpenSubKey(@"SOFTWARE\TortoiseSVN")
            ?.GetValue("ProcPath", DEFAULT_PROC_PATH)
            ?.ToString() ?? string.Empty;
    }
}
