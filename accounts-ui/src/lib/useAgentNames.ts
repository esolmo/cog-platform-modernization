import { useQuery } from '@tanstack/react-query';
import { getAgentHierarchy, listAgents } from '../api/accountsApi';
import type { AgentHierarchyNode } from '../types/accounts';

function flatten(node: AgentHierarchyNode, into = new Map<number, string>()): Map<number, string> {
  into.set(node.id, node.loginName);
  node.children.forEach((child) => flatten(child, into));
  return into;
}

/**
 * The agents' login names by id, for report filters and headings: an agent's own tree (itself
 * first), or every agent for staff (<paramref name="ownAgentId"/> null).
 */
export function useAgentNames(ownAgentId: number | null) {
  return useQuery({
    queryKey: ['agent-names', ownAgentId],
    queryFn: async () => (ownAgentId === null
      ? new Map((await listAgents()).map((agent) => [agent.id, agent.loginName]))
      : flatten(await getAgentHierarchy(ownAgentId))),
    staleTime: 5 * 60_000,
  });
}
