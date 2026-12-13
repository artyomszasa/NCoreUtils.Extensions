using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace NCoreUtils.Google;

public interface IWorkflowsExecutionApiV1
{
    /// <summary>
    /// Cancels an execution of the given execution.
    /// </summary>
    /// <param name="projectId">Project ID.</param>
    /// <param name="location">Location.</param>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cancelled execution.</returns>
    Task<WorkflowExecution> CancelAsync(
        string projectId,
        string location,
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Creates a new execution using the latest revision of the given workflow.
    /// </summary>
    /// <param name="projectId">Project ID.</param>
    /// <param name="location">Location.</param>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution data.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created execution.</returns>
    Task<WorkflowExecution> CreateAsync(
        string projectId,
        string location,
        string workflow,
        WorkflowExecution execution,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Deletes all step entries for an execution.
    /// </summary>
    /// <param name="projectId">Project ID.</param>
    /// <param name="location">Location.</param>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeleteExecutionHistoryAsync(
        string projectId,
        string location,
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );


    /// <summary>
    /// Returns an execution of the given name.
    /// </summary>
    /// <param name="projectId">Project ID.</param>
    /// <param name="location">Location.</param>
    /// <param name="workflow">Workflow ID.</param>
    /// <param name="execution">Execution ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<WorkflowExecution> GetAsync(
        string projectId,
        string location,
        string workflow,
        string execution,
        CancellationToken cancellationToken = default
    );

    // FIXME: list
}