using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NCoreUtils.Google;

namespace NCoreUtils;

public static class ServiceCollectionGoogleWorkflowsExtensions
{
    public const string DefaultGoogleWorkflowsServiceEndpoint = "https://workflowexecutions.googleapis.com";

    public static IServiceCollection AddWorkflowsExecutionApiV1Client(
        this IServiceCollection services,
        ServiceAccountCredentialData credentials,
        string? endpoint = default,
        bool configureHttpClient = true)
    {
        if (configureHttpClient)
        {
            services.TryAddTransient<InjectGoogleAccessTokenHandler>();
            services.AddHttpClient(WorkflowsExecutionApiV1Client.HttpClientConfigurationName)
                .AddHttpMessageHandler<InjectGoogleAccessTokenHandler>();
        }
        return services
            .AddGoogleCloudServiceAccount(credentials)
            .AddWorkflowsExecutionApiV1Client(endpoint ?? DefaultGoogleWorkflowsServiceEndpoint, WorkflowsExecutionApiV1Client.HttpClientConfigurationName);
    }

    public static IServiceCollection AddWorkflowsExecutionApiV1Client(
        this IServiceCollection services,
        string? endpoint = default,
        bool configureHttpClient = true)
        => services.AddWorkflowsExecutionApiV1Client(
            credentials: ServiceAccountCredentialData.ReadDefaultAsync(CancellationToken.None).GetAwaiter().GetResult(),
            endpoint: endpoint,
            configureHttpClient: configureHttpClient
        );

    private static IServiceCollection AddGoogleWorkflowsClientWithoutDependencies(
        this IServiceCollection services,
        string projectId,
        string location)
        => services.AddSingleton<IGoogleWorkflowsClient>(serviceProvider => new GoogleWorkflowsClient(
            api: serviceProvider.GetRequiredService<IWorkflowsExecutionApiV1>(),
            projectId: projectId,
            location: location
        ));

    public static IServiceCollection AddGoogleWorkflowsClient(
        this IServiceCollection services,
        string projectId,
        string location,
        ServiceAccountCredentialData credentials,
        bool configureHttpClient = true)
        => services
            .AddWorkflowsExecutionApiV1Client(credentials, default, configureHttpClient)
            .AddGoogleWorkflowsClientWithoutDependencies(projectId, location);

    public static IServiceCollection AddGoogleWorkflowsClient(
        this IServiceCollection services,
        string projectId,
        string location,
        bool configureHttpClient = true)
        => services
            .AddWorkflowsExecutionApiV1Client(default, configureHttpClient)
            .AddGoogleWorkflowsClientWithoutDependencies(projectId, location);
}