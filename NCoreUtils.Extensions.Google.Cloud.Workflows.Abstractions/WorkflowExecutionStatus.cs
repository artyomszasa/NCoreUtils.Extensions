using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// Represents the current status of this execution.
/// </summary>
public class WorkflowExecutionStatus(IReadOnlyList<WorkflowExecutionStep>? currentSteps = default)
{
    /// <summary>
    /// A list of currently executing or last executed step names for the workflow execution currently running. If
    /// the workflow has succeeded or failed, this is the last attempted or executed step. Presently, if the current
    /// step is inside a subworkflow, the list only includes that step.
    /// </summary>
    [JsonPropertyName("currentSteps")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<WorkflowExecutionStep>? CurrentSteps { get; } = currentSteps;
}
