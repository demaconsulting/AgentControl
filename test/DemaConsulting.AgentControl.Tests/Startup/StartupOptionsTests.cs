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

using DemaConsulting.AgentControl.Startup;

namespace DemaConsulting.AgentControl.Tests.Startup;

/// <summary>
///     Unit tests for <see cref="StartupOptions"/>.
/// </summary>
public class StartupOptionsTests
{
    /// <summary>
    ///     Test that parsing an empty argument list produces an instance with all overrides null.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_NoArguments_AllOverridesNull()
    {
        // Act: parse an empty argument list
        var options = StartupOptions.Parse([]);

        // Assert: no overrides were supplied
        Assert.Null(options.ConfigDirectory);
        Assert.Null(options.GitExecutableOverride);
        Assert.Null(options.AgentToolCommandOverride);
        Assert.Null(options.UpdateCheckUrl);
        Assert.Null(options.UpdateCheckVersion);
    }

    /// <summary>
    ///     Test that parsing --update-check-url captures the address the release check asks instead
    ///     of GitHub.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_UpdateCheckUrlArgument_CapturesValue()
    {
        // Act: parse a release-check address override pointing at a local server
        var options = StartupOptions.Parse(["--update-check-url", "http://127.0.0.1:5123/releases/latest"]);

        // Assert: the address is captured as an absolute address
        Assert.Equal(new Uri("http://127.0.0.1:5123/releases/latest"), options.UpdateCheckUrl);
    }

    /// <summary>
    ///     Test that parsing --update-check-version captures the version the release check assumes.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_UpdateCheckVersionArgument_CapturesValue()
    {
        // Act: parse a running-version override
        var options = StartupOptions.Parse(["--update-check-version", "1.0.0"]);

        // Assert: the version is captured
        Assert.Equal("1.0.0", options.UpdateCheckVersion);
    }

    /// <summary>
    ///     Test that an https release-check address on a loopback host is captured, by name or address.
    /// </summary>
    /// <param name="value">The address given.</param>
    [Theory]
    [InlineData("https://127.0.0.1:5123/releases/latest")]
    [InlineData("https://localhost:5123/releases/latest")]
    [InlineData("http://[::1]:5123/releases/latest")]
    public void StartupOptions_Parse_UpdateCheckUrlLoopbackHttps_CapturesValue(string value)
    {
        // Act: parse the address override
        var options = StartupOptions.Parse(["--update-check-url", value]);

        // Assert: the address is captured
        Assert.Equal(new Uri(value), options.UpdateCheckUrl);
    }

    /// <summary>
    ///     Test that a release-check address that is not an absolute http or https address on a loopback
    ///     host is refused.
    /// </summary>
    /// <param name="value">The address given.</param>
    [Theory]
    [InlineData("releases/latest")]
    [InlineData("file:///C:/releases/latest.json")]
    [InlineData("https://api.github.com/repos/demaconsulting/AgentControl/releases/latest")]
    [InlineData("http://192.168.1.10:5123/releases/latest")]
    [InlineData("https://example.com/releases/latest")]
    public void StartupOptions_Parse_UpdateCheckUrlNotLoopbackHttp_ThrowsArgumentException(string value)
    {
        // Act / Assert: the unusable address is rejected
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--update-check-url", value]));
    }

    /// <summary>
    ///     Test that a running version that is blank or not a version is refused, rather than silently
    ///     turning the release check off.
    /// </summary>
    /// <param name="value">The version given.</param>
    [Theory]
    [InlineData(" ")]
    [InlineData("abc")]
    [InlineData("1.x")]
    public void StartupOptions_Parse_UpdateCheckVersionNotAVersion_ThrowsArgumentException(string value)
    {
        // Act / Assert: the unusable version is rejected
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--update-check-version", value]));
    }

    /// <summary>
    ///     Test that a release-check option given as the last argument, without its value, is refused.
    /// </summary>
    /// <param name="option">The option.</param>
    [Theory]
    [InlineData("--update-check-url")]
    [InlineData("--update-check-version")]
    public void StartupOptions_Parse_UpdateCheckOptionMissingValue_ThrowsArgumentException(string option)
    {
        // Act / Assert: the option without a value is rejected
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse([option]));
    }

    /// <summary>
    ///     Test that parsing --config-dir captures the following value.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_ConfigDirArgument_CapturesValue()
    {
        // Arrange: an absolute config directory valid on every platform
        var configDir = Path.Combine(Path.GetTempPath(), "isolated", "config");

        // Act: parse a config-dir override
        var options = StartupOptions.Parse(["--config-dir", configDir]);

        // Assert: the config directory is captured
        Assert.Equal(configDir, options.ConfigDirectory);
    }

    /// <summary>
    ///     Test that a relative --config-dir is resolved to a full path at parse time, so nothing
    ///     downstream can interpret it against a different current directory.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_RelativeConfigDirArgument_IsResolvedToFullPath()
    {
        // Arrange: a relative config directory
        var relative = Path.Combine("relative", "config");

        // Act: parse the override
        var options = StartupOptions.Parse(["--config-dir", relative]);

        // Assert: the captured value is absolute and equals the launch-time resolution
        Assert.NotNull(options.ConfigDirectory);
        Assert.True(Path.IsPathFullyQualified(options.ConfigDirectory));
        Assert.Equal(Path.GetFullPath(relative), options.ConfigDirectory);
    }

    /// <summary>
    ///     Test that parsing --git-path captures the following value.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_GitPathArgument_CapturesValue()
    {
        // Act: parse a git-path override
        var options = StartupOptions.Parse(["--git-path", @"C:\stubs\git.bat"]);

        // Assert: the git executable override is captured
        Assert.Equal(@"C:\stubs\git.bat", options.GitExecutableOverride);
    }

    /// <summary>
    ///     Test that parsing --agent-tool-command captures the following value.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_AgentToolCommandArgument_CapturesValue()
    {
        // Act: parse an agent-tool-command override
        var options = StartupOptions.Parse(["--agent-tool-command", @"C:\stubs\arg-logger.exe"]);

        // Assert: the agent tool command override is captured
        Assert.Equal(@"C:\stubs\arg-logger.exe", options.AgentToolCommandOverride);
    }

    /// <summary>
    ///     Test that parsing all five supported options together captures all values.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_AllArguments_CapturesAllValues()
    {
        // Arrange: all five supported overrides
        var configDir = Path.Combine(Path.GetTempPath(), "isolated", "config");
        var args = new[]
        {
            "--config-dir", configDir,
            "--git-path", @"C:\stubs\git.bat",
            "--agent-tool-command", @"C:\stubs\arg-logger.exe",
            "--update-check-url", "http://127.0.0.1:5123/releases/latest",
            "--update-check-version", "1.0.0"
        };

        // Act: parse the combined argument list
        var options = StartupOptions.Parse(args);

        // Assert: all values are captured independently
        Assert.Equal(configDir, options.ConfigDirectory);
        Assert.Equal(@"C:\stubs\git.bat", options.GitExecutableOverride);
        Assert.Equal(@"C:\stubs\arg-logger.exe", options.AgentToolCommandOverride);
        Assert.Equal(new Uri("http://127.0.0.1:5123/releases/latest"), options.UpdateCheckUrl);
        Assert.Equal("1.0.0", options.UpdateCheckVersion);
    }

    /// <summary>
    ///     Test that an unsupported argument throws an ArgumentException.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_UnsupportedArgument_ThrowsArgumentException()
    {
        // Act / Assert: an unrecognized flag is rejected
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--unknown"]));
    }

    /// <summary>
    ///     Test that an option missing its required value throws an ArgumentException.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_MissingValue_ThrowsArgumentException()
    {
        // Act / Assert: --config-dir with no following value is rejected
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--config-dir"]));
    }

    /// <summary>
    ///     Test that passing a null argument array throws an ArgumentNullException.
    /// </summary>
    [Fact]
    public void StartupOptions_Parse_NullArguments_ThrowsArgumentNullException()
    {
        // Act / Assert: null args array is rejected
        Assert.Throws<ArgumentNullException>(() => StartupOptions.Parse(null!));
    }
}
