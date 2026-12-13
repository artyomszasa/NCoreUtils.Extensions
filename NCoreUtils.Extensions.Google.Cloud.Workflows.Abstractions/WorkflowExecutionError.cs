using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// Error describes why the execution was abnormally terminated.
/// </summary>
public class WorkflowExecutionError(
    string? payload = default,
    string? context = default,
    WorkflowExecutionStackTrace? stackTrace = default)
{
    /// <summary>
    /// Error message and data returned represented as a JSON string.
    /// </summary>
    [JsonPropertyName("payload")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Payload { get; } = payload;

    /// <summary>
    /// Human-readable stack trace string.
    /// </summary>
    [JsonPropertyName("context")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Context { get; } = context;

    /// <summary>
    /// Stack trace with detailed information of where error was generated.
    /// </summary>
    [JsonPropertyName("stackTrace")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorkflowExecutionStackTrace? StackTrace { get; } = stackTrace;
}
