using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// Represents a step of the workflow this execution is running.
/// </summary>
public class WorkflowExecutionStep(
    string? routine = default,
    string? step = default)
{
    /// <summary>
    /// Name of a routine within the workflow.
    /// </summary>
    [JsonPropertyName("routine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Routine { get; } = routine;

    /// <summary>
    /// Name of a step within the routine.
    /// </summary>
    [JsonPropertyName("step")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Step { get; } = step;
}
