using System.ClientModel;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.AI;
using OpenAI;
using Restate.Sdk.Hosting;
using RestateAgentNet11.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

// Restate se comunica mediante HTTP/2 sin TLS (h2c)
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MinRequestBodyDataRate = null;
    options.ListenAnyIP(9080, listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http2;
    });
});

// Cliente de IA local 100% autónomo (Ollama compatible con OpenAI, cero tokens)
var ollamaEndpoint = new Uri("http://localhost:11434/v1");

IChatClient chatClient = new OpenAIClient(
    new ApiKeyCredential("ollama"),
    new OpenAIClientOptions { Endpoint = ollamaEndpoint }
).GetChatClient("qwen2.5:0.5b").AsIChatClient();

builder.Services.AddSingleton(chatClient);
builder.Services.AddRestate(restate =>
{
    restate.AddService<ContractReviewObject>();
});

var app = builder.Build();
app.MapRestate();
app.Run();
