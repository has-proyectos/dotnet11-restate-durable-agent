using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Restate.Sdk;
using RestateAgentNet11.Contracts;

namespace RestateAgentNet11.Services;

[VirtualObject]
public class ContractReviewObject(IChatClient chatClient)
{
    private static readonly StateKey<string> StageKey = new("workflow_stage");
    private static readonly StateKey<string> ClientKey = new("client_name");
    private static readonly StateKey<RiskAssessment> RiskKey = new("risk_assessment");
    private static readonly StateKey<string> VerdictKey = new("final_verdict");
    private static readonly StateKey<DateTimeOffset> UpdatedAtKey = new("updated_at");

    [Handler]
    public async Task<AgentWorkflowSnapshot> EvaluateClause(ObjectContext ctx, ClauseAnalysisRequest request)
    {
        ctx.Set(ClientKey, request.ClientName);
        ctx.Set(StageKey, "1_ANALYZING_RISK");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        // PASO 1 DURABLE: Si el servidor muere después de este bloque, Restate NO vuelve a llamar al LLM
        var assessment = await ctx.Run("llm-extract-risk", async () =>
        {
            ctx.Logger.LogInformation("\e[1;92m🟢 [PASO 1] Invocando LLM local (Ollama qwen2.5:0.5b) para analizar riesgos de {Client}...\e[0m", request.ClientName);

            var prompt = $"""
                Analiza esta cláusula contractual y responde estrictamente en formato: SEVERIDAD|RESUMEN|RECOMENDACION
                Donde SEVERIDAD sea LOW, MEDIUM o CRITICAL. Máximo 12 palabras por campo.
                Cláusula: {request.ClauseText}
                """;

            var response = await chatClient.GetResponseAsync(prompt);
            var parts = response.Text.Split('|');

            return new RiskAssessment(
                Severity: parts.Length > 0 ? parts[0].Trim() : "HIGH",
                Summary: parts.Length > 1 ? parts[1].Trim() : response.Text,
                Recommendation: parts.Length > 2 ? parts[2].Trim() : "Revisar con equipo legal"
            );
        });

        ctx.Set(RiskKey, assessment);
        ctx.Set(StageKey, "2_AWAITING_FINAL_DECISION");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        // Pausa durable para simular caída abrupta del servidor
        ctx.Logger.LogWarning("\e[1;93m⚠️ [CHECKPOINT GUARDADO] Presiona Ctrl+C ahora para matar el servidor y probar la resiliencia...\e[0m");
        await ctx.Sleep(TimeSpan.FromSeconds(8));

        // PASO 2 DURABLE: Toma el estado persistido y genera el veredicto ejecutivo
        var verdict = await ctx.Run("llm-executive-verdict", async () =>
        {
            ctx.Logger.LogInformation("\e[1;96m🔵 [PASO 2] Recuperando estado previo y generando veredicto ejecutivo...\e[0m");

            var prompt = $"Eres un Director Legal. Dado un riesgo {assessment.Severity} ({assessment.Summary}), emite un veredicto final (APROBAR / RECHAZAR / NEGOCIAR) en máximo 15 palabras.";
            var response = await chatClient.GetResponseAsync(prompt);
            return response.Text.Trim();
        });

        ctx.Set(VerdictKey, verdict);
        ctx.Set(StageKey, "3_COMPLETED");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        ctx.Logger.LogInformation("\e[1;95m✅ [COMPLETADO] Flujo finalizado y estado consolidado.\e[0m");

        return new AgentWorkflowSnapshot(
            CurrentStage: "3_COMPLETED",
            ClientName: request.ClientName,
            Assessment: assessment,
            FinalVerdict: verdict,
            LastUpdatedUtc: DateTimeOffset.UtcNow
        );
    }

    [SharedHandler]
    public async Task<AgentWorkflowSnapshot> GetStatus(SharedObjectContext ctx) => new(
        CurrentStage: await ctx.Get(StageKey) ?? "NOT_STARTED",
        ClientName: await ctx.Get(ClientKey) ?? "UNKNOWN",
        Assessment: await ctx.Get(RiskKey),
        FinalVerdict: await ctx.Get(VerdictKey),
        LastUpdatedUtc: await ctx.Get(UpdatedAtKey)
    );
}
