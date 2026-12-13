using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// A collection of stack elements (frames) where an error occurred.
/// </summary>
public class WorkflowExecutionStackTrace(IReadOnlyList<WorkflowExecutionStackTraceElement>? elements = default)
{
    /// <summary>
    /// An array of stack elements.
    /// </summary>
    [JsonPropertyName("elements")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<WorkflowExecutionStackTraceElement>? Elements { get; } = elements;
}
