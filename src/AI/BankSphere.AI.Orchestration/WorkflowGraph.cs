using BankSphere.AI.Application;
using Microsoft.Agents.AI.Workflows;

namespace BankSphere.AI.Orchestration;

internal static class WorkflowGraph
{
    internal static async Task<TOutput[]> ReadOutputsAsync<TInput, TOutput>(Workflow graph, TInput input, CancellationToken token)
        where TInput : notnull
    {
        var result = await InProcessExecution.RunAsync(graph, input, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        var outputs = new List<TOutput>();
        foreach (var message in result.NewEvents)
        {
            if (message is ExecutorFailedEvent { Data: Exception failure })
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            if (message is WorkflowErrorEvent error)
            {
                if (error.Exception is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.Exception);
                throw new InvestigationWorkflowException(502, "workflow.execution_failed");
            }
            if (message is WorkflowOutputEvent { Data: TOutput output })
                outputs.Add(output);
        }
        return outputs.ToArray();
    }
}
