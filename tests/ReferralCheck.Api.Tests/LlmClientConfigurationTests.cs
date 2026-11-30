using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class LlmClientConfigurationTests
{
    [Fact]
    public async Task PostCheckReferral_AcmeGatewayConfig_UsesConfiguredEndpointModelApiKeyAndJsonSchema()
    {
        Uri? capturedUri = null;
        string? capturedAuth = null;
        string? capturedBody = null;

        await using var factory = new HttpTransportFactory(
            configureConfig: config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:Endpoint"] = "https://acme-gateway.example.invalid/v1",
                ["Llm:Model"] = "acme-cardiology-v1",
                ["Llm:ApiKey"] = "acme-test-key",
                ["Llm:TimeoutSeconds"] = "5"
            }),
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: async (req, ct) =>
            {
                capturedUri = req.RequestUri;
                capturedAuth = req.Headers.Authorization?.ToString();
                capturedBody = await req.Content!.ReadAsStringAsync(ct);

                var assistantJson = JsonSerializer.Serialize(new
                {
                    criteria = new[]
                    {
                        new { criterion = "ClinicalQuestion", satisfied = true, reason = "Clear question." },
                        new { criterion = "SymptomHistory", satisfied = true, reason = "Clear history." },
                        new { criterion = "CurrentMedications", satisfied = true, reason = "Explicit negation." },
                        new { criterion = "RelevantDiagnostics", satisfied = true, reason = "ECG NAD." }
                    }
                });

                var openAiResponse = JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-test-1",
                    @object = "chat.completion",
                    created = 1700000000,
                    model = "acme-cardiology-v1",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            message = new { role = "assistant", content = assistantJson },
                            finish_reason = "stop"
                        }
                    },
                    usage = new { prompt_tokens = 120, completion_tokens = 45, total_tokens = 165 }
                });

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(openAiResponse, Encoding.UTF8, "application/json")
                };
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. No regular meds. ECG NAD. Question: CAD workup?",
                correlationId = "corr-gw-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://acme-gateway.example.invalid/v1/chat/completions", capturedUri?.ToString());
        Assert.Equal("Bearer acme-test-key", capturedAuth);
        Assert.NotNull(capturedBody);

        using var reqJson = JsonDocument.Parse(capturedBody);
        Assert.Equal("acme-cardiology-v1", reqJson.RootElement.GetProperty("model").GetString());
        Assert.Equal("json_schema", reqJson.RootElement.GetProperty("response_format").GetProperty("type").GetString());

        using var resJson = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Complete", resJson.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmTransientFailure_MakesZeroRetries()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) =>
            {
                Interlocked.Increment(ref llmAttempts);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("""{"error":{"message":"Unavailable"}}""", Encoding.UTF8, "application/json")
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. Please assess.",
                correlationId = "corr-llm-retry-0"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_FhirTransientFailureOnce_RetriesAtMostOnceAndSucceeds()
    {
        var medAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) =>
            {
                if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement" &&
                    Interlocked.Increment(ref medAttempts) == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
            },
            llmHandler: (_, _) =>
            {
                var assistantJson = JsonSerializer.Serialize(new
                {
                    criteria = new[]
                    {
                        new { criterion = "ClinicalQuestion", satisfied = false, reason = "Generic sign-off." },
                        new { criterion = "SymptomHistory", satisfied = true, reason = "Present." },
                        new { criterion = "CurrentMedications", satisfied = false, reason = "Missing." },
                        new { criterion = "RelevantDiagnostics", satisfied = false, reason = "Missing." }
                    }
                });

                var openAiResponse = JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-test-2",
                    @object = "chat.completion",
                    created = 1700000000,
                    model = "ai/qwen2.5:7B-Q4_K_M",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            message = new { role = "assistant", content = assistantJson },
                            finish_reason = "stop"
                        }
                    }
                });

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(openAiResponse, Encoding.UTF8, "application/json")
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. Please assess.",
                correlationId = "corr-fhir-retry-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, medAttempts);
    }

    private sealed class HttpTransportFactory(
        Action<IConfigurationBuilder> configureConfig,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fhirHandler,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> llmHandler)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) => configureConfig(config));

            builder.ConfigureTestServices(services =>
            {
                services.ConfigureAll<HttpClientFactoryOptions>(options =>
                {
                    options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                    {
                        if (handlerBuilder.Name == "fhir")
                        {
                            handlerBuilder.PrimaryHandler = new StubHttpHandler(fhirHandler);
                        }
                        else if (handlerBuilder.Name == "llm")
                        {
                            handlerBuilder.PrimaryHandler = new StubHttpHandler(llmHandler);
                        }
                    });
                });
            });
        }
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
