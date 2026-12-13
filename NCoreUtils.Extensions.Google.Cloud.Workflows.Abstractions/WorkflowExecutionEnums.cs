namespace NCoreUtils.Google;

/// <summary>
/// Known values of <see cref="WorkflowExecution.State" />.
/// </summary>
public static class WorkflowExecutionState
{
    /// <summary>Invalid state.</summary>
    public const string Unspecified = "STATE_UNSPECIFIED";

    /// <summary>The execution is in progress.</summary>
    public const string Active = "ACTIVE";

    /// <summary>The execution finished successfully.</summary>
    public const string Succeeded = "SUCCEEDED";

    /// <summary>The execution failed with an error.</summary>
    public const string Failed = "FAILED";

    /// <summary>The execution was stopped intentionally.</summary>
    public const string Cancelled = "CANCELLED";

    /// <summary>Execution data is unavailable. See the <see cref="WorkflowExecution.StateError" /> field.</summary>
    public const string Unavailable = "UNAVAILABLE";

    /// <summary>Request has been placed in the backlog for processing at a later time.</summary>
    public const string Queued = "QUEUED";
}

/// <summary>
/// Known values of <see cref="WorkflowExecution.CallLogLevel" />.
/// </summary>
public static class WorkflowExecutionCallLogLevel
{
    /// <summary>No call logging level specified.</summary>
    public const string Unspecified = "CALL_LOG_LEVEL_UNSPECIFIED";

    /// <summary>Log all call steps within workflows, all call returns, and all exceptions raised.</summary>
    public const string LogAllCalls = "LOG_ALL_CALLS";

    /// <summary>Log only exceptions that are raised from call steps within workflows.</summary>
    public const string LogErrorsOnly = "LOG_ERRORS_ONLY";

    /// <summary>Explicitly log nothing.</summary>
    public const string LogNone = "LOG_NONE";
}

/// <summary>
/// Known values of <see cref="WorkflowExecution.ExecutionHistoryLevel" />.
/// </summary>
public static class WorkflowExecutionHistoryLevel
{
    /// <summary>The default/unset value.</summary>
    public const string Unspecified = "EXECUTION_HISTORY_LEVEL_UNSPECIFIED";

    /// <summary>Enable execution history basic feature.</summary>
    public const string Basic = "EXECUTION_HISTORY_BASIC";

    /// <summary>
    /// Enable execution history detailed feature (includes iteration progress and in-scope variable values).
    /// </summary>
    public const string Detailed = "EXECUTION_HISTORY_DETAILED";
}

/// <summary>
/// Known values of <see cref="WorkflowExecutionStateError.Type" />.
/// </summary>
public static class WorkflowExecutionStateErrorType
{
    /// <summary>No type specified.</summary>
    public const string Unspecified = "TYPE_UNSPECIFIED";

    /// <summary>Caused by an issue with KMS.</summary>
    public const string KmsError = "KMS_ERROR";
}
