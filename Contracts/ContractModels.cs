namespace RestateAgentNet11.Contracts;

public record ContractBatchRequest(
    string ClientName,
    List<string> Clauses,
    bool SimulateAiGlitchOnClause3 = true
);

public record ClauseResult(
    int Index,
    string ClauseText,
    string Severity,
    string Summary,
    string Status // "COMPLETED" | "FAILED_RETRYING"
);

public record AgentWorkflowSnapshot(
    string CurrentStage,
    string ClientName,
    int TotalClauses,
    int CompletedClauses,
    List<ClauseResult> Results,
    string? FinalVerdict,
    string? LastEventMessage,
    DateTimeOffset LastUpdatedUtc
);

