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
    ///     Test that text being typed into a one-line box is made one line without trimming, so a line
    ///     break shows as a space and a space typed at the end stays.
    /// </summary>
    /// <param name="typed">The typed text.</param>
    /// <param name="expected">The expected text.</param>
    [Theory]
    [InlineData("--model x\r\n--agent y", "--model x  --agent y")]
    [InlineData("--model ", "--model ")]
    [InlineData("a\tb\nc", "a b c")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void LaunchProfileRules_ToOneLine_TypedText_ReplacesLineBreaksWithoutTrimming(string? typed, string? expected)
    {
        // Act
        var oneLine = LaunchProfileRules.ToOneLine(typed);

        // Assert
        Assert.Equal(expected, oneLine);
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
            ["copilotCli"] = "--model a\n--agent b",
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
            new Dictionary<string, string> { ["claudeCode"] = " --effort high " });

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

    /// <summary>
    ///     Test that a profile name is cleaned up: runs of white space and control characters become one
    ///     space and the ends are trimmed; nothing left means no name.
    /// </summary>
    /// <param name="typed">The typed name.</param>
    /// <param name="expected">The expected name, or null for none.</param>
    [Theory]
    [InlineData("Review", "Review")]
    [InlineData("  Quick \t\n fix  ", "Quick fix")]
    [InlineData(" \r\n ", null)]
    [InlineData(null, null)]
    public void LaunchProfileRules_NormalizeName_TypedName_IsCleanedUp(string? typed, string? expected)
    {
        // Act
        var name = LaunchProfileRules.NormalizeName(typed);

        // Assert
        Assert.Equal(expected, name);
    }

    /// <summary>
    ///     Test the name rules: a name must not be empty, too long, the reserved name or another
    ///     profile's name (all ignoring letter case).
    /// </summary>
    [Fact]
    public void LaunchProfileRules_ValidateName_EachRule_ReportsProblem()
    {
        // Arrange
        var others = new[] { "Review", null };

        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal(LaunchProfileNameProblem.None, LaunchProfileRules.ValidateName("Quick fix", others)),
            () => Assert.Equal(LaunchProfileNameProblem.Empty, LaunchProfileRules.ValidateName("  ", others)),
            () => Assert.Equal(LaunchProfileNameProblem.TooLong, LaunchProfileRules.ValidateName(new string('a', 41), others)),
            () => Assert.Equal(LaunchProfileNameProblem.None, LaunchProfileRules.ValidateName(new string('a', 40), others)),
            () => Assert.Equal(LaunchProfileNameProblem.Reserved, LaunchProfileRules.ValidateName("default", others)),
            () => Assert.Equal(LaunchProfileNameProblem.Duplicate, LaunchProfileRules.ValidateName(" REVIEW ", others)));
    }

    /// <summary>
    ///     Test that the profile repair drops profiles without a known tool, a name or (for the custom
    ///     tool) a command, numbers repeated and reserved names, gives new ids only to unusable ids (blank,
    ///     reserved or longer than 64 characters - a 64-character id is kept) or repeated ids, keeps the
    ///     custom command only for the custom tool and cleans up the arguments.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_RepairProfiles_DamagedProfiles_AreRepairedOrDropped()
    {
        // Arrange
        var created = 0;
        var stored = new LaunchProfile?[]
        {
            null,
            new() { Id = "a", Name = "Review", AgentTool = AgentToolKind.CopilotCli, Arguments = "--agent r\n" },
            new() { Id = "b", Name = "No tool", AgentTool = null },
            new() { Id = "c", Name = "Undefined tool", AgentTool = (AgentToolKind)42 },
            new() { Id = "d", Name = "   ", AgentTool = AgentToolKind.Cursor },
            new() { Id = "A", Name = "review", AgentTool = AgentToolKind.ClaudeCode, CustomCommand = "ignored" },
            new() { Id = " default ", Name = "Default", AgentTool = AgentToolKind.Custom, CustomCommand = "  my-agent  " },
            new() { Id = "e", Name = "No command", AgentTool = AgentToolKind.Custom, CustomCommand = " " },
            new() { Id = "f", Name = "Null command", AgentTool = AgentToolKind.Custom, CustomCommand = null },
            new() { Id = new string('k', 64), Name = "Longest id", AgentTool = AgentToolKind.CopilotCli },
            new() { Id = new string('t', 65), Name = new string('x', 50), AgentTool = AgentToolKind.Cursor }
        };

        // Act
        var repaired = LaunchProfileRules.RepairProfiles(stored, () => $"new{++created}");

        // Assert
        Assert.Equal(5, repaired.Count);
        Assert.Multiple(
            () => Assert.Equal(["a", "new1", "new2", new string('k', 64), "new3"], repaired.Select(profile => profile.Id)),
            () => Assert.Equal(
                ["Review", "review (2)", "Default (2)", "Longest id", new string('x', 40)],
                repaired.Select(profile => profile.Name)),
            () => Assert.Equal("--agent r", repaired[0].Arguments),
            () => Assert.Null(repaired[1].CustomCommand),
            () => Assert.Equal("my-agent", repaired[2].CustomCommand),
            () => Assert.Null(repaired[4].CustomCommand),
            () => Assert.Equal("Review", stored[1]!.Name));
    }

    /// <summary>
    ///     Test that repairing a repaired list of profiles changes nothing and creates no id.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_RepairProfiles_RepairedProfiles_AreUnchanged()
    {
        // Arrange
        var once = LaunchProfileRules.RepairProfiles(
            [
                new LaunchProfile { Name = "Review", AgentTool = AgentToolKind.CopilotCli },
                new LaunchProfile { Name = "review", AgentTool = AgentToolKind.Custom, CustomCommand = "a" }
            ]);

        // Act
        var twice = LaunchProfileRules.RepairProfiles(once, () => throw new InvalidOperationException("No id expected."));

        // Assert
        Assert.Equal(
            once.Select(profile => (profile.Id, profile.Name, profile.AgentTool, profile.CustomCommand, profile.Arguments)),
            twice.Select(profile => (profile.Id, profile.Name, profile.AgentTool, profile.CustomCommand, profile.Arguments)));
    }

    /// <summary>
    ///     Test that a reference to the implicit default or an existing profile is kept (spelled as stored
    ///     on the profile), and anything else - including a removed profile - reads as unset.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_RepairReference_Reference_KeptOnlyWhenItNamesSomething()
    {
        // Arrange
        var profiles = new[] { new LaunchProfile { Id = "abc", Name = "Review", AgentTool = AgentToolKind.CopilotCli } };

        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal("default", LaunchProfileRules.RepairReference(" DEFAULT ", profiles)),
            () => Assert.Equal("abc", LaunchProfileRules.RepairReference("ABC", profiles)),
            () => Assert.Null(LaunchProfileRules.RepairReference("removed", profiles)),
            () => Assert.Null(LaunchProfileRules.RepairReference("  ", profiles)),
            () => Assert.Null(LaunchProfileRules.RepairReference(null, profiles)));
    }

    /// <summary>
    ///     Test that new ids are distinct and not the reserved reference.
    /// </summary>
    [Fact]
    public void LaunchProfileRules_CreateId_TwoCalls_ReturnDistinctIds()
    {
        // Act
        var first = LaunchProfileRules.CreateId();
        var second = LaunchProfileRules.CreateId();

        // Assert
        Assert.Multiple(
            () => Assert.NotEqual(first, second),
            () => Assert.NotEqual(LaunchProfileRules.DefaultProfileId, first),
            () => Assert.InRange(first.Length, 1, LaunchProfileRules.MaxIdLength));
    }
}
