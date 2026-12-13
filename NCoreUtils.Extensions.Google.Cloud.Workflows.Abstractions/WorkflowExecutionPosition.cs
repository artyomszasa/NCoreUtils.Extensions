using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// Position contains source position information about the stack trace element such as line number, column
/// number and length of the code block in bytes.
/// </summary>
public class WorkflowExecutionPosition(
    long? line = default,
    long? column = default,
    long? length = default)
{
    /// <summary>
    /// The source code line number the current instruction was generated from.
    /// </summary>
    [JsonPropertyName("line")]
    [JsonConverter(typeof(PermssiveNullableInt64Converter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long? Line { get; } = line;

    /// <summary>
    /// The source code column position (of the line) the current instruction was generated from.
    /// </summary>
    [JsonPropertyName("column")]
    [JsonConverter(typeof(PermssiveNullableInt64Converter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long? Column { get; } = column;

    /// <summary>
    /// The number of bytes of source code making up this stack trace element.
    /// </summary>
    [JsonPropertyName("length")]
    [JsonConverter(typeof(PermssiveNullableInt64Converter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long? Length { get; } = length;
}
