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
using Microsoft.Extensions.Options;
using ReferralCheck.Api.Features.CheckReferral;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class LlmClientConfigurationTests
{
    [Fact]
    public async Task LlmOptions_DefaultResilienceSettings_Use20sAttempt40sTotalAnd2Retries()
    {
        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        var options = factory.Services.GetRequiredService<IOptions<LlmOptions>>().Value;

        Assert.Equal(20, options.TimeoutSeconds);
        Assert.Equal(40, options.TotalTimeoutSeconds);
        Assert.Equal(2, options.MaxRetryAttempts);
    }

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

                var openAiResponse = CreateOpenAiCompletionJson("acme-cardiology-v1");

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
    public async Task PostCheckReferral_LlmTransient503ThenSuccess_RetriesAndReturnsComplete()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) =>
            {
                if (Interlocked.Increment(ref llmAttempts) == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent("""{"error":{"message":"Unavailable"}}""", Encoding.UTF8, "application/json")
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateOpenAiCompletionJson(), Encoding.UTF8, "application/json")
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. No regular meds. ECG NAD. Question: CAD workup?",
                correlationId = "corr-llm-retry-503"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Complete", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_Llm429WithRetryAfterHeader_RetriesAndSucceeds()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) =>
            {
                if (Interlocked.Increment(ref llmAttempts) == 1)
                {
                    var rateLimited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    rateLimited.Headers.TryAddWithoutValidation("Retry-After", "0");
                    return Task.FromResult(rateLimited);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateOpenAiCompletionJson(), Encoding.UTF8, "application/json")
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. No regular meds. ECG NAD. Question: CAD workup?",
                correlationId = "corr-llm-retry-429"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Complete", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmConnectionErrorThenSuccess_RetriesAndSucceeds()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) =>
            {
                if (Interlocked.Increment(ref llmAttempts) == 1)
                {
                    return Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection reset by peer"));
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateOpenAiCompletionJson(), Encoding.UTF8, "application/json")
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. No regular meds. ECG NAD. Question: CAD workup?",
                correlationId = "corr-llm-retry-conn"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Complete", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmExhaustsMaxRetriesOn503_ReturnsDegraded()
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
                correlationId = "corr-llm-retry-exhausted"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmAttemptTimeout_DoesNotRetryAndReturnsDegraded()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:TimeoutSeconds"] = "1",
                ["Llm:TotalTimeoutSeconds"] = "10",
                ["Llm:MaxRetryAttempts"] = "2"
            }),
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: async (_, handlerCt) =>
            {
                Interlocked.Increment(ref llmAttempts);
                await Task.Delay(TimeSpan.FromSeconds(5), handlerCt);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. Please assess.",
                correlationId = "corr-llm-attempt-timeout"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
        Assert.Contains("timed out", doc.RootElement.GetProperty("degradedReason").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PostCheckReferral_LlmTotalTimeoutBudgetExceededAcrossRetries_ReturnsDegraded()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:TimeoutSeconds"] = "5",
                ["Llm:TotalTimeoutSeconds"] = "2",
                ["Llm:MaxRetryAttempts"] = "2"
            }),
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: async (_, handlerCt) =>
            {
                if (Interlocked.Increment(ref llmAttempts) == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }

                await Task.Delay(TimeSpan.FromSeconds(4), handlerCt);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var response = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. Please assess.",
                correlationId = "corr-llm-total-timeout"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, llmAttempts);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
        Assert.Contains("timed out", doc.RootElement.GetProperty("degradedReason").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PostCheckReferral_LlmNonTransient400_DoesNotRetryAndReturnsDegraded()
    {
        var llmAttempts = 0;

        await using var factory = new HttpTransportFactory(
            configureConfig: _ => { },
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            llmHandler: (_, _) =>
            {
                Interlocked.Increment(ref llmAttempts);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Invalid request"}}""", Encoding.UTF8, "application/json")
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
                correlationId = "corr-llm-400"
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

    private static string CreateOpenAiCompletionJson(string model = "ai/qwen2.5:7B-Q4_K_M")
    {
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

        return JsonSerializer.Serialize(new
        {
            id = "chatcmpl-test-1",
            @object = "chat.completion",
            created = 1700000000,
            model,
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
