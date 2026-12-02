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

    // Contador en memoria para simular que la IA falla en el 1er intento de la Cláusula 3 y triunfa en el reintento
    private static int _clause3Attempts = 0;

    [Handler]
    public async Task<AgentWorkflowSnapshot> EvaluateContractBatch(ObjectContext ctx, ContractBatchRequest request)
    {
        _clause3Attempts = 0;
        var total = request.Clauses.Count;
        var initialList = request.Clauses
            .Select((c, i) => new ClauseResult(i + 1, c, "PENDING", "Esperando inferencia...", "PROCESSING"))
            .ToList();

        ctx.Set(ClientKey, request.ClientName);
        ctx.Set(TotalKey, total);
        ctx.Set(ResultsKey, initialList);
        ctx.Set(StageKey, "1_PARALLEL_AI_ANALYSIS");
        ctx.Set(EventMsgKey, $"Iniciando análisis paralelo de {total} cláusulas con Ollama...");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        // FAN-OUT PARALELO: Ejecuta las 5 cláusulas concurrentemente en bloques durables independientes
        var tasks = request.Clauses.Select(async (clause, index) =>
        {
            int clauseNum = index + 1;

            return await ctx.Run($"analyze-clause-{clauseNum}", async () =>
            {
                // Simulación de fallo transitorio de IA en la Cláusula #3 (primer intento)
                if (request.SimulateAiGlitchOnClause3 && clauseNum == 3 && Interlocked.Increment(ref _clause3Attempts) == 1)
                {
                    WriteHighlightedLog($" 🔴 [FALLO IA - CLÁUSULA #{clauseNum}] Timeout/Error simulado del LLM. Restate reintentará solo este bloque... ");
                    throw new HttpRequestException($"Simulated LLM Inference Timeout on Clause #{clauseNum}");
                }

                WriteHighlightedLog($" 🟢 [CLÁUSULA #{clauseNum}/{total}] Invocando Ollama (qwen2.5:0.5b)... ");

                var prompt = $"""
                    Analiza esta cláusula contractual y responde estrictamente en formato: SEVERIDAD|RESUMEN
                    Donde SEVERIDAD sea LOW, MEDIUM o CRITICAL. Máximo 12 palabras en RESUMEN.
                    Cláusula: {clause}
                    """;

                var response = await chatClient.GetResponseAsync(prompt);
                var parts = response.Text.Split('|');

                return new ClauseResult(
                    Index: clauseNum,
                    ClauseText: clause,
                    Severity: parts.ElementAtOrDefault(0)?.Trim() ?? "HIGH",
                    Summary: parts.ElementAtOrDefault(1)?.Trim() ?? response.Text.Trim(),
                    Status: "COMPLETED"
                );
            });
        }).ToList();

        // FAN-IN: Espera a que las 5 cláusulas durables terminen (con reintentos automáticos si alguna falló)
        var completedResults = (await Task.WhenAll(tasks)).OrderBy(r => r.Index).ToList();

        ctx.Set(ResultsKey, completedResults);
        ctx.Set(StageKey, "2_CHECKPOINT_SAVED");
        ctx.Set(EventMsgKey, $"✅ {total}/{total} cláusulas guardadas en Restate. Pausa durable (10s) para probar caída de servidor .NET...");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        await ctx.Run("log-checkpoint", () =>
        {
            WriteHighlightedLog(" ⚠️ [CHECKPOINT GUARDADO] 5/5 cláusulas persistidas. Puedes matar el servidor .NET ahora... ");
            return Task.CompletedTask;
        });

        // Pausa durable de 10s para permitir simular caída abrupta del proceso .NET
        await ctx.Sleep(TimeSpan.FromSeconds(50));

        // PASO FINAL DURABLE: Consolidar veredicto ejecutivo
        var verdict = await ctx.Run("llm-executive-verdict", async () =>
        {
            WriteHighlightedLog(" 🔵 [VEREDICTO FINAL] Generando dictamen ejecutivo consolidado... ");
            var criticalCount = completedResults.Count(r => r.Severity.Contains("CRITICAL", StringComparison.OrdinalIgnoreCase));
            var prompt = $"Eres Director Legal. De {total} cláusulas evaluadas, {criticalCount} son críticas. Emite un veredicto ejecutivo (APROBAR / RECHAZAR / NEGOCIAR) en máximo 15 palabras.";
            var response = await chatClient.GetResponseAsync(prompt);
            return response.Text.Trim();
        });

        ctx.Set(VerdictKey, verdict);
        ctx.Set(StageKey, "3_COMPLETED");
        ctx.Set(EventMsgKey, " Auditoría completa finalizada y consolidada en estado durable.");
        ctx.Set(UpdatedAtKey, DateTimeOffset.UtcNow);

        WriteHighlightedLog(" ✅ [COMPLETADO] Auditoría de 5 cláusulas finalizada con éxito. ");

        return new AgentWorkflowSnapshot(
            CurrentStage: "3_COMPLETED",
            ClientName: request.ClientName,
            TotalClauses: total,
            CompletedClauses: completedResults.Count,
            Results: completedResults,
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
