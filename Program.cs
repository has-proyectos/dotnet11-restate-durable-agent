using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.AI;
using OpenAI;
using Restate.Sdk.Hosting;
using RestateAgentNet11.Services;



var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Logging.AddFilter("Restate.Invocation", LogLevel.Warning);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MinRequestBodyDataRate = null;

    // Puerto 9080: Canal interno HTTP/2 (h2c) para Restate Server
    options.ListenAnyIP(9080, listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http2;
    });

    // Puerto 9085: Interfaz Web HTTP/1.1 para el Demo Visual
    options.ListenAnyIP(9085, listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http1;
    });
});

// Cliente de IA local 100% autónomo (Ollama compatible con OpenAI, cero tokens)
var ollamaEndpoint = new Uri("http://localhost:11434/v1");

IChatClient chatClient = new OpenAIClient(
    new ApiKeyCredential("ollama"),
    new OpenAIClientOptions
    {
        Endpoint = ollamaEndpoint,
        NetworkTimeout = TimeSpan.FromMinutes(5),
        // Delegamos los reintentos 100% a Restate para evitar tormentas de reintentos en memoria
        RetryPolicy = new ClientRetryPolicy(maxRetries: 0)
    }
).GetChatClient("qwen2.5:0.5b").AsIChatClient();

builder.Services.AddSingleton(chatClient);
builder.Services.AddRestate(restate =>
{
    restate.AddService<ContractReviewObject>();
});

builder.Services.AddHttpClient("RestateIngress", client =>
{
    client.BaseAddress = new Uri("http://localhost:8080");
    client.Timeout = TimeSpan.FromMinutes(5);
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Endpoints puente para el Demo Visual
app.MapPost("/api/demo/evaluate/{contractId}", async (string contractId, HttpRequest req, IHttpClientFactory factory) =>
{
    var client = factory.CreateClient("RestateIngress");
    using var body = new StreamContent(req.Body);
    body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    var res = await client.PostAsync($"/ContractReviewObject/{contractId}/EvaluateContractBatch", body);
    return Results.Content(await res.Content.ReadAsStringAsync(), "application/json");
});

app.MapGet("/api/demo/status/{contractId}", async (string contractId, IHttpClientFactory factory) =>
{
    var client = factory.CreateClient("RestateIngress");
    var res = await client.PostAsync($"/ContractReviewObject/{contractId}/GetStatus", null);
    return Results.Content(await res.Content.ReadAsStringAsync(), "application/json");
});

// Endpoint de Chaos Engineering: mata abruptamente el proceso .NET para probar recuperación
app.MapPost("/api/demo/crash", () =>
{
    _ = Task.Run(async () =>
    {
        await Task.Delay(300);
        Environment.Exit(1);
    });
    return Results.Ok(new { status = "CRASHING_PROCESS" });
});

// Auto-registro automático en Restate Server al iniciar Kestrel
app.Lifetime.ApplicationStarted.Register(() =>
{
    _ = Task.Run(async () =>
    {
        await Task.Delay(1500);
        try
        {
            using var http = new HttpClient();
            var payload = new { uri = "http://host" + ".docker.internal:9080" };
            var res = await http.PostAsJsonAsync("http://localhost:9070/deployments", payload);
            Console.WriteLine(res.IsSuccessStatusCode
                ? "✅ Servicio registrado automáticamente en Restate Server."
                : $"⚠️ Registro en Restate: {res.StatusCode}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Esperando a Restate Server: {ex.Message}");
        }
    });
});

app.MapRestate();
app.Run();
