// Copyright (c) DEMA Consulting
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.ComponentModel;
using System.Diagnostics;
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.AgentToolLauncher;

/// <summary>
///     Builds the <see cref="ProcessStartInfo"/> needed to launch an arbitrary agent tool command
///     string inside a detected (or user-overridden) shell, and isolates the actual process spawn
///     so it can be substituted in tests.
/// </summary>
/// <remarks>
///     Splitting <see cref="BuildProcessStartInfo"/> from <see cref="Launch"/> lets tests assert
///     on the constructed <see cref="ProcessStartInfo"/> (file name, arguments, working
///     directory) without ever spawning a real terminal process, per architecture.md's
///     testability requirements. Stateless and thread-safe.
/// </remarks>
internal static class AgentToolLauncher
{
    /// <summary>
    ///     Fully qualified logger category name used for this static class's diagnostics.
    /// </summary>
    /// <remarks>
    ///     A string category is used (rather than the generic <c>ILogger&lt;AgentToolLauncher&gt;</c>
    ///     pattern used by non-static classes like <c>GitClient</c>) because C# does not permit a
    ///     static class to be used as a generic type argument.
    /// </remarks>
    private const string LoggerCategoryName = "DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher";

    /// <summary>
    ///     Composes the command line that is run in the shell from the tool's command and the arguments
    ///     the user added for it.
    /// </summary>
    /// <remarks>
    ///     The arguments are user-authored and treated exactly like a custom command: appended after one
    ///     space and never quoted or escaped, so the shell interprets them by its own rules (in
    ///     PowerShell <c>$</c>, backticks and <c>;</c> are special; in cmd <c>&amp;</c>, <c>|</c>,
    ///     <c>^</c> and <c>%</c>). The result is still one script text for <see cref="BuildProcessStartInfo"/>, so a
    ///     command that begins with a quoted path keeps PowerShell's call operator. Arguments must be one
    ///     line: a carriage return, line feed, next line (U+0085), line separator (U+2028) or paragraph separator
    ///     (U+2029) would end the shell's command line and start another
    ///     command, so it is refused. Nothing is expanded: an environment variable referenced as
    ///     <c>$env:NAME</c>, <c>%NAME%</c> or <c>$NAME</c> stays a reference in the result (and in the log),
    ///     and only the shell puts in its value. Pure and thread-safe.
    /// </remarks>
    /// <param name="command">The tool's command, for example <c>copilot</c> or a custom command line.</param>
    /// <param name="arguments">The arguments to append; <see langword="null"/> or blank for none.</param>
    /// <returns>The trimmed command when there are no arguments; otherwise the trimmed command, one space
    ///     and the trimmed arguments.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="command"/> is null, empty, or
    ///     whitespace, or when <paramref name="arguments"/> contains a carriage return, line feed,
    ///     next line, line separator or paragraph separator.</exception>
    public static string ComposeCommandLine(string command, string? arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (arguments is not null && arguments.AsSpan().IndexOfAny("\r\n\u0085\u2028\u2029") >= 0)
        {
            throw new ArgumentException("The agent tool arguments must be one line.", nameof(arguments));
        }

        return string.IsNullOrWhiteSpace(arguments)
            ? command.Trim()
            : command.Trim() + " " + arguments.Trim();
    }

    /// <summary>
    ///     Builds a <see cref="ProcessStartInfo"/> that launches <paramref name="command"/> inside
    ///     <paramref name="shell"/>, in <paramref name="workingDirectory"/>.
    /// </summary>
    /// <param name="shell">The shell to launch the command in (from <see cref="ShellDetector"/>
    ///     or a user override).</param>
    /// <param name="command">The command line to run inside the shell, e.g. the configured agent
    ///     tool's invocation string.</param>
    /// <param name="workingDirectory">The directory the shell process starts in (the target
    ///     repo's root).</param>
    /// <param name="keepShellOpen">
    ///     <see langword="true"/> (the default) to keep the shell open after the command exits;
    ///     <see langword="false"/> to end the shell together with the command. Affects PowerShell
    ///     and cmd only; POSIX shells run the command via <c>-c</c> and exit either way.
    /// </param>
    /// <returns>
    ///     A <see cref="ProcessStartInfo"/> ready to pass to <see cref="Launch"/>. When
    ///     <paramref name="keepShellOpen"/> is <see langword="true"/> the shell is started with
    ///     <c>-NoExit</c> (PowerShell) or <c>/K</c> (cmd) so the window remains open for the user
    ///     to interact with the launched tool; when <see langword="false"/> PowerShell omits
    ///     <c>-NoExit</c> and cmd uses <c>/C</c>, so the shell ends with the command. cmd receives the
    ///     raw command line <c>/S /K "command"</c> (or <c>/S /C "command"</c>) in
    ///     <see cref="ProcessStartInfo.Arguments"/>, so the quotes inside the command reach it unchanged;
    ///     the other shells receive <see cref="ProcessStartInfo.ArgumentList"/>. POSIX shells
    ///     run the command via <c>-c</c>. For PowerShell, a command beginning with a quoted
    ///     executable path is prefixed with the call operator (<c>&amp;</c>) so that it is
    ///     executed rather than echoed.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="shell"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="command"/> or
    ///     <paramref name="workingDirectory"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="shell"/> has an
    ///     unrecognized <see cref="ShellKind"/> value.</exception>
    public static ProcessStartInfo BuildProcessStartInfo(
        DetectedShell shell, string command, string workingDirectory, bool keepShellOpen = true)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var startInfo = new ProcessStartInfo
        {
            FileName = shell.ExecutablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false
        };

        switch (shell.Kind)
        {
            case ShellKind.PowerShellCore:
            case ShellKind.WindowsPowerShell:
                // -NoExit (only when keepShellOpen) keeps the window open after the command
                // completes so the user can see errors and stay at a prompt; without it the shell
                // ends with the command. -NoLogo suppresses the PowerShell banner.
                startInfo.ArgumentList.Add("-NoLogo");
                if (keepShellOpen)
                {
                    startInfo.ArgumentList.Add("-NoExit");
                }

                startInfo.ArgumentList.Add("-Command");
                startInfo.ArgumentList.Add(ApplyPowerShellCallOperator(command));
                break;

            case ShellKind.Cmd:
                // /K keeps the cmd window open after the command completes (mirroring -NoExit);
                // /C runs the command and ends the shell. The command line is given raw rather than
                // through ArgumentList: .NET would escape each " as \", which cmd does not undo, so a
                // quoted argument would reach the tool as \"a b\" and a quoted program path would not
                // start. With /S cmd removes exactly the outer pair of quotes added here and runs the
                // rest as typed, whatever quotes the command itself holds.
                startInfo.Arguments = $"/S {(keepShellOpen ? "/K" : "/C")} \"{command}\"";
                break;

            case ShellKind.Posix:
                startInfo.ArgumentList.Add("-c");
                startInfo.ArgumentList.Add(command);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(shell), shell.Kind, "Unrecognized shell kind.");
        }

        return startInfo;
    }

    /// <summary>
    ///     Prefixes the PowerShell call operator (<c>&amp;</c>) to a command that begins with a
    ///     quoted executable path, so PowerShell invokes it instead of merely printing it.
    /// </summary>
    /// <param name="command">The command line to run inside PowerShell.</param>
    /// <returns>
    ///     <c>&amp; </c> followed by the command (with leading whitespace removed) when the
    ///     command starts with a <c>"</c> or <c>'</c> character; otherwise
    ///     <paramref name="command"/> unchanged. A command already starting with <c>&amp;</c>
    ///     (call operator) or <c>.</c> (dot-source operator) is also returned unchanged so it is
    ///     never double-prefixed.
    /// </returns>
    /// <remarks>
    ///     In PowerShell a leading quoted string is an expression whose value is echoed, not a
    ///     command, so <c>"C:\Program Files\Tool\tool.exe" --flag</c> would only be printed (and
    ///     the trailing arguments would be a parse error). cmd (<c>/K</c>, <c>/C</c>) and POSIX shells
    ///     (<c>-c</c>) execute such a command directly and therefore never go through this method.
    /// </remarks>
    private static string ApplyPowerShellCallOperator(string command)
    {
        var trimmed = command.TrimStart();
        return trimmed[0] is '"' or '\'' ? "& " + trimmed : command;
    }

    /// <summary>
    ///     Starts a process from a previously built <see cref="ProcessStartInfo"/>.
    /// </summary>
    /// <param name="startInfo">The process start information, typically from
    ///     <see cref="BuildProcessStartInfo"/>.</param>
    /// <param name="logger">
    ///     Logger for process-launch diagnostics, or <see langword="null"/> to fall back to
    ///     <see cref="AppLogging.Factory"/>. Instrumented for consistency with
    ///     <c>GitClient.RunGit</c> since this method spawns a real OS process and could
    ///     theoretically hit the same class of intermittent-launch-failure issue documented in
    ///     <c>.agent-logs/implementation-agentcontrol-v1-final-3e91c7.md</c>.
    /// </param>
    /// <returns>The started <see cref="Process"/>; the caller owns its lifetime.</returns>
    /// <remarks>
    ///     Isolated from <see cref="BuildProcessStartInfo"/> specifically so unit tests can verify
    ///     the constructed <see cref="ProcessStartInfo"/> without invoking this method (which
    ///     spawns a real OS process). The shell's file name and arguments (the composed command line,
    ///     as typed) are logged through a <see cref="SecretRedactingLogger"/>. Environment variables are
    ///     never expanded here: a secret the user references as <c>$env:NAME</c>, <c>%NAME%</c> or
    ///     <c>$NAME</c> is logged as that reference, and only the shell puts in its value.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="startInfo"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the process fails to start.</exception>
    public static Process Launch(ProcessStartInfo startInfo, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);

        // What is logged passes through the redacting wrapper, which removes key=value secrets and the
        // like. The shell's arguments are logged as typed: AgentControl never expands an environment
        // variable itself, so a secret referenced as $env:NAME, %NAME% or $NAME is logged as that
        // reference and only the shell, after this, puts in its value.
        var effectiveLogger = new SecretRedactingLogger(logger ?? AppLogging.Factory.CreateLogger(LoggerCategoryName));

        // Lazily computed so the text is built at most once per call, and only if some enabled log
        // statement (or the failure path) needs it. cmd receives a raw command line, the other shells
        // an argument list.
        var argumentsText = new Lazy<string>(() => string.IsNullOrEmpty(startInfo.Arguments)
            ? string.Join(' ', startInfo.ArgumentList)
            : startInfo.Arguments);

        if (effectiveLogger.IsEnabled(LogLevel.Debug))
        {
            effectiveLogger.LogDebug(
                "Starting shell process '{FileName}' with arguments '{Arguments}' in working directory '{WorkingDirectory}'",
                startInfo.FileName, argumentsText.Value, startInfo.WorkingDirectory);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var process = Process.Start(startInfo)
                           ?? throw new InvalidOperationException(
                               $"Failed to start shell process '{startInfo.FileName}'.");

            stopwatch.Stop();
            if (effectiveLogger.IsEnabled(LogLevel.Information))
            {
                effectiveLogger.LogInformation(
                    "Started shell process '{FileName} {Arguments}' as PID {ProcessId} after {ElapsedMilliseconds}ms",
                    startInfo.FileName, argumentsText.Value, process.Id, stopwatch.ElapsedMilliseconds);
            }

            return process;
        }
        catch (Win32Exception ex)
        {
            stopwatch.Stop();

            // NativeErrorCode is the actual OS error code behind a Win32Exception - the same
            // critical diagnostic data highlighted as missing for GitClient's intermittent
            // failures; captured here too since this is another real-process-spawning path.
            if (effectiveLogger.IsEnabled(LogLevel.Error))
            {
                effectiveLogger.LogError(
                    ex,
                    "Failed to start shell process '{FileName} {Arguments}' after {ElapsedMilliseconds}ms (Win32 NativeErrorCode={NativeErrorCode})",
                    startInfo.FileName, argumentsText.Value, stopwatch.ElapsedMilliseconds, ex.NativeErrorCode);
            }

            throw new InvalidOperationException(
                $"Failed to start shell process '{startInfo.FileName} {argumentsText.Value}': {ex.Message}", ex);
        }
    }
}
