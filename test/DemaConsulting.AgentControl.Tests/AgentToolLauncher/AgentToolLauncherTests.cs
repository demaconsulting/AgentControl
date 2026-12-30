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

using System.Diagnostics;
using DemaConsulting.AgentControl.AgentToolLauncher;
using DemaConsulting.AgentControl.Tests.PackageCredentials;

namespace DemaConsulting.AgentControl.Tests.AgentToolLauncher;

/// <summary>
///     Unit tests for the <c>AgentToolLauncher</c> class.
/// </summary>
/// <remarks>
///     Most tests exercise <c>BuildProcessStartInfo</c> and <c>ComposeCommandLine</c> only, so no
///     process is spawned. Two tests start a real, windowless shell that exits at once: one proves
///     with a real cmd.exe (Windows only) that quoted paths and arguments arrive as typed, and one proves
///     that <c>Launch</c> logs an environment variable reference unexpanded. The <c>KeepShellOpen</c>
///     tests pin both values of the keep-open choice. The class is in the <c>RealProcess</c> collection
///     because it starts processes and sets an environment variable.
/// </remarks>
[Collection("RealProcess")]
public class AgentToolLauncherTests
{
    /// <summary>
    ///     Test that asking explicitly to keep the shell open gives PowerShell Core the -NoExit
    ///     arguments, the same as the default.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellCore_KeepShellOpenTrue_HasNoExit()
    {
        // Arrange: a detected PowerShell Core shell
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info asking for the shell to stay open
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "copilot", @"C:\repos\example", keepShellOpen: true);

        // Assert: -NoExit is present and the result equals the default
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", "copilot"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that asking explicitly to keep the shell open gives Windows PowerShell the -NoExit
    ///     arguments.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_WindowsPowerShell_KeepShellOpenTrue_HasNoExit()
    {
        // Arrange: a detected Windows PowerShell 5.x shell
        var shell = new DetectedShell(ShellKind.WindowsPowerShell, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");

        // Act: build the start info asking for the shell to stay open
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "cursor-agent", @"C:\repos\example", keepShellOpen: true);

        // Assert: -NoExit is present
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", "cursor-agent"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that asking explicitly to keep the shell open gives cmd.exe the /K flag.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_Cmd_KeepShellOpenTrue_UsesSlashK()
    {
        // Arrange: a detected cmd.exe shell
        var shell = new DetectedShell(ShellKind.Cmd, @"C:\Windows\System32\cmd.exe");

        // Act: build the start info asking for the shell to stay open
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "claude", @"C:\repos\example", keepShellOpen: true);

        // Assert: /K keeps the window open
        Assert.Equal("/S /K \"claude\"", startInfo.Arguments);
        Assert.Empty(startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that not keeping the shell open leaves -NoExit out for PowerShell Core, so the
    ///     shell ends with the command.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellCore_KeepShellOpenFalse_OmitsNoExit()
    {
        // Arrange: a detected PowerShell Core shell
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info asking for the shell to end with the command
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "copilot", @"C:\repos\example", keepShellOpen: false);

        // Assert: no -NoExit, everything else as before
        Assert.Equal(@"C:\Program Files\PowerShell\7\pwsh.exe", startInfo.FileName);
        Assert.Equal(@"C:\repos\example", startInfo.WorkingDirectory);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(["-NoLogo", "-Command", "copilot"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that not keeping the shell open leaves -NoExit out for Windows PowerShell.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_WindowsPowerShell_KeepShellOpenFalse_OmitsNoExit()
    {
        // Arrange: a detected Windows PowerShell 5.x shell
        var shell = new DetectedShell(ShellKind.WindowsPowerShell, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");

        // Act: build the start info asking for the shell to end with the command
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "cursor-agent", @"C:\repos\example", keepShellOpen: false);

        // Assert: no -NoExit
        Assert.Equal(["-NoLogo", "-Command", "cursor-agent"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that not keeping the shell open makes cmd.exe run the command with /C, so the
    ///     shell ends with the command.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_Cmd_KeepShellOpenFalse_UsesSlashC()
    {
        // Arrange: a detected cmd.exe shell
        var shell = new DetectedShell(ShellKind.Cmd, @"C:\Windows\System32\cmd.exe");

        // Act: build the start info asking for the shell to end with the command
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "claude", @"C:\repos\example", keepShellOpen: false);

        // Assert: /C runs the command and ends the shell
        Assert.Equal("/S /C \"claude\"", startInfo.Arguments);
        Assert.Empty(startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a POSIX shell is unaffected by the keep-open choice.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_Posix_KeepShellOpenFalse_IsUnchanged()
    {
        // Arrange: a detected POSIX shell
        var shell = new DetectedShell(ShellKind.Posix, "/bin/bash");

        // Act: build the start info asking for the shell to end with the command
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "copilot", "/home/user/repos/example", keepShellOpen: false);

        // Assert: -c, exactly as with the default
        Assert.Equal(["-c", "copilot"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a quoted-path command still gets the PowerShell call operator when the shell
    ///     is not kept open.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellQuotedPath_KeepShellOpenFalse_StillPrefixesCallOperator()
    {
        // Arrange: a detected PowerShell Core shell and a quoted path with a flag
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info asking for the shell to end with the command
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"C:\\Program Files\\Tool\\tool.exe\" --flag", @"C:\repos\example", keepShellOpen: false);

        // Assert: no -NoExit, and the call operator is still applied so the tool is executed
        Assert.Equal(
            ["-NoLogo", "-Command", "& \"C:\\Program Files\\Tool\\tool.exe\" --flag"],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that building start info for PowerShell Core produces the expected -NoExit
    ///     command invocation.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellCore_ProducesNoExitCommandArguments()
    {
        // Arrange: a detected PowerShell Core shell
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "copilot", @"C:\repos\example");

        // Assert: FileName/WorkingDirectory match, and arguments keep the window open
        Assert.Equal(@"C:\Program Files\PowerShell\7\pwsh.exe", startInfo.FileName);
        Assert.Equal(@"C:\repos\example", startInfo.WorkingDirectory);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", "copilot"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that building start info for Windows PowerShell 5.x produces the same -NoExit
    ///     command invocation shape as PowerShell Core.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_WindowsPowerShell_ProducesNoExitCommandArguments()
    {
        // Arrange: a detected Windows PowerShell 5.x shell
        var shell = new DetectedShell(ShellKind.WindowsPowerShell, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "cursor-agent", @"C:\repos\example");

        // Assert: same invocation shape as PowerShell Core
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", "cursor-agent"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that building start info for cmd.exe uses the /K flag to keep the window open.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_Cmd_ProducesKeepOpenArguments()
    {
        // Arrange: a detected cmd.exe shell
        var shell = new DetectedShell(ShellKind.Cmd, @"C:\Windows\System32\cmd.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "claude", @"C:\repos\example");

        // Assert: /K keeps the cmd window open after the command runs
        Assert.Equal("/S /K \"claude\"", startInfo.Arguments);
        Assert.Empty(startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that building start info for a POSIX shell uses -c to run the command.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_Posix_ProducesDashCArgument()
    {
        // Arrange: a detected POSIX shell
        var shell = new DetectedShell(ShellKind.Posix, "/bin/bash");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "copilot", "/home/user/repos/example");

        // Assert: -c runs the command in the POSIX shell
        Assert.Equal(["-c", "copilot"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a PowerShell Core command beginning with a double-quoted executable path and
    ///     arguments gets the call operator, so the tool is executed rather than echoed.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellCoreQuotedPathWithArguments_PrefixesCallOperator()
    {
        // Arrange: a detected PowerShell Core shell and a quoted path (with spaces) plus a flag
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"C:\\Program Files\\Tool\\tool.exe\" --flag", @"C:\repos\example");

        // Assert: the command is invoked with the call operator
        Assert.Equal(
            ["-NoLogo", "-NoExit", "-Command", "& \"C:\\Program Files\\Tool\\tool.exe\" --flag"],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a Windows PowerShell command beginning with a double-quoted executable path
    ///     and arguments gets the call operator.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_WindowsPowerShellQuotedPathWithArguments_PrefixesCallOperator()
    {
        // Arrange: a detected Windows PowerShell 5.x shell
        var shell = new DetectedShell(ShellKind.WindowsPowerShell, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"C:\\Program Files\\Tool\\tool.exe\" --flag", @"C:\repos\example");

        // Assert: the command is invoked with the call operator
        Assert.Equal(
            ["-NoLogo", "-NoExit", "-Command", "& \"C:\\Program Files\\Tool\\tool.exe\" --flag"],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a PowerShell command that is just a quoted executable path (no arguments)
    ///     gets the call operator.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellQuotedPathOnly_PrefixesCallOperator()
    {
        // Arrange: a detected PowerShell Core shell and a command that is only a quoted path
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"C:\\Program Files\\Tool\\tool.exe\"", @"C:\repos\example");

        // Assert: the lone quoted path is invoked with the call operator
        Assert.Equal(
            ["-NoLogo", "-NoExit", "-Command", "& \"C:\\Program Files\\Tool\\tool.exe\""],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a PowerShell command beginning with a single-quoted executable path gets the
    ///     call operator.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellSingleQuotedPath_PrefixesCallOperator()
    {
        // Arrange: a detected PowerShell Core shell and a single-quoted path plus a flag
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "'C:\\Program Files\\Tool\\tool.exe' --flag", @"C:\repos\example");

        // Assert: the command is invoked with the call operator
        Assert.Equal(
            ["-NoLogo", "-NoExit", "-Command", "& 'C:\\Program Files\\Tool\\tool.exe' --flag"],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that leading whitespace before a quoted path is ignored when deciding to add the
    ///     call operator, and that the operator is still added.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellLeadingWhitespaceBeforeQuote_PrefixesCallOperator()
    {
        // Arrange: a detected PowerShell Core shell and a quoted path preceded by whitespace
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "  \t\"C:\\Program Files\\Tool\\tool.exe\" --flag", @"C:\repos\example");

        // Assert: the call operator replaces the leading whitespace
        Assert.Equal(
            ["-NoLogo", "-NoExit", "-Command", "& \"C:\\Program Files\\Tool\\tool.exe\" --flag"],
            startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a PowerShell command that already starts with the call operator or the
    ///     dot-source operator is passed through verbatim (never double-prefixed).
    /// </summary>
    /// <param name="command">The command that already carries an invocation operator.</param>
    [Theory]
    [InlineData("& \"C:\\Program Files\\Tool\\tool.exe\" --flag")]
    [InlineData("&\"C:\\Program Files\\Tool\\tool.exe\" --flag")]
    [InlineData("  & 'C:\\Program Files\\Tool\\tool.exe' --flag")]
    [InlineData(". \"C:\\Program Files\\Tool\\tool.ps1\"")]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellCommandAlreadyHasOperator_IsNotDoublePrefixed(
        string command)
    {
        // Arrange: a detected PowerShell Core shell
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, command, @"C:\repos\example");

        // Assert: the command is passed to PowerShell exactly as supplied
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", command], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that an unquoted PowerShell command, including one whose quote is not the first
    ///     character, is passed through unchanged.
    /// </summary>
    /// <param name="command">The unquoted-start command.</param>
    [Theory]
    [InlineData("copilot")]
    [InlineData("copilot --model \"gpt 5\"")]
    [InlineData(@"C:\Tools\tool.exe --flag")]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellUnquotedCommand_IsUnchanged(string command)
    {
        // Arrange: a detected PowerShell Core shell
        var shell = new DetectedShell(ShellKind.PowerShellCore, @"C:\Program Files\PowerShell\7\pwsh.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, command, @"C:\repos\example");

        // Assert: no call operator is added
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", command], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a quoted-path command for cmd.exe is passed through without a call operator.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_CmdQuotedPath_IsUnchanged()
    {
        // Arrange: a detected cmd.exe shell
        var shell = new DetectedShell(ShellKind.Cmd, @"C:\Windows\System32\cmd.exe");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"C:\\Program Files\\Tool\\tool.exe\" --flag", @"C:\repos\example");

        // Assert: cmd executes a quoted path directly, so the command is untouched
        Assert.Equal("/S /K \"\"C:\\Program Files\\Tool\\tool.exe\" --flag\"", startInfo.Arguments);
    }

    /// <summary>
    ///     Test that a quoted-path command for a POSIX shell is passed through without a call
    ///     operator.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PosixQuotedPath_IsUnchanged()
    {
        // Arrange: a detected POSIX shell
        var shell = new DetectedShell(ShellKind.Posix, "/bin/bash");

        // Act: build the start info
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, "\"/opt/my tool/tool\" --flag", "/home/user/repos/example");

        // Assert: POSIX shells execute a quoted path directly, so the command is untouched
        Assert.Equal(["-c", "\"/opt/my tool/tool\" --flag"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that a null shell throws an ArgumentNullException.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_NullShell_ThrowsArgumentNullException()
    {
        // Act / Assert: a null shell is rejected
        Assert.Throws<ArgumentNullException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                null!, "copilot", @"C:\repos\example"));
    }

    /// <summary>
    ///     Test that an empty command throws an ArgumentException.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_EmptyCommand_ThrowsArgumentException()
    {
        // Arrange: a valid shell
        var shell = new DetectedShell(ShellKind.Cmd, "cmd.exe");

        // Act / Assert: an empty command is rejected
        Assert.Throws<ArgumentException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                shell, "", @"C:\repos\example"));
    }

    /// <summary>
    ///     Test that an empty working directory throws an ArgumentException.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_EmptyWorkingDirectory_ThrowsArgumentException()
    {
        // Arrange: a valid shell
        var shell = new DetectedShell(ShellKind.Cmd, "cmd.exe");

        // Act / Assert: an empty working directory is rejected
        Assert.Throws<ArgumentException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                shell, "copilot", ""));
    }

    /// <summary>
    ///     Test that an unrecognized shell kind throws an ArgumentOutOfRangeException.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_UnrecognizedShellKind_ThrowsArgumentOutOfRangeException()
    {
        // Arrange: a shell with an out-of-range enum value
        var shell = new DetectedShell((ShellKind)999, "unknown-shell");

        // Act / Assert: the unrecognized kind is rejected
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                shell, "copilot", @"C:\repos\example"));
    }

    /// <summary>
    ///     Test that the arguments are appended to the command after one space, as typed, and that no
    ///     arguments leave the command alone.
    /// </summary>
    /// <param name="command">The tool's command.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="expected">The expected command line.</param>
    [Theory]
    [InlineData("copilot", "--model m --agent a", "copilot --model m --agent a")]
    [InlineData(" copilot ", "  --model m  ", "copilot --model m")]
    [InlineData("\"C:\\x y\\tool.exe\" --a", "--b \"c d\"", "\"C:\\x y\\tool.exe\" --a --b \"c d\"")]
    [InlineData("claude", null, "claude")]
    [InlineData("claude ", "   ", "claude")]
    public void AgentToolLauncher_ComposeCommandLine_CommandAndArguments_AppendsArgumentsAfterSpace(
        string command, string? arguments, string expected)
    {
        // Act
        var commandLine = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine(command, arguments);

        // Assert
        Assert.Equal(expected, commandLine);
    }

    /// <summary>
    ///     Test that a blank command cannot be composed.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_ComposeCommandLine_BlankCommand_ThrowsArgumentException()
    {
        // Act / Assert
        Assert.Throws<ArgumentException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine("  ", "--model m"));
    }

    /// <summary>
    ///     Test that a composed command line that begins with a quoted path still gets PowerShell's call
    ///     operator, so the tool runs with its arguments instead of being echoed.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_PowerShellComposedQuotedCommand_PrefixesCallOperator()
    {
        // Arrange: a quoted custom command composed with arguments
        var shell = new DetectedShell(ShellKind.PowerShellCore, "pwsh.exe");
        var commandLine = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine(
            "\"C:\\x y\\tool.exe\"", "--model m");

        // Act
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, commandLine, @"C:\repos\example", keepShellOpen: false);

        // Assert
        Assert.Equal(["-NoLogo", "-Command", "& \"C:\\x y\\tool.exe\" --model m"], startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test that arguments holding a line break (including a next line, line separator or paragraph
    ///     separator character) cannot be composed, so they can never end the shell's
    ///     command line and start another command.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    [Theory]
    [InlineData("--model m\r\n--agent a")]
    [InlineData("--model m\n& calc")]
    [InlineData("--model m\r")]
    [InlineData("--model m\u2028& calc")]
    [InlineData("--model m\u2029& calc")]
    [InlineData("--model m\u0085& calc")]
    public void AgentToolLauncher_ComposeCommandLine_ArgumentsWithLineBreak_ThrowsArgumentException(string arguments)
    {
        // Act / Assert
        Assert.Throws<ArgumentException>(() =>
            DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine("copilot", arguments));
    }

    /// <summary>
    ///     Test that cmd receives a quoted custom command path and quoted arguments exactly as typed, inside
    ///     the one pair of outer quotes that <c>/S</c> removes, rather than escaped as <c>\"</c>.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_CmdQuotedPathAndQuotedArguments_ReceivesThemAsTyped()
    {
        // Arrange: a quoted custom command composed with quoted arguments
        var shell = new DetectedShell(ShellKind.Cmd, @"C:\Windows\System32\cmd.exe");
        var commandLine = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine(
            "\"C:\\My Tools\\agent.exe\"", "--prompt \"fix the build\" --model m");

        // Act
        var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
            shell, commandLine, @"C:\repos\example", keepShellOpen: false);

        // Assert: the raw command line, with no \" escaping and no separate argument list
        Assert.Equal(
            "/S /C \"\"C:\\My Tools\\agent.exe\" --prompt \"fix the build\" --model m\"",
            startInfo.Arguments);
        Assert.Empty(startInfo.ArgumentList);
    }

    /// <summary>
    ///     Test, with a real cmd.exe (Windows only, no window), that a quoted program path with a space and
    ///     quoted arguments run as typed: the program starts and receives the quotes unchanged.
    /// </summary>
    [Fact]
    public void AgentToolLauncher_BuildProcessStartInfo_RealCmdQuotedPathAndArguments_RunsAsTyped()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("cmd.exe exists only on Windows.");
            return;
        }

        // Arrange: a batch file in a folder with a space that echoes the arguments it receives
        var folder = Path.Combine(Path.GetTempPath(), "agentcontrol cmd " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var script = Path.Combine(folder, "echo args.cmd");
            File.WriteAllText(script, "@echo [%*]\r\n");
            var shell = new DetectedShell(ShellKind.Cmd, Path.Combine(Environment.SystemDirectory, "cmd.exe"));
            var commandLine = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine(
                $"\"{script}\"", "--prompt \"fix the build\" --model m");
            var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                shell, commandLine, folder, keepShellOpen: false);
            startInfo.CreateNoWindow = true;
            startInfo.RedirectStandardOutput = true;

            // Act: run it and read what the batch file received
            using var process = Process.Start(startInfo)!;
            var output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(30)));

            // Assert
            Assert.Equal("[--prompt \"fix the build\" --model m]", output.Trim());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    ///     Test that an environment variable referenced in the arguments is never expanded by AgentControl:
    ///     composed and handed to the shell as a reference, even while the variable is set.
    /// </summary>
    /// <param name="shellKind">The shell kind's name.</param>
    /// <param name="reference">How the shell references the variable.</param>
    [Theory]
    [InlineData("PowerShellCore", "$env:AGENTCONTROL_TEST_TOKEN")]
    [InlineData("Cmd", "%AGENTCONTROL_TEST_TOKEN%")]
    [InlineData("Posix", "$AGENTCONTROL_TEST_TOKEN")]
    public void AgentToolLauncher_BuildProcessStartInfo_EnvironmentVariableReference_PassedUnexpanded(
        string shellKind, string reference)
    {
        // Arrange: the variable is set in this process
        Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", "secret-value-123");
        try
        {
            var commandLine = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.ComposeCommandLine(
                "copilot", $"--token {reference}");

            // Act
            var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                new DetectedShell(Enum.Parse<ShellKind>(shellKind), "shell"), commandLine, Path.GetTempPath());

            // Assert
            var shellArguments = FakeAgentToolProcessStarter.ShellArguments(startInfo);
            Assert.Equal($"copilot --token {reference}", commandLine);
            Assert.Contains(shellArguments, argument => argument.Contains($"--token {reference}", StringComparison.Ordinal));
            Assert.All(shellArguments, argument => Assert.DoesNotContain("secret-value-123", argument, StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", null);
        }
    }

    /// <summary>
    ///     Test that a launch logs the shell's command line as typed: an environment variable it references
    ///     is logged as the reference, never its value, even while the variable is set (a real, windowless
    ///     shell that exits at once).
    /// </summary>
    [Fact]
    public void AgentToolLauncher_Launch_EnvironmentVariableReference_LoggedUnexpanded()
    {
        // Arrange: the variable is set in this process, and the command references it the shell's way
        Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", "secret-value-123");
        try
        {
            var (shell, reference) = OperatingSystem.IsWindows()
                ? (new DetectedShell(ShellKind.Cmd, Path.Combine(Environment.SystemDirectory, "cmd.exe")), "%AGENTCONTROL_TEST_TOKEN%")
                : (new DetectedShell(ShellKind.Posix, "/bin/sh"), "$AGENTCONTROL_TEST_TOKEN");
            var startInfo = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.BuildProcessStartInfo(
                shell, $"echo --token {reference}", Path.GetTempPath(), keepShellOpen: false);
            startInfo.CreateNoWindow = true;
            startInfo.RedirectStandardOutput = true;
            var logger = new ListLogger();

            // Act
            using var process = DemaConsulting.AgentControl.AgentToolLauncher.AgentToolLauncher.Launch(startInfo, logger);
            process.StandardOutput.ReadToEnd();
            process.WaitForExit(TimeSpan.FromSeconds(30));

            // Assert: the reference is in the log, the value never
            Assert.Contains(logger.Snapshot(), line => line.Contains($"--token {reference}", StringComparison.Ordinal));
            Assert.All(logger.Snapshot(), line => Assert.DoesNotContain("secret-value-123", line, StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", null);
        }
    }
}
