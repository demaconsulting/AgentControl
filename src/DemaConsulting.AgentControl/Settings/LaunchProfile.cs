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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DemaConsulting.AgentControl.Settings;

/// <summary>
///     A named way of launching an agent tool: the tool (including a custom command) and the arguments
///     added after its command.
/// </summary>
/// <remarks>
///     A per-user choice stored only in AgentControl's settings file (<see cref="AppSettings.LaunchProfiles"/>),
///     never in a repository or its <c>.agentcontrol.json</c>. Defaults refer to a profile by its
///     <see cref="Id"/>, so renaming a profile never touches them. Every member reads a value of the
///     wrong JSON type as <see langword="null"/>, and <see cref="LaunchProfileRules.RepairProfiles(IEnumerable{LaunchProfile?}?)"/>
///     repairs or drops what is left, so a damaged entry can never keep the application from starting.
///     Mutable for JSON round-tripping; not thread-safe.
/// </remarks>
internal sealed class LaunchProfile
{
    /// <summary>
    ///     Gets or sets the profile's stable identifier, which defaults refer to; never shown to the user.
    /// </summary>
    [JsonConverter(typeof(RecentRepo.OptionalStringJsonConverter))]
    public string? Id { get; set; }

    /// <summary>
    ///     Gets or sets the name the user gave the profile, unique ignoring letter case (see
    ///     <see cref="LaunchProfileRules.ValidateName"/>).
    /// </summary>
    [JsonConverter(typeof(RecentRepo.OptionalStringJsonConverter))]
    public string? Name { get; set; }

    /// <summary>
    ///     Gets or sets the agent tool the profile launches; <see langword="null"/> only for a damaged
    ///     entry, which the repair drops.
    /// </summary>
    /// <remarks>
    ///     Written as the member's number, like the agent tool versions before launch profiles stored
    ///     (<see cref="AppSettings.LegacyAgentTool"/>); read from a number or
    ///     a member's name, anything else reading as <see langword="null"/>.
    /// </remarks>
    [JsonConverter(typeof(OptionalAgentToolKindJsonConverter))]
    public AgentToolKind? AgentTool { get; set; }

    /// <summary>
    ///     Gets or sets the custom command line the profile runs when <see cref="AgentTool"/> is
    ///     <see cref="AgentToolKind.Custom"/>; <see langword="null"/> otherwise. Persisted only when set.
    /// </summary>
    [JsonConverter(typeof(RecentRepo.OptionalStringJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomCommand { get; set; }

    /// <summary>
    ///     Gets or sets the arguments added after the tool's command, one line, or <see langword="null"/>
    ///     for none. Persisted only when set.
    /// </summary>
    [JsonConverter(typeof(RecentRepo.OptionalStringJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arguments { get; set; }

    /// <summary>
    ///     Creates an independent copy of this profile, so an editor or the settings writer can work on
    ///     it without changing the live one.
    /// </summary>
    /// <returns>A new instance with the same values; every member is a value or an immutable string.</returns>
    internal LaunchProfile Clone() =>
        // cspell:disable-next-line
        (LaunchProfile)MemberwiseClone();

    /// <summary>
    ///     Reads an optional <see cref="AgentToolKind"/> from a number or a member's name and treats
    ///     anything else as <see langword="null"/> instead of failing; writes the member's number.
    /// </summary>
    /// <remarks>
    ///     The built-in enum handling throws on an unknown value, which <see cref="SettingsStore.Load"/>
    ///     would report as a corrupt settings file. Stateless and thread-safe.
    /// </remarks>
    internal sealed class OptionalAgentToolKindJsonConverter : JsonConverter<AgentToolKind?>
    {
        /// <inheritdoc />
        public override bool HandleNull => true;

        /// <summary>
        ///     Reads the tool.
        /// </summary>
        /// <param name="reader">The reader positioned on the value.</param>
        /// <param name="typeToConvert">The target type (unused).</param>
        /// <param name="options">The serializer options (unused).</param>
        /// <returns>The defined member the number or name gives, or <see langword="null"/> for anything
        ///     else (including null, booleans, objects and arrays).</returns>
        public override AgentToolKind? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number
                    when reader.TryGetInt32(out var number) && Enum.IsDefined(typeof(AgentToolKind), number):
                    return (AgentToolKind)number;

                case JsonTokenType.String:
                    return LaunchProfileRules.ParseToolName(reader.GetString());

                case JsonTokenType.StartObject or JsonTokenType.StartArray:
                    // Consume the whole nested value so the reader stays positioned correctly
                    reader.Skip();
                    return null;

                default:
                    return null;
            }
        }

        /// <summary>
        ///     Writes the tool as its member's number, or JSON null.
        /// </summary>
        /// <param name="writer">The writer.</param>
        /// <param name="value">The tool.</param>
        /// <param name="options">The serializer options (unused).</param>
        public override void Write(Utf8JsonWriter writer, AgentToolKind? value, JsonSerializerOptions options)
        {
            if (value is { } tool)
            {
                writer.WriteNumberValue((int)tool);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    /// <summary>
    ///     Reads the list of launch profiles, skipping entries that are not objects and treating a value
    ///     that is not a list as empty, instead of failing.
    /// </summary>
    /// <remarks>
    ///     Each object entry is read member by member through the tolerant converters above, so a member of
    ///     the wrong type reads as <see langword="null"/>. Stateless and thread-safe.
    /// </remarks>
    internal sealed class ListJsonConverter : JsonConverter<List<LaunchProfile>>
    {
        /// <inheritdoc />
        public override bool HandleNull => true;

        /// <summary>
        ///     Reads the list.
        /// </summary>
        /// <param name="reader">The reader positioned on the value.</param>
        /// <param name="typeToConvert">The target type (unused).</param>
        /// <param name="options">The serializer options, passed on to read each entry.</param>
        /// <returns>The object entries of a JSON array, in order; an empty list for any other value.</returns>
        public override List<LaunchProfile> Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var result = new List<LaunchProfile>();

            // A scalar is a damaged value: ignore it. An object is skipped as a whole.
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    reader.Skip();
                }

                return result;
            }

            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        var profile = JsonSerializer.Deserialize<LaunchProfile>(ref reader, options);
                        if (profile is not null)
                        {
                            result.Add(profile);
                        }

                        break;

                    case JsonTokenType.StartArray:
                        reader.Skip();
                        break;
                }
            }

            return result;
        }

        /// <summary>
        ///     Writes the list as a JSON array of objects.
        /// </summary>
        /// <param name="writer">The writer.</param>
        /// <param name="value">The list to write.</param>
        /// <param name="options">The serializer options, passed on to write each entry.</param>
        public override void Write(Utf8JsonWriter writer, List<LaunchProfile> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var profile in (value ?? []).Where(profile => profile is not null))
            {
                JsonSerializer.Serialize(writer, profile, options);
            }

            writer.WriteEndArray();
        }
    }
}
