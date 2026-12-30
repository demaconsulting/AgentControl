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

using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.Tests.Settings;

/// <summary>
///     Unit tests for <see cref="AgentToolCatalog"/>: the commands, names and arguments help of the
///     agent tools.
/// </summary>
public class AgentToolCatalogTests
{
    /// <summary>
    ///     Test that each built-in tool is started with its published command, whatever the custom
    ///     command says.
    /// </summary>
    /// <param name="tool">The tool's member name.</param>
    /// <param name="expected">The expected command.</param>
    [Theory]
    [InlineData("CopilotCli", "copilot")]
    [InlineData("Cursor", "cursor-agent")]
    [InlineData("ClaudeCode", "claude")]
    public void AgentToolCatalog_GetCommand_BuiltInTool_ReturnsWellKnownCommand(string tool, string expected)
    {
        // Act
        var command = AgentToolCatalog.GetCommand(Enum.Parse<AgentToolKind>(tool), "my-agent");

        // Assert
        Assert.Equal(expected, command);
    }

    /// <summary>
    ///     Test that the custom tool is started with the trimmed custom command, and that a blank custom
    ///     command or an unknown tool has no command.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetCommand_CustomOrUnknown_ReturnsCustomCommandOrNull()
    {
        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal("my-agent --fast", AgentToolCatalog.GetCommand(AgentToolKind.Custom, "  my-agent --fast ")),
            () => Assert.Null(AgentToolCatalog.GetCommand(AgentToolKind.Custom, "   ")),
            () => Assert.Null(AgentToolCatalog.GetCommand(AgentToolKind.Custom, null)),
            () => Assert.Null(AgentToolCatalog.GetCommand((AgentToolKind)99, null)));
    }

    /// <summary>
    ///     Test that every tool has its friendly name, and that an unknown value shows its own name.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetDisplayName_EveryTool_ReturnsFriendlyName()
    {
        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal("GitHub Copilot CLI", AgentToolCatalog.GetDisplayName(AgentToolKind.CopilotCli)),
            () => Assert.Equal("Cursor", AgentToolCatalog.GetDisplayName(AgentToolKind.Cursor)),
            () => Assert.Equal("Claude Code", AgentToolCatalog.GetDisplayName(AgentToolKind.ClaudeCode)),
            () => Assert.Equal("Custom command", AgentToolCatalog.GetDisplayName(AgentToolKind.Custom)),
            () => Assert.Equal("99", AgentToolCatalog.GetDisplayName((AgentToolKind)99)));
    }

    /// <summary>
    ///     Test the short name of the Launch label: the built-in tools' names, and a custom command's
    ///     program name without quotes, folder (Windows or POSIX separators, on every platform) or extension,
    ///     or none when it is unknown or too long.
    /// </summary>
    /// <param name="tool">The tool's member name.</param>
    /// <param name="customCommand">The custom command.</param>
    /// <param name="expected">The expected short name, or null for none.</param>
    [Theory]
    [InlineData("CopilotCli", null, "Copilot")]
    [InlineData("Cursor", null, "Cursor")]
    [InlineData("ClaudeCode", null, "Claude")]
    [InlineData("Custom", "aider --model x", "aider")]
    [InlineData("Custom", "\"C:\\Program Files\\Tools\\agent.exe\" --fast", "agent")]
    [InlineData("Custom", "C:\\tools\\agent.cmd", "agent")]
    [InlineData("Custom", "\"/opt/my tools/agent.sh\" --fast", "agent")]
    [InlineData("Custom", "/usr/local/bin/agent", "agent")]
    [InlineData("Custom", "long-program-name --fast", null)]
    [InlineData("Custom", "aider\t--model x", "aider")]
    [InlineData("Custom", "\"\" foo", null)]
    [InlineData("Custom", "\"\"", null)]
    [InlineData("Custom", "\"   \" foo", null)]
    [InlineData("Custom", "\"agent --fast", null)]
    [InlineData("Custom", "\"agent", "agent")]
    [InlineData("Custom", "   ", null)]
    [InlineData("Custom", null, null)]
    public void AgentToolCatalog_GetShortName_Tool_ReturnsLabelName(string tool, string? customCommand, string? expected)
    {
        // Act
        var name = AgentToolCatalog.GetShortName(Enum.Parse<AgentToolKind>(tool), customCommand);

        // Assert
        Assert.Equal(expected, name);
    }

    /// <summary>
    ///     Test that the GitHub Copilot CLI help lists its common flags and the example.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetArgumentsHelp_CopilotCli_ListsFlagsAndExample()
    {
        // Act
        var help = AgentToolCatalog.GetArgumentsHelp(AgentToolKind.CopilotCli);

        // Assert
        Assert.Multiple(
            () => Assert.Contains("--model <id>", help, StringComparison.Ordinal),
            () => Assert.Contains("--context default|long_context", help, StringComparison.Ordinal),
            () => Assert.Contains("--reasoning-effort none|minimal|low|medium|high|xhigh|max", help, StringComparison.Ordinal),
            () => Assert.Contains("--agent <name>", help, StringComparison.Ordinal),
            () => Assert.Contains(
                "Example: --model claude-opus-5.5 --context long_context --reasoning-effort high --agent orchestrator",
                help, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that the Claude Code help lists its common flags, including the long-context suffix.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetArgumentsHelp_ClaudeCode_ListsFlagsAndLongContextSuffix()
    {
        // Act
        var help = AgentToolCatalog.GetArgumentsHelp(AgentToolKind.ClaudeCode);

        // Assert
        Assert.Multiple(
            () => Assert.Contains("--model <alias or id>", help, StringComparison.Ordinal),
            () => Assert.Contains("[1m]", help, StringComparison.Ordinal),
            () => Assert.Contains("opus[1m]", help, StringComparison.Ordinal),
            () => Assert.Contains("--effort low|medium|high|xhigh|max", help, StringComparison.Ordinal),
            () => Assert.Contains("--agent <name>", help, StringComparison.Ordinal),
            () => Assert.Contains("Example:", help, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that the Cursor help lists the model flag and does not list the other tools' flags.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetArgumentsHelp_Cursor_ListsModelFlagOnly()
    {
        // Act
        var help = AgentToolCatalog.GetArgumentsHelp(AgentToolKind.Cursor);

        // Assert
        Assert.Multiple(
            () => Assert.Contains("--model <id>", help, StringComparison.Ordinal),
            () => Assert.DoesNotContain("--effort", help, StringComparison.Ordinal),
            () => Assert.DoesNotContain("--agent", help, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that the custom command help says the arguments are appended to the custom command.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetArgumentsHelp_Custom_SaysArgumentsAreAppendedToCustomCommand()
    {
        // Act
        var help = AgentToolCatalog.GetArgumentsHelp(AgentToolKind.Custom);

        // Assert
        Assert.Contains("appended to the custom command", help, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a tool value this class does not know has no short name, whatever the custom command
    ///     says, so no label is made up for it.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetShortName_UndefinedTool_ReturnsNull()
    {
        // Act
        var withoutCommand = AgentToolCatalog.GetShortName((AgentToolKind)999, null);
        var withCommand = AgentToolCatalog.GetShortName((AgentToolKind)999, "aider --model x");

        // Assert
        Assert.Null(withoutCommand);
        Assert.Null(withCommand);
    }

    /// <summary>
    ///     Test that a tool value this class does not know gets the same help as the custom command: the
    ///     arguments are appended to the custom command.
    /// </summary>
    [Fact]
    public void AgentToolCatalog_GetArgumentsHelp_UndefinedTool_ReturnsCustomCommandHelp()
    {
        // Act
        var help = AgentToolCatalog.GetArgumentsHelp((AgentToolKind)999);

        // Assert
        Assert.Equal(AgentToolCatalog.GetArgumentsHelp(AgentToolKind.Custom), help);
        Assert.Contains("appended to the custom command", help, StringComparison.Ordinal);
    }
}
