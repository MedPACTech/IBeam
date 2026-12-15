namespace IBeam.Ai;

public sealed class DefaultAgentToolAccessPolicy : IAgentToolAccessPolicy
{
    public ValueTask<AgentToolAccessResult> CanAccessAsync(
        AgentToolContext context,
        AgentToolDefinition tool,
        CancellationToken cancellationToken = default)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return ValueTask.FromResult(AgentToolAccessResult.Deny("The current request is not authenticated."));

        if (tool.RequiredScopes.Count == 0)
            return ValueTask.FromResult(AgentToolAccessResult.Allow());

        return ValueTask.FromResult(CredentialGrantClaims.HasAnyGrant(context.User, tool.RequiredScopes)
            ? AgentToolAccessResult.Allow()
            : AgentToolAccessResult.Deny("The current agent is not allowed to call this tool."));
    }
}
