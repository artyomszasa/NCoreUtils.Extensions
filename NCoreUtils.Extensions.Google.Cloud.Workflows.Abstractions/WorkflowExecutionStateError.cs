using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// Describes an error related to the current state of the workflow execution.
/// </summary>
public class WorkflowExecutionStateError(
    string? details = default,
    string? type = default)
{
    /// <summary>
    /// Provides specifics about the error.
    /// </summary>
    [JsonPropertyName("details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Details { get; } = details;

    /// <summary>
    /// The type of this state error. See <see cref="WorkflowExecutionStateErrorType" /> for known values.
    /// </summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Type { get; } = type;
}
