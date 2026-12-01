using System.ClientModel;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.AI;
using OpenAI;
using Restate.Sdk.Hosting;
using RestateAgentNet11.Services;

var builder = WebApplication.CreateBuilder(args);

// Restate se comunica mediante HTTP/2 sin TLS (h2c)
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(9080, listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http2;
    });
});

var githubToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN")
    ?? throw new InvalidOperationException("GITHUB_TOKEN no encontrado.");

var endpoint = new Uri("https://models.github.ai/inference");

IChatClient chatClient = new OpenAIClient(
    new ApiKeyCredential(githubToken),
    new OpenAIClientOptions { Endpoint = endpoint }
).GetChatClient("openai/gpt-4o-mini").AsIChatClient();

builder.Services.AddSingleton(chatClient);
builder.Services.AddRestate(restate =>
{
    restate.AddService<ContractReviewObject>();
});

var app = builder.Build();
app.MapRestate();
app.Run();
