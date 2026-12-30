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

namespace DemaConsulting.AgentControl.Settings;

/// <summary>
///     The one place that knows the facts of each agent tool AgentControl can launch: the command it
///     runs, its friendly and short names, and the help shown for its arguments.
/// </summary>
/// <remarks>
///     Kept as pure data beside <see cref="AgentToolKind"/>, so adding a tool or updating a tool's
///     common flags is a change to this one file: the Settings window, the launch profile editor, the
///     repo cards' Launch label and the launch itself all read it. The common flags are a hint for the
///     user only; AgentControl never checks or rewrites the arguments the user types. Stateless and
///     thread-safe.
/// </remarks>
internal static class AgentToolCatalog
{
    /// <summary>
    ///     The longest tool name (in characters) that is spelled out in the Launch button label; a
    ///     longer name would make the button too wide, so the label falls back to a plain "Launch".
    /// </summary>
    public const int MaxShortNameLength = 10;

    /// <summary>
    ///     The facts of one agent tool.
    /// </summary>
    /// <param name="Command">The command the tool is started with, or <see langword="null"/> for the
    ///     custom command (the user supplies it).</param>
    /// <param name="DisplayName">The friendly name shown in pickers and menus.</param>
    /// <param name="ShortName">The short name shown on the Launch button, or <see langword="null"/>
    ///     when it is taken from the custom command.</param>
    /// <param name="CommonFlags">The flags listed in the arguments help, each with its values.</param>
    /// <param name="Example">An example of arguments, or <see langword="null"/> for none.</param>
    private sealed record ToolFacts(
        string? Command,
        string DisplayName,
        string? ShortName,
        IReadOnlyList<string> CommonFlags,
        string? Example);

    /// <summary>
    ///     The facts of every tool, keyed by its kind; the data behind every member of this class.
    /// </summary>
    private static readonly Dictionary<AgentToolKind, ToolFacts> Tools = new()
    {
        [AgentToolKind.CopilotCli] = new ToolFacts(
            "copilot",
            "GitHub Copilot CLI",
            "Copilot",
            [
                "--model <id>",
                "--context default|long_context",
                "--reasoning-effort none|minimal|low|medium|high|xhigh|max",
                "--agent <name>"
            ],
            "--model claude-opus-5.5 --context long_context --reasoning-effort high --agent orchestrator"),
        [AgentToolKind.Cursor] = new ToolFacts(
            "cursor-agent",
            "Cursor",
            "Cursor",
            ["--model <id>"],
            null),
        [AgentToolKind.ClaudeCode] = new ToolFacts(
            "claude",
            "Claude Code",
            "Claude",
            [
                "--model <alias or id> (long context: add [1m], for example opus[1m])",
                "--effort low|medium|high|xhigh|max",
                "--agent <name>"
            ],
            "--model opus[1m] --effort high --agent reviewer"),
        [AgentToolKind.Custom] = new ToolFacts(
            null,
            "Custom command",
            null,
            [],
            null)
    };

    /// <summary>
    ///     Gets the command line a tool is started with.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="customCommand">The custom command, used only when <paramref name="tool"/> is
    ///     <see cref="AgentToolKind.Custom"/>; may be <see langword="null"/>.</param>
    /// <returns>The well-known command of a built-in tool (for example <c>copilot</c>), the trimmed
    ///     custom command for <see cref="AgentToolKind.Custom"/>, or <see langword="null"/> when the
    ///     custom command is blank or the tool is unknown.</returns>
    public static string? GetCommand(AgentToolKind tool, string? customCommand)
    {
        if (tool == AgentToolKind.Custom)
        {
            var trimmed = customCommand?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        return Tools.TryGetValue(tool, out var facts) ? facts.Command : null;
    }

    /// <summary>
    ///     Gets the friendly name of a tool, shown in the Settings window, the launch profile editor and
    ///     the launch profile menus.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <returns>For example <c>GitHub Copilot CLI</c>; the enum's own name for a value this class does
    ///     not know, so a tool added later is still shown (just unpolished) rather than blank.</returns>
    public static string GetDisplayName(AgentToolKind tool) =>
        Tools.TryGetValue(tool, out var facts) ? facts.DisplayName : tool.ToString();

    /// <summary>
    ///     Gets the short name of a tool for the Launch button label.
    /// </summary>
    /// <remarks>
    ///     A custom command is described by the program it runs: its first token, without any quotes,
    ///     folder or extension. The first token ends at the first space or tab; an empty quoted program
    ///     (<c>"" foo</c>) has no name.
    /// </remarks>
    /// <param name="tool">The tool.</param>
    /// <param name="customCommand">The custom command, used only when <paramref name="tool"/> is
    ///     <see cref="AgentToolKind.Custom"/>; may be <see langword="null"/>.</param>
    /// <returns>For example <c>Copilot</c>, or <see langword="null"/> when the tool has no usable short
    ///     name: a custom command whose program name cannot be determined or is longer than
    ///     <see cref="MaxShortNameLength"/> characters, or an unknown tool.</returns>
    public static string? GetShortName(AgentToolKind tool, string? customCommand)
    {
        if (tool != AgentToolKind.Custom)
        {
            return Tools.TryGetValue(tool, out var facts) ? facts.ShortName : null;
        }

        var command = customCommand?.Trim();
        if (string.IsNullOrEmpty(command))
        {
            return null;
        }

        // The first token: up to the closing quote of a quoted path, else up to the first white space
        string firstToken;
        if (command[0] == '"')
        {
            var closingQuote = command.IndexOf('"', 1);
            if (closingQuote == 1)
            {
                // An empty quoted program ("" foo) names nothing; what follows is an argument
                return null;
            }

            firstToken = closingQuote > 1 ? command[1..closingQuote] : command[1..];
        }
        else
        {
            var space = command.AsSpan().IndexOfAny(" \t\r\n");
            firstToken = space > 0 ? command[..space] : command;
        }

        var name = GetFileNameWithoutExtension(firstToken.Trim());
        return string.IsNullOrWhiteSpace(name) || name.Length > MaxShortNameLength ? null : name;
    }

    /// <summary>
    ///     Gets the file name of a path without its folder or extension, the same on every platform.
    /// </summary>
    /// <remarks>
    ///     The <see cref="Path"/> methods split only at the current platform's separators, so a Windows
    ///     path such as <c>C:\tools\agent.cmd</c> would keep its folder on Linux and macOS; a custom
    ///     command may name either kind of path, so both <c>\</c> and <c>/</c> end the folder here.
    /// </remarks>
    /// <param name="path">The path, without quotes.</param>
    /// <returns>The text after the last <c>\</c> or <c>/</c>, up to its last <c>.</c>; empty when nothing
    ///     is left.</returns>
    private static string GetFileNameWithoutExtension(string path)
    {
        var fileName = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = fileName.LastIndexOf('.');
        return dot >= 0 ? fileName[..dot] : fileName;
    }

    /// <summary>
    ///     Gets the help text shown as the tooltip of a tool's Arguments box: what the arguments are for,
    ///     the tool's common flags and an example.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <returns>Several lines of plain text; for <see cref="AgentToolKind.Custom"/> (or an unknown tool)
    ///     a note that the arguments are appended to the custom command. Never empty.</returns>
    public static string GetArgumentsHelp(AgentToolKind tool)
    {
        if (!Tools.TryGetValue(tool, out var facts) || facts.Command is null)
        {
            return "Arguments appended to the custom command, after a space, each time it is launched.\n" +
                   "Example: --verbose\n" +
                   "They are passed to the shell as typed.";
        }

        // The command, then the flags one per line, then the example and how the text is used
        var lines = new List<string>
        {
            $"Arguments added after the {facts.Command} command each time {facts.DisplayName} is launched.",
            "Common flags:"
        };
        lines.AddRange(facts.CommonFlags.Select(flag => "  " + flag));
        if (facts.Example is not null)
        {
            lines.Add("Example: " + facts.Example);
        }

        lines.Add("They are passed to the shell as typed.");
        return string.Join('\n', lines);
    }
}
