using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NCoreUtils.Google;

namespace NCoreUtils;

public static class GoogleWorkflowsClientExtensions
{
    public static Task<WorkflowExecution> CreateAsync(
        this IGoogleWorkflowsClient client,
        string workflow,
        string argument,
        CancellationToken cancellationToken = default)
        => client.CreateAsync(
            workflow,
            new WorkflowExecution(argument: argument),
            cancellationToken
        );

    public static Task<WorkflowExecution> CreateAsync<T>(
        this IGoogleWorkflowsClient client,
        string workflow,
        T argument,
        JsonTypeInfo<T> argumentTypeInfo,
        CancellationToken cancellationToken = default)
        where T : notnull
        => client.CreateAsync(
            workflow,
            JsonSerializer.Serialize(argument, argumentTypeInfo),
            cancellationToken
        );
}
