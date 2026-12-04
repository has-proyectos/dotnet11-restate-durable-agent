using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Restate.Sdk;
using RestateAgentNet11.Contracts;

namespace RestateAgentNet11.Services;

[VirtualObject]
public class ContractReviewObject(IChatClient chatClient)
{
    private static readonly StateKey<string> StageKey = new("workflow_stage");
    private static readonly StateKey<string> ClientKey = new("client_name");
    private static readonly StateKey<int> TotalKey = new("total_clauses");
    private static readonly StateKey<List<ClauseResult>> ResultsKey = new("clause_results");
    private static readonly StateKey<string> VerdictKey = new("final_verdict");
    private static readonly StateKey<string> EventMsgKey = new("last_event_msg");
    private static readonly StateKey<DateTimeOffset> UpdatedAtKey = new("updated_at");

    private static readonly ConcurrentDictionary<string, int> Clause3Attempts = new();

    [Handler]
    public async Task<AgentWorkflowSnapshot> EvaluateContractBatch(ObjectContext ctx, ContractBatchRequest request)
    {
        var total = request.Clauses.Count;
        var currentResults = request.Clauses
            .Select((c, i) => new ClauseResult(i + 1, c, "PENDING", "En cola de análisis...", "PROCESSING"))
            .ToList();

        ctx.Set(ClientKey, request.ClientName);
        ctx.Set(TotalKey, total);
        ctx.Set(ResultsKey, currentResults.ToList());
        ctx.Set(StageKey, "1_AI_CLAUSE_ANALYSIS");
        ctx.Set(EventMsgKey, $"Iniciando evaluación durable de {total} cláusulas con Ollama...");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        for (int i = 0; i < total; i++)
        {
            int clauseNum = i + 1;
            string clause = request.Clauses[i];

            var result = await ctx.Run($"analyze-clause-{clauseNum}", async () =>
            {
                if (request.SimulateAiGlitchOnClause3 && clauseNum == 3 && Clause3Attempts.AddOrUpdate(ctx.Key, 1, (_, c) => c + 1) == 1)
                {
                    WriteHighlightedLog($" 🔴 [FALLO IA - CLÁUSULA #{clauseNum}] Timeout simulado del LLM. Restate reintentará solo este bloque... ");
                    throw new HttpRequestException($"Tiempo de espera de LLM simulado en la cláusula #{clauseNum}");
                }

                WriteHighlightedLog($" 🟢 [CLÁUSULA #{clauseNum}/{total}] Invocando Ollama (qwen2.5:0.5b)... ");

                // Prompt One-Shot optimizado para modelos pequeños (0.5B)
                var prompt = $"""
                    Clasifica el riesgo legal para el cliente como CRITICAL, MEDIUM o LOW y explica brevemente por qué.
                    Ejemplo: CRITICAL - Exime de responsabilidad al proveedor dejando desprotegido al cliente.
                    Cláusula: {clause}
                    Respuesta:
                    """;

                var options = new ChatOptions { MaxOutputTokens = 40, Temperature = 0.1f };
                var response = await chatClient.GetResponseAsync(prompt, options);
                var raw = response.Text.Replace("Respuesta:", "").Trim();

                string severity = raw.StartsWith("CRITICAL", StringComparison.OrdinalIgnoreCase) ? "CRITICAL"
                                : raw.StartsWith("MEDIUM", StringComparison.OrdinalIgnoreCase) ? "MEDIUM"
                                : raw.StartsWith("LOW", StringComparison.OrdinalIgnoreCase) ? "LOW"
                                : "HIGH";

                // Limpia la palabra de severidad del inicio para dejar solo la justificación limpia
                var summary = raw
                    .Replace("CRITICAL", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("MEDIUM", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("LOW", "", StringComparison.OrdinalIgnoreCase)
                    .TrimStart(' ', '-', ':', '|', '.');

                if (string.IsNullOrWhiteSpace(summary))
                    summary = "Cláusula con impacto contractual directo que requiere revisión legal.";

                return new ClauseResult(
                    Index: clauseNum,
                    ClauseText: clause,
                    Severity: severity,
                    Summary: char.ToUpper(summary[0]) + summary[1..],
                    Status: "COMPLETED"
                );
            });

            currentResults[i] = result;
            ctx.Set(ResultsKey, currentResults.ToList());
            ctx.Set(EventMsgKey, $"Procesadas {clauseNum}/{total} cláusulas (Checkpoint #{clauseNum} guardado en Restate)...");
            ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);
        }

        ctx.Set(StageKey, "2_CHECKPOINT_SAVED");
        ctx.Set(EventMsgKey, $"✅ {total}/{total} cláusulas guardadas en Restate. Pausa durable (30s) para probar caída de servidor .NET...");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        await ctx.Run("log-checkpoint", () =>
        {
            WriteHighlightedLog($" ⚠️ [CHECKPOINT GUARDADO] {total}/{total} cláusulas persistidas. Puedes matar el servidor .NET ahora... ");
            return Task.CompletedTask;
        });

        await ctx.Sleep(TimeSpan.FromSeconds(30));

        // PASO FINAL DURABLE: Consolidar veredicto ejecutivo
        var verdict = await ctx.Run("llm-executive-verdict", async () =>
        {
            WriteHighlightedLog(" 🔵 [VEREDICTO FINAL] Generando dictamen ejecutivo consolidado... ");
            var highRiskCount = currentResults.Count(r => r.Severity is "CRITICAL" or "HIGH");
            var prompt = $"""
                Actúa como Director Legal de {request.ClientName}. Ya se auditaron las {total} cláusulas del contrato y se detectaron {highRiskCount} cláusulas de alto riesgo.
                Redacta el dictamen ejecutivo final empezando con RECHAZAR CONTRATO o NEGOCIAR CLÁUSULAS en máximo 18 palabras:
                """;
            var options = new ChatOptions { MaxOutputTokens = 45, Temperature = 0.1f };
            var response = await chatClient.GetResponseAsync(prompt, options);
            return response.Text.Trim();
        });

        ctx.Set(VerdictKey, verdict);
        ctx.Set(StageKey, "3_COMPLETED");
        ctx.Set(EventMsgKey, "Auditoría completa finalizada y consolidada en estado durable.");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        WriteHighlightedLog($" ✅ [COMPLETADO] Auditoría de {total} cláusulas finalizada con éxito. ");

        return new AgentWorkflowSnapshot(
            CurrentStage: "3_COMPLETED",
            ClientName: request.ClientName,
            TotalClauses: total,
            CompletedClauses: currentResults.Count,
            Results: currentResults,
            FinalVerdict: verdict,
            LastEventMessage: "Auditoría completa finalizada.",
            LastUpdatedUtc: DateTimeOffset.UtcNow
        );
    }

    [SharedHandler]
    public async Task<AgentWorkflowSnapshot> GetStatus(SharedObjectContext ctx)
    {
        var results = await ctx.Get(ResultsKey) ?? [];
        return new AgentWorkflowSnapshot(
            CurrentStage: await ctx.Get(StageKey) ?? "NOT_STARTED",
            ClientName: await ctx.Get(ClientKey) ?? "UNKNOWN",
            TotalClauses: await ctx.Get(TotalKey),
            CompletedClauses: results.Count(r => r.Status == "COMPLETED"),
            Results: results,
            FinalVerdict: await ctx.Get(VerdictKey),
            LastEventMessage: await ctx.Get(EventMsgKey) ?? "Listo para iniciar.",
            LastUpdatedUtc: await ctx.Get(UpdatedAtKey)
        );
    }

    private static void WriteHighlightedLog(string message)
    {
        Console.BackgroundColor = ConsoleColor.DarkGray;
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine();
        Console.WriteLine(message);
        Console.ResetColor();
        Console.WriteLine();
    }
}
