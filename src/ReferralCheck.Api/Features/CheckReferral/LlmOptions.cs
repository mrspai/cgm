namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Configuration options for the OpenAI-compatible LLM endpoint.
/// </summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    public string Endpoint { get; set; } = "http://localhost:12434/engines/llama.cpp/v1";

    public string Model { get; set; } = "ai/qwen2.5:7B-Q4_K_M";

    public string? ApiKey { get; set; }

    public int TimeoutSeconds { get; set; } = 20;

    public int TotalTimeoutSeconds { get; set; } = 40;

    public int MaxRetryAttempts { get; set; } = 2;
}
