using NCoreUtils.Proto;
using HttpMethod = NCoreUtils.Proto.HttpMethod;

namespace NCoreUtils.Google.Proto;

[ProtoInfo(typeof(IWorkflowsExecutionApiV1), Path = "")]
[ProtoMethodInfo(nameof(IWorkflowsExecutionApiV1.CancelAsync), HttpMethod = HttpMethod.Post, Path = "v1/projects", Input = InputType.Custom)]
[ProtoMethodInfo(nameof(IWorkflowsExecutionApiV1.CreateAsync), HttpMethod = HttpMethod.Post, Path = "v1/projects", Input = InputType.Custom)]
[ProtoMethodInfo(nameof(IWorkflowsExecutionApiV1.DeleteExecutionHistoryAsync), HttpMethod = HttpMethod.Post, Path = "v1/projects", Input = InputType.Custom)]
[ProtoMethodInfo(nameof(IWorkflowsExecutionApiV1.GetAsync), HttpMethod = HttpMethod.Get, Path = "v1/projects", Input = InputType.Custom)]
public sealed partial class WorkflowsExecutionApiV1Info { }