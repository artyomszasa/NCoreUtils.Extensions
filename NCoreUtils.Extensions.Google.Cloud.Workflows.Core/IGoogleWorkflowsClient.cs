using NCoreUtils.Google;

namespace NCoreUtils;

public interface IGoogleWorkflowsClient
{
    /// <summary>
    /// Cancels an execution of the given execution.
    /// </summary>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cancelled execution.</returns>
    Task<WorkflowExecution> CancelAsync(
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Creates a new execution using the latest revision of the given workflow.
    /// </summary>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution data.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created execution.</returns>
    Task<WorkflowExecution> CreateAsync(
        string workflow,
        WorkflowExecution execution,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Deletes all step entries for an execution.
    /// </summary>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeleteExecutionHistoryAsync(
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );


    /// <summary>
    /// Returns an execution of the given name.
    /// </summary>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<WorkflowExecution> GetAsync(
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );
}