using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// A single stack element (frame) where an error occurred.
/// </summary>
public class WorkflowExecutionStackTraceElement(
    string? step = default,
    string? routine = default,
    WorkflowExecutionPosition? position = default)
{
    /// <summary>
    /// The step the error occurred at.
    /// </summary>
    [JsonPropertyName("step")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Step { get; } = step;

    /// <summary>
    /// The routine where the error occurred.
    /// </summary>
    [JsonPropertyName("routine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Routine { get; } = routine;

    /// <summary>
    /// The source position information of the stack trace element.
    /// </summary>
    [JsonPropertyName("position")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorkflowExecutionPosition? Position { get; } = position;
}
