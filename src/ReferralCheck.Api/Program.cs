using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json.Serialization;
using FastEndpoints;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using Polly;
using Polly.Timeout;
using ReferralCheck.Api.Features.CheckReferral;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddFastEndpoints();

builder.Services.AddOptions<LlmOptions>()
    .BindConfiguration(LlmOptions.SectionName)
    .PostConfigure(options =>
    {
        var configuredEndpoint = builder.Configuration["Llm:Endpoint"];
        if (string.IsNullOrWhiteSpace(configuredEndpoint))
        {
            var discoveredEndpoint = builder.Configuration["services:llm:default:0"];
            if (!string.IsNullOrWhiteSpace(discoveredEndpoint))
            {
                options.Endpoint = discoveredEndpoint;
            }
        }
    });

var fhirHttpBuilder = builder.Services.AddHttpClient<IFhirClient, FhirClient>("fhir", client =>
{
    client.BaseAddress = new Uri("https+http://mockfhirapi");
});
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental in Microsoft.Extensions.Http.Resilience.
fhirHttpBuilder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
fhirHttpBuilder.AddStandardResilienceHandler(options =>
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
    options.Retry.MaxRetryAttempts = 1;
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
});

var llmHttpBuilder = builder.Services.AddHttpClient("llm", client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
});
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental in Microsoft.Extensions.Http.Resilience.
llmHttpBuilder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
llmHttpBuilder.AddResilienceHandler("llm-resilience", (pipeline, context) =>
{
    var options = context.ServiceProvider
        .GetRequiredService<IOptions<LlmOptions>>()
        .Value;

    pipeline.AddTimeout(TimeSpan.FromSeconds(options.TotalTimeoutSeconds));

    if (options.MaxRetryAttempts > 0)
    {
        pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = options.MaxRetryAttempts,
            BackoffType = DelayBackoffType.Exponential,
            Delay = TimeSpan.FromSeconds(1),
            UseJitter = true,
            ShouldRetryAfterHeader = true,
            ShouldHandle = args => ValueTask.FromResult(
                args.Outcome.Exception is not TimeoutRejectedException &&
                HttpClientResiliencePredicates.IsTransient(args.Outcome))
        });
    }

    pipeline.AddTimeout(TimeSpan.FromSeconds(options.TimeoutSeconds));
});

builder.Services.AddSingleton<IChatClient>(sp =>
{
    var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
    var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("llm");
    var apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? "local" : options.ApiKey;

    var clientOptions = new OpenAIClientOptions
    {
        Endpoint = new Uri(options.Endpoint),
        Transport = new HttpClientPipelineTransport(httpClient),
        RetryPolicy = new ClientRetryPolicy(0),
        NetworkTimeout = TimeSpan.FromSeconds(options.TotalTimeoutSeconds)
    };

    return new ChatClient(options.Model, new ApiKeyCredential(apiKey), clientOptions)
        .AsIChatClient();
});

builder.Services.AddSingleton<ReferralCheckTelemetry>();
builder.Services.AddScoped<FhirCompletenessEvaluator>();
builder.Services.AddScoped<LlmCompletenessEvaluator>();

var app = builder.Build();

app.UseFastEndpoints(config =>
{
    config.Errors.UseProblemDetails();
    config.Serializer.Options.Converters.Add(new JsonStringEnumConverter());
});

app.MapDefaultEndpoints();

app.Run();

public partial class Program;
