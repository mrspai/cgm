#:package Aspire.Hosting.AppHost@17.0.0
#:package Aspire.Hosting.Dotnet@17.0.0
#:property NoWarn=ASPIRE010

var builder = DistributedApplication.CreateBuilder(args);

var llmEndpoint = builder.AddParameter(
    "llm-endpoint",
    "http://localhost:12434/engines/llama.cpp/v1",
    publishValueAsDefault: true);

var llmModel = builder.AddParameter(
    "llm-model",
    "ai/qwen2.5:7B-Q4_K_M",
    publishValueAsDefault: true);

var llmService = builder.AddExternalService("llm", llmEndpoint);

var mockFhirApi = builder.AddDotnetProject("mockfhirapi", "MockFhirApi/MockFhirApi.csproj");

builder.AddDotnetProject("referralcheck-api", "ReferralCheck.Api/ReferralCheck.Api.csproj")
    .WithReference(mockFhirApi)
    .WaitFor(mockFhirApi)
    .WithReference(llmService)
    .WithEnvironment("Llm__Endpoint", llmEndpoint)
    .WithEnvironment("Llm__Model", llmModel);

builder.Build().Run();
