#:sdk Aspire.AppHost.Sdk@17.0.0
#:property NoWarn=ASPIRE010
#:project MockFhirApi/MockFhirApi.csproj
#:project ReferralCheck.Api/ReferralCheck.Api.csproj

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

var mockFhirApi = builder.AddProject<Projects.MockFhirApi>("mockfhirapi");

builder.AddProject<Projects.ReferralCheck_Api>("referralcheck-api")
    .WithReference(mockFhirApi)
    .WaitFor(mockFhirApi)
    .WithReference(llmService)
    .WithEnvironment("Llm__Endpoint", llmEndpoint)
    .WithEnvironment("Llm__Model", llmModel);

builder.Build().Run();
