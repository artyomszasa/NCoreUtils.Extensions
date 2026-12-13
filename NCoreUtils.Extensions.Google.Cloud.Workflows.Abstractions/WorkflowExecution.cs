using System.Text.Json.Serialization;

namespace NCoreUtils.Google;

/// <summary>
/// A running instance of a Workflow.
/// </summary>
public class WorkflowExecution(
    string? name = default,
    DateTimeOffset? createTime = default,
    DateTimeOffset? startTime = default,
    DateTimeOffset? endTime = default,
    string? duration = default,
    string? state = default,
    string? argument = default,
    string? result = default,
    WorkflowExecutionError? error = default,
    string? workflowRevisionId = default,
    string? callLogLevel = default,
    WorkflowExecutionStatus? status = default,
    IReadOnlyDictionary<string, string>? labels = default,
    WorkflowExecutionStateError? stateError = default,
    string? executionHistoryLevel = default)
{
    /// <summary>
    /// Output only. The resource name of the execution. Format:
    /// <c>projects/{project}/locations/{location}/workflows/{workflow}/executions/{execution}</c>
    /// </summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Name { get; } = name;

    /// <summary>
    /// Output only. Marks the creation of the execution.
    /// </summary>
    [JsonPropertyName("createTime")]
    [JsonConverter(typeof(Rfc3339DateTimeOffsetConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTimeOffset? CreateTime { get; } = createTime;

    /// <summary>
    /// Output only. Marks the beginning of execution. Note that this will be the same as <see cref="CreateTime" />
    /// for executions that start immediately.
    /// </summary>
    [JsonPropertyName("startTime")]
    [JsonConverter(typeof(Rfc3339DateTimeOffsetConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTimeOffset? StartTime { get; } = startTime;

    /// <summary>
    /// Output only. Marks the end of execution, successful or not.
    /// </summary>
    [JsonPropertyName("endTime")]
    [JsonConverter(typeof(Rfc3339DateTimeOffsetConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTimeOffset? EndTime { get; } = endTime;

    /// <summary>
    /// Output only. Measures the duration of the execution (duration in seconds with up to nine fractional
    /// digits, ending with 's', e.g. <c>"3.5s"</c>).
    /// </summary>
    [JsonPropertyName("duration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Duration { get; } = duration;

    /// <summary>
    /// Output only. Current state of the execution. See <see cref="WorkflowExecutionState" /> for known values.
    /// </summary>
    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? State { get; } = state;

    /// <summary>
    /// Input parameters of the execution represented as a JSON string. The size limit is 32KB.
    /// </summary>
    [JsonPropertyName("argument")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Argument { get; } = argument;

    /// <summary>
    /// Output only. Output of the execution represented as a JSON string. The value can only be present if the
    /// execution's state is <see cref="WorkflowExecutionState.Succeeded" />.
    /// </summary>
    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Result { get; } = result;

    /// <summary>
    /// Output only. The error which caused the execution to finish prematurely. The value is only present if the
    /// execution's state is <see cref="WorkflowExecutionState.Failed" /> or
    /// <see cref="WorkflowExecutionState.Cancelled" />.
    /// </summary>
    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorkflowExecutionError? Error { get; } = error;

    /// <summary>
    /// Output only. Revision of the workflow this execution is using.
    /// </summary>
    [JsonPropertyName("workflowRevisionId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? WorkflowRevisionId { get; } = workflowRevisionId;

    /// <summary>
    /// The call logging level associated to this execution. See <see cref="WorkflowExecutionCallLogLevel" /> for
    /// known values.
    /// </summary>
    [JsonPropertyName("callLogLevel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? CallLogLevel { get; } = callLogLevel;

    /// <summary>
    /// Output only. Status tracks the current steps and progress data of this execution.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorkflowExecutionStatus? Status { get; } = status;

    /// <summary>
    /// Labels associated with this execution. Labels can contain at most 64 entries. Keys and values can be no
    /// longer than 63 characters and can only contain lowercase letters, numeric characters, underscores, and
    /// dashes. Label keys must start with a letter. International characters are allowed. By default, labels are
    /// inherited from the workflow but are overridden by any labels associated with the execution.
    /// </summary>
    [JsonPropertyName("labels")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyDictionary<string, string>? Labels { get; } = labels;

    /// <summary>
    /// Output only. Error regarding the state of the Execution resource. For example, this field will have error
    /// details if the execution data is unavailable due to revoked KMS key permissions.
    /// </summary>
    [JsonPropertyName("stateError")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorkflowExecutionStateError? StateError { get; } = stateError;

    /// <summary>
    /// Optional. Describes the execution history level to apply to this execution. If not specified, the
    /// execution history level is determined by its workflow's execution history level. See
    /// <see cref="WorkflowExecutionHistoryLevel" /> for known values.
    /// </summary>
    [JsonPropertyName("executionHistoryLevel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? ExecutionHistoryLevel { get; } = executionHistoryLevel;
}
