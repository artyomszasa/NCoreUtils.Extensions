namespace NCoreUtils.Google;

public class GoogleWorkflowsClient(IWorkflowsExecutionApiV1 api, string projectId, string location)
    : IGoogleWorkflowsClient
{
    public Task<WorkflowExecution> CancelAsync(string workflow, string execution, CancellationToken cancellationToken = default)
        => api.CancelAsync(projectId, location, workflow, execution, cancellationToken);

    public Task<WorkflowExecution> CreateAsync(string workflow, WorkflowExecution execution, CancellationToken cancellationToken = default)
        => api.CreateAsync(projectId, location, workflow, execution, cancellationToken);

    public Task DeleteExecutionHistoryAsync(string workflow, string execution, CancellationToken cancellationToken = default)
        => api.DeleteExecutionHistoryAsync(projectId, location, workflow, execution, cancellationToken);

    public Task<WorkflowExecution> GetAsync(string workflow, string execution, CancellationToken cancellationToken = default)
        => api.GetAsync(projectId, location, workflow, execution, cancellationToken);
}