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

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DemaConsulting.AgentControl.Settings;

/// <summary>
///     Why a launch profile name cannot be used, as reported by <see cref="LaunchProfileRules.ValidateName"/>.
/// </summary>
internal enum LaunchProfileNameProblem
{
    /// <summary>
    ///     The name can be used.
    /// </summary>
    None,

    /// <summary>
    ///     Nothing is left once the name is cleaned up.
    /// </summary>
    Empty,

    /// <summary>
    ///     The name is longer than <see cref="LaunchProfileRules.MaxNameLength"/> characters.
    /// </summary>
    TooLong,

    /// <summary>
    ///     The name is <see cref="LaunchProfileRules.ReservedName"/>, which names the implicit default.
    /// </summary>
    Reserved,

    /// <summary>
    ///     Another profile has the name, ignoring letter case.
    /// </summary>
    Duplicate
}

/// <summary>
///     The rules for the agent tool arguments the user types and for launch profiles: how the text is
///     cleaned up, which names can be used, and how the stored values are repaired.
/// </summary>
/// <remarks>
///     Kept apart from <see cref="AppSettings"/> so the rules are pure and can be tested without a
///     settings file, and so the Settings window and the launch profile editor apply the same rules as
///     the settings load. Thread-safe; only <see cref="CreateId"/> is not deterministic.
/// </remarks>
internal static class LaunchProfileRules
{
    /// <summary>
    ///     The reference that stands for the implicit default (the agent tool and arguments chosen in
    ///     Settings) where a repo or group default names a profile; never a profile's own id.
    /// </summary>
    public const string DefaultProfileId = "default";

    /// <summary>
    ///     The name the implicit default is shown with ("Default (GitHub Copilot CLI)"), which no profile
    ///     may take, so the two are never confused.
    /// </summary>
    public const string ReservedName = "Default";

    /// <summary>
    ///     The longest profile name, in characters; long enough for a descriptive name, short enough for a
    ///     menu entry.
    /// </summary>
    public const int MaxNameLength = 40;

    /// <summary>
    ///     The longest stored profile id that is kept; a longer one is a damaged value and is replaced.
    /// </summary>
    public const int MaxIdLength = 64;

    /// <summary>
    ///     Creates a new, unique profile id.
    /// </summary>
    /// <returns>32 lowercase hexadecimal digits.</returns>
    public static string CreateId() => Guid.NewGuid().ToString("N");

    /// <summary>
    ///     Cleans up a profile name: every run of white space or control characters becomes one space and
    ///     the ends are trimmed.
    /// </summary>
    /// <param name="name">The name as typed or stored; may be <see langword="null"/>.</param>
    /// <returns>The cleaned-up name, or <see langword="null"/> when nothing is left.</returns>
    public static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var builder = new StringBuilder(name.Length);
        var pendingSpace = false;
        foreach (var character in name)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>
    ///     Tells whether a profile name can be used.
    /// </summary>
    /// <param name="name">The name; it is cleaned up first (see <see cref="NormalizeName"/>).</param>
    /// <param name="otherNames">The names of the other profiles (not the one being named).</param>
    /// <returns><see cref="LaunchProfileNameProblem.None"/> when the name can be used, otherwise the first
    ///     problem found, in the order empty, too long, reserved, duplicate.</returns>
    public static LaunchProfileNameProblem ValidateName(string? name, IEnumerable<string?> otherNames)
    {
        var normalized = NormalizeName(name);
        if (normalized is null)
        {
            return LaunchProfileNameProblem.Empty;
        }

        if (normalized.Length > MaxNameLength)
        {
            return LaunchProfileNameProblem.TooLong;
        }

        if (string.Equals(normalized, ReservedName, StringComparison.OrdinalIgnoreCase))
        {
            return LaunchProfileNameProblem.Reserved;
        }

        return (otherNames ?? []).Any(other =>
            string.Equals(NormalizeName(other), normalized, StringComparison.OrdinalIgnoreCase))
            ? LaunchProfileNameProblem.Duplicate
            : LaunchProfileNameProblem.None;
    }

    /// <summary>
    ///     Repairs the stored launch profiles, giving new ids where needed (see
    ///     <see cref="RepairProfiles(IEnumerable{LaunchProfile?}?, Func{string})"/>).
    /// </summary>
    /// <param name="profiles">The stored profiles; may be <see langword="null"/>.</param>
    /// <returns>The repaired profiles, as new instances.</returns>
    public static List<LaunchProfile> RepairProfiles(IEnumerable<LaunchProfile?>? profiles) =>
        RepairProfiles(profiles, CreateId);

    /// <summary>
    ///     Repairs the stored launch profiles so every profile can be launched, named and referred to.
    /// </summary>
    /// <remarks>
    ///     A profile with no known tool or no name, or a <see cref="AgentToolKind.Custom"/> profile with no
    ///     custom command (it could not launch anything), is dropped (like an unknown card color it is
    ///     neither kept nor written back), so a stored reference to it names no profile and falls back as
    ///     unset. A name is cleaned up and cut to <see cref="MaxNameLength"/>; a name equal
    ///     (ignoring letter case) to an earlier profile's or to <see cref="ReservedName"/> gets a
    ///     <c> (2)</c>, <c> (3)</c>... suffix, so no data is lost and names stay unique. An id that is
    ///     blank, longer than <see cref="MaxIdLength"/>, equal to <see cref="DefaultProfileId"/> or used by
    ///     an earlier profile gets a new one from <paramref name="createId"/>; a stored reference to a
    ///     replaced blank or too long id then names no profile and falls back as unset, and one to a
    ///     repeated id names the earlier profile that kept it. The custom command is trimmed and kept only for
    ///     <see cref="AgentToolKind.Custom"/>; the arguments are cleaned up (see
    ///     <see cref="NormalizeArguments"/>). Idempotent: repairing a repaired list changes nothing and
    ///     creates no id.
    /// </remarks>
    /// <param name="profiles">The stored profiles; may be <see langword="null"/> or hold
    ///     <see langword="null"/> entries.</param>
    /// <param name="createId">Creates a new id; injected so tests are deterministic.</param>
    /// <returns>The repaired profiles in the stored order, as new instances; the input is not
    ///     changed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="createId"/> is
    ///     <see langword="null"/>.</exception>
    public static List<LaunchProfile> RepairProfiles(IEnumerable<LaunchProfile?>? profiles, Func<string> createId)
    {
        ArgumentNullException.ThrowIfNull(createId);

        var repaired = new List<LaunchProfile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ReservedName };
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultProfileId };
        foreach (var stored in profiles ?? [])
        {
            // A profile must launch a known tool and have a name
            if (stored?.AgentTool is not { } tool || !Enum.IsDefined(tool))
            {
                continue;
            }

            // A custom-command profile without a command cannot launch anything
            var customCommand = tool == AgentToolKind.Custom ? stored.CustomCommand?.Trim() : null;
            if (tool == AgentToolKind.Custom && string.IsNullOrEmpty(customCommand))
            {
                continue;
            }

            var name = Truncate(NormalizeName(stored.Name), MaxNameLength);
            if (name is null)
            {
                continue;
            }

            // Names unique: a repeated or reserved name is numbered
            name = MakeUnique(name, names);
            names.Add(name);

            // Ids unique and usable as references
            var id = stored.Id?.Trim();
            if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength || ids.Contains(id))
            {
                id = createId();
            }

            ids.Add(id);

            repaired.Add(new LaunchProfile
            {
                Id = id,
                Name = name,
                AgentTool = tool,
                CustomCommand = customCommand,
                Arguments = NormalizeArguments(stored.Arguments)
            });
        }

        return repaired;
    }

    /// <summary>
    ///     Repairs a stored reference to a launch profile (a repo's, a group's or the global default).
    /// </summary>
    /// <param name="reference">The stored reference; may be <see langword="null"/>.</param>
    /// <param name="profiles">The profiles that exist.</param>
    /// <returns><see cref="DefaultProfileId"/> for a reference to the implicit default (letter case
    ///     ignored), the profile's own id for a reference to an existing profile (letter case ignored), or
    ///     <see langword="null"/> (unset, inherit) for anything else, including a profile that was
    ///     removed.</returns>
    public static string? RepairReference(string? reference, IEnumerable<LaunchProfile?>? profiles)
    {
        var trimmed = reference?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (string.Equals(trimmed, DefaultProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultProfileId;
        }

        return (profiles ?? [])
            .FirstOrDefault(profile => string.Equals(profile?.Id, trimmed, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>
    ///     Cuts text to a maximum length and trims the end again.
    /// </summary>
    /// <param name="text">The text, or <see langword="null"/>.</param>
    /// <param name="maxLength">The maximum length.</param>
    /// <returns>The text, at most <paramref name="maxLength"/> characters, or <see langword="null"/>.</returns>
    private static string? Truncate(string? text, int maxLength) =>
        text is null || text.Length <= maxLength ? text : text[..maxLength].TrimEnd();

    /// <summary>
    ///     Numbers a name that is already taken: <c>Name (2)</c>, <c>Name (3)</c>..., the base cut so the
    ///     result fits <see cref="MaxNameLength"/>.
    /// </summary>
    /// <param name="name">The cleaned-up name.</param>
    /// <param name="taken">The names already taken, compared ignoring letter case.</param>
    /// <returns>The name itself when it is free, otherwise the first free numbered name.</returns>
    private static string MakeUnique(string name, HashSet<string> taken)
    {
        if (!taken.Contains(name))
        {
            return name;
        }

        var number = 2;
        string candidate;
        do
        {
            var suffix = $" ({number})";
            candidate = Truncate(name, MaxNameLength - suffix.Length) + suffix;
            number++;
        }
        while (taken.Contains(candidate));

        return candidate;
    }

    /// <summary>
    ///     Cleans up agent tool arguments typed by the user, so they are always one line of text.
    /// </summary>
    /// <remarks>
    ///     The arguments are appended to the command and handed to the shell as one line of script
    ///     text; a line break or another control character would end that line (or start another
    ///     command), so each becomes a space. Nothing else is changed: quotes and spacing inside the
    ///     text are the user's own.
    /// </remarks>
    /// <param name="arguments">The arguments as typed or stored; may be <see langword="null"/>.</param>
    /// <returns>The arguments with every control character replaced by a space and the ends trimmed,
    ///     or <see langword="null"/> when nothing is left.</returns>
    public static string? NormalizeArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        var trimmed = ToOneLine(arguments).Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary>
    ///     Makes text typed or pasted into a one-line box one line, as the user edits it.
    /// </summary>
    /// <remarks>
    ///     Unlike <see cref="NormalizeArguments"/> nothing is trimmed, so a space typed at the end stays
    ///     while the user goes on typing. The Settings window and the launch profile editor pass every
    ///     edit of an arguments box through it, so a pasted line break shows at once as a space.
    /// </remarks>
    /// <param name="text">The text; may be <see langword="null"/>.</param>
    /// <returns>The text with every control character (line breaks, tabs and the like) replaced by a
    ///     space; <see langword="null"/> for <see langword="null"/>.</returns>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? ToOneLine(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Repairs the stored arguments of each agent tool (<see cref="AppSettings.AgentToolArguments"/>).
    /// </summary>
    /// <remarks>
    ///     A file edited by hand, or written by another version, may hold keys that name no tool, the
    ///     same tool twice in different letter case, or arguments over several lines. Deterministic and
    ///     idempotent, so it can run after every settings change.
    /// </remarks>
    /// <param name="stored">The stored map; may be <see langword="null"/>.</param>
    /// <returns>A new map, keyed ignoring letter case, holding one entry per tool that has arguments:
    ///     the key is the <see cref="AgentToolKind"/> member's name as declared, the value is the
    ///     arguments cleaned up by <see cref="NormalizeArguments"/>. Keys that name no member are dropped,
    ///     blank values are dropped, and of keys naming the same member the first wins.</returns>
    public static Dictionary<string, string> RepairArgumentsMap(IReadOnlyDictionary<string, string>? stored)
    {
        var repaired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in stored ?? new Dictionary<string, string>())
        {
            var tool = ParseToolName(key);
            var arguments = NormalizeArguments(value);
            if (tool is not null && arguments is not null)
            {
                repaired.TryAdd(tool.Value.ToString(), arguments);
            }
        }

        return repaired;
    }

    /// <summary>
    ///     Finds the agent tool a stored key names.
    /// </summary>
    /// <param name="key">The key; may be <see langword="null"/>.</param>
    /// <returns>The member whose name equals the trimmed key ignoring letter case, or
    ///     <see langword="null"/> when none does (numbers are not accepted as names).</returns>
    public static AgentToolKind? ParseToolName(string? key)
    {
        var trimmed = key?.Trim();
        foreach (var tool in Enum.GetValues<AgentToolKind>())
        {
            if (string.Equals(tool.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return tool;
            }
        }

        return null;
    }
}
