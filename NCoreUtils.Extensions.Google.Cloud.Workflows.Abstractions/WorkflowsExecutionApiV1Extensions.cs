using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace NCoreUtils.Google;

public static class WorkflowsExecutionApiV1Extensions
{
    public static Task<WorkflowExecution> CreateAsync(
        this IWorkflowsExecutionApiV1 api,
        string projectId,
        string location,
        string workflow,
        string argument,
        CancellationToken cancellationToken = default)
        => api.CreateAsync(
            projectId,
            location,
            workflow,
            new WorkflowExecution(argument: argument),
            cancellationToken
        );

    public static Task<WorkflowExecution> CreateAsync<T>(
        this IWorkflowsExecutionApiV1 api,
        string projectId,
        string location,
        string workflow,
        T argument,
        JsonTypeInfo<T> argumentTypeInfo,
        CancellationToken cancellationToken = default)
        where T : notnull
        => api.CreateAsync(
            projectId,
            location,
            workflow,
            JsonSerializer.Serialize(argument, argumentTypeInfo),
            cancellationToken
        );
}