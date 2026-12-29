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
///     Unit tests for <see cref="LaunchProfileRules"/>: the rules for agent tool arguments and launch
///     profiles, and the repair of their stored values.
/// </summary>
public class LaunchProfileRulesTests
{
    /// <summary>
    ///     Test that arguments are kept on one line: control characters become spaces, the ends are
    ///     trimmed, the inside is left as typed, and blank text means no arguments.
    /// </summary>
    /// <param name="typed">The typed arguments.</param>
    /// <param name="expected">The expected arguments, or null for none.</param>
    [Theory]
    [InlineData("--model x", "--model x")]
    [InlineData("  --model   x  ", "--model   x")]
    [InlineData("--model x\r\n--agent y", "--model x  --agent y")]
    [InlineData("--a\t\"b c\"", "--a \"b c\"")]
    [InlineData("\r\n", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void LaunchProfileRules_NormalizeArguments_TypedText_IsOneTrimmedLine(string? typed, string? expected)
    {
        // Act
        var normalized = LaunchProfileRules.NormalizeArguments(typed);

        // Assert
        Assert.Equal(expected, normalized);
    }

    /// <summary>
    ///     Test that the stored arguments map keeps one cleaned-up entry per known tool, spelled as the
    ///     member is declared, dropping unknown keys, numbers and blank values; the first of two keys
    ///     naming the same tool wins.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_RepairArgumentsMap_DamagedMap_KeepsKnownToolsOnly()
    {
        // Arrange: a map as a hand-edited file might hold it
        var stored = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["copilotcli"] = "--model a\n--agent b",
            ["CopilotCli"] = "--model second",
            ["ClaudeCode"] = "   ",
            ["0"] = "--number",
            ["Unknown"] = "--unknown",
            [" Cursor "] = "--model c"
        };

        // Act
        var repaired = LaunchProfileRules.RepairArgumentsMap(stored);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(2, repaired.Count),
            () => Assert.Equal("--model a --agent b", repaired["CopilotCli"]),
            () => Assert.Equal("--model c", repaired["Cursor"]),
            () => Assert.Contains("CopilotCli", repaired.Keys),
            () => Assert.False(repaired.ContainsKey("ClaudeCode")));
    }

    /// <summary>
    ///     Test that repairing the arguments map twice gives the same map as repairing it once, and
    ///     that a missing map repairs to an empty one.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_RepairArgumentsMap_RepairedMap_IsUnchanged()
    {
        // Arrange
        var once = LaunchProfileRules.RepairArgumentsMap(
            new Dictionary<string, string> { ["claudecode"] = " --effort high " });

        // Act
        var twice = LaunchProfileRules.RepairArgumentsMap(once);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(once, twice),
            () => Assert.Equal("--effort high", twice["ClaudeCode"]),
            () => Assert.Empty(LaunchProfileRules.RepairArgumentsMap(null)));
    }

    /// <summary>
    ///     Test that a stored key names a tool by its member name ignoring letter case and surrounding
    ///     white space, and that numbers and other text name none.
    /// </summary>
    /// <param name="key">The stored key.</param>
    /// <param name="expected">The expected tool's member name, or null for none.</param>
    [Theory]
    [InlineData("ClaudeCode", "ClaudeCode")]
    [InlineData(" custom ", "Custom")]
    [InlineData("2", null)]
    [InlineData("Claude", null)]
    [InlineData(null, null)]
    public void LaunchProfileRules_ParseToolName_Key_ReturnsNamedTool(string? key, string? expected)
    {
        // Act
        var tool = LaunchProfileRules.ParseToolName(key);

        // Assert
        Assert.Equal(expected, tool?.ToString());
    }
}
