using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using NCoreUtils.Google.Proto;
using NCoreUtils.Proto;
using NCoreUtils.Proto.Internal;
using HttpMethod = System.Net.Http.HttpMethod;

namespace NCoreUtils.Google;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(JsonRootWorkflowsExecutionApiV1Info))]
internal partial class WorkflowsExecutionApiV1SerializerContext : JsonSerializerContext { }

[ProtoClient(typeof(WorkflowsExecutionApiV1Info), typeof(WorkflowsExecutionApiV1SerializerContext))]
public partial class WorkflowsExecutionApiV1Client
{
    private readonly struct StringEsc(bool shouldEscape, string? source, bool noSep)
    {
        public static implicit operator StringEsc(string? source)
            => new(false, source, false);

        public bool ShouldEscape { get; } = shouldEscape;

        public string? Source { get; } = source;

        public bool NoSep { get; } = noSep;

        public void Deconstruct(out bool shouldEscape, out string? source)
        {
            shouldEscape = ShouldEscape;
            source = Source;
        }
    }

    public const string HttpClientConfigurationName = nameof(WorkflowsExecutionApiV1Client);

    private static WorkflowsExecutionApiV1SerializerContext SerializerContext { get; } = WorkflowsExecutionApiV1SerializerContext.Default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static StringEsc Esc(string? source, bool noSep = false)
        => new(true, source, noSep);

#if NET6_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static string UriJoin(params ReadOnlySpan<StringEsc> segments)
    {
        var buffer = ArrayPool<char>.Shared.Rent(4096);
        try
        {
            var builder = new SpanBuilder(buffer);
            var enumerator = segments.GetEnumerator();
            if (enumerator.MoveNext())
            {
                AppendSegment(ref builder, enumerator.Current);
            }
            while (enumerator.MoveNext())
            {
                var segment = enumerator.Current;
                if (!segment.NoSep)
                {
                    builder.Append('/');
                }
                AppendSegment(ref builder, in segment);
            }
            return builder.ToString();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void AppendSegment(ref SpanBuilder builder, in StringEsc segment)
        {
            var (shouldEscape, value) = segment;
            if (shouldEscape)
            {
#if NET6_0_OR_GREATER
                builder.AppendUriEscaped(value ?? string.Empty);
#else
                builder.Append(Uri.EscapeDataString(value ?? string.Empty));
#endif
            }
            else
            {
                builder.Append(value ?? string.Empty);
            }
        }
    }

    private HttpRequestMessage CreateCancelRequest(string projectId, string location, string workflow, string execution)
    {
        var requestUri = UriJoin(
            GetCachedMethodPath(Methods.Cancel),

            Esc(projectId),
            "locations",
            Esc(location),
            "workflows",
            Esc(workflow),
            "executions",
            Esc(execution)
        );
        var req = new HttpRequestMessage(HttpMethod.Post, $"{requestUri}:cancel");
        req.SetRequiredGcpScope("https://www.googleapis.com/auth/cloud-platform");
        return req;
    }

    private HttpRequestMessage CreateCreateRequest(string projectId, string location, string workflow, WorkflowExecution execution)
    {
        var requestUri = UriJoin(
            GetCachedMethodPath(Methods.Create),
            Esc(projectId),
            "locations",
            Esc(location),
            "workflows",
            Esc(workflow),
            "executions"
        );
        var req = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = ProtoJsonContent.Create(
                execution,
                SerializerContext.WorkflowExecution,
                default
            )
        };
        req.SetRequiredGcpScope("https://www.googleapis.com/auth/cloud-platform");
        return req;
    }

    private HttpRequestMessage CreateDeleteExecutionHistoryRequest(
        string projectId,
        string location,
        string workflow,
        string execution)
    {
        var requestUri = UriJoin(
            GetCachedMethodPath(Methods.DeleteExecutionHistory),
            Esc(projectId),
            "locations",
            Esc(location),
            "workflows",
            Esc(workflow),
            "executions",
            Esc(execution)
        );
        var req = new HttpRequestMessage(HttpMethod.Post, $"{requestUri}:deleteExecutionHistory");
        req.SetRequiredGcpScope("https://www.googleapis.com/auth/cloud-platform");
        return req;
    }

    private HttpRequestMessage CreateGetRequest(
        string projectId,
        string location,
        string workflow,
        string execution)
    {
        var requestUri = UriJoin(
            GetCachedMethodPath(Methods.Get),
            Esc(projectId),
            "locations",
            Esc(location),
            "workflows",
            Esc(workflow),
            "executions",
            Esc(execution)
        );
        var req = new HttpRequestMessage(HttpMethod.Get, requestUri);
        req.SetRequiredGcpScope("https://www.googleapis.com/auth/cloud-platform");
        return req;
    }

    protected override ValueTask HandleErrors(HttpResponseMessage response, CancellationToken cancellationToken)
        => response.HandleGoogleCloudErrorResponseAsync(cancellationToken);
}