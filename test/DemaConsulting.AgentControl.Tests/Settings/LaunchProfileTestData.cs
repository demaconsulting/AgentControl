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

namespace DemaConsulting.AgentControl.Tests;

/// <summary>
///     Launch profiles for tests that seed settings in memory.
/// </summary>
/// <remarks>
///     Launch profiles are the only way to choose what a launch runs, so a test that needs a launch to run
///     a particular tool gives its settings a profile for it; the first profile is used where nothing else
///     was chosen. Each call returns new instances, so a test can change them freely.
/// </remarks>
internal static class LaunchProfileTestData
{
    /// <summary>
    ///     Creates the launch profiles of settings that launch one agent tool.
    /// </summary>
    /// <param name="tool">The agent tool.</param>
    /// <param name="customCommand">The custom command, for <see cref="AgentToolKind.Custom"/>.</param>
    /// <param name="arguments">The arguments, or <see langword="null"/> for none.</param>
    /// <returns>One profile, id <c>only</c>, named after the tool.</returns>
    public static List<LaunchProfile> Tool(AgentToolKind tool, string? customCommand = null, string? arguments = null) =>
        [LaunchProfileRules.CreateToolProfile(tool, customCommand, arguments, "only")];

    /// <summary>
    ///     Creates the launch profiles of settings that launch a custom command.
    /// </summary>
    /// <param name="command">The custom command.</param>
    /// <returns>One custom-command profile, id <c>only</c>.</returns>
    public static List<LaunchProfile> CustomCommand(string command) => Tool(AgentToolKind.Custom, command);
}
