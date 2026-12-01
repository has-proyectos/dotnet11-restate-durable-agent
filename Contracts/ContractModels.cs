namespace RestateAgentNet11.Contracts;

public record ClauseAnalysisRequest(
    string ClientName,
    string ClauseText
);

public record RiskAssessment(
    string Severity,
    string Summary,
    string Recommendation
);

public record AgentWorkflowSnapshot(
    string CurrentStage,
    string ClientName,
    RiskAssessment? Assessment,
    string? FinalVerdict,
    DateTimeOffset LastUpdatedUtc
);
