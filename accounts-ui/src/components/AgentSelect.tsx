interface AgentSelectProps {
  /** Agent ids and login names to choose from. */
  agents: [number, string][];
  /** The chosen agent id, or null for all of them. */
  value: number | null;
  onChange: (agentId: number | null) => void;
  /** True for staff, who see every agent; false for an agent's own tree. */
  allAgents: boolean;
  /** What the empty choice says, when not "All agents" / "All my agents". */
  emptyLabel?: string;
}

/** A report's agent filter. Hidden when there is only one agent to choose. */
export default function AgentSelect({ agents, value, onChange, allAgents, emptyLabel }: AgentSelectProps) {
  if (agents.length < 2) return null;
  return (
    <select
      aria-label="Agent"
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
      className="rounded-lg border border-gray-300 bg-white px-3 py-2 text-sm"
    >
      <option value="">{emptyLabel ?? (allAgents ? 'All agents' : 'All my agents')}</option>
      {agents.map(([id, login]) => <option key={id} value={id}>{login}</option>)}
    </select>
  );
}
