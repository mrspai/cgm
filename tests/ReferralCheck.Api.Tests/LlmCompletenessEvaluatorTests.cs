using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Polly.Timeout;
using ReferralCheck.Api.Features.CheckReferral;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class LlmCompletenessEvaluatorTests
{
    private static readonly CompletenessCriterion[] AllCriteria =
    [
        CompletenessCriterion.ClinicalQuestion,
        CompletenessCriterion.SymptomHistory,
        CompletenessCriterion.CurrentMedications,
        CompletenessCriterion.RelevantDiagnostics
    ];

    [Fact]
    public async Task EvaluateAsync_NoCriteriaToEvaluate_ShortCircuitsWithoutCallingChatClient()
    {
        var chatClient = Substitute.For<IChatClient>();

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync("Any referral text", [], TestContext.Current.CancellationToken);

        await chatClient.DidNotReceive().GetResponseAsync(
            Arg.Any<IEnumerable<ChatMessage>>(),
            Arg.Any<ChatOptions?>(),
            Arg.Any<CancellationToken>());

        Assert.False(result.IsDegraded);
        Assert.Null(result.DegradedReason);
        Assert.Empty(result.Criteria);
        Assert.Equal(0, result.InputTokenCount);
        Assert.Equal(0, result.OutputTokenCount);
    }

    [Theory]
    [InlineData("""{"criteria":[]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Clear question."}]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"}]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q1"},{"criterion":"ClinicalQuestion","satisfied":false,"reason":"Q2"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    [InlineData("""{"criteria":[null,{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    [InlineData("""{"criteria":[{"criterion":99,"satisfied":true,"reason":"Invalid enum"},{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    public async Task EvaluateAsync_EmptyPartialDuplicateOrInvalidCriteria_ReturnsDegradedWithNotEvaluated(
        string rawAssistantJson)
    {
        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawAssistantJson)));

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync(
            "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
            AllCriteria,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("json", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, result.Criteria.Count);
        Assert.All(
            AllCriteria,
            criterion =>
            {
                var item = result.Criteria[criterion];
                Assert.Equal(CriterionStatus.NotEvaluated, item.Status);
                Assert.Equal(EvidenceSource.None, item.Source);
                Assert.False(string.IsNullOrWhiteSpace(item.Reason));
            });
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("Sure, the referral looks incomplete.")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"criteria":null}""")]
    public async Task EvaluateAsync_MalformedOrNullCriteriaJson_ReturnsDegradedWithJsonParseReason(
        string rawAssistantJson)
    {
        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawAssistantJson)));

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync(
            "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
            AllCriteria,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("json", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.All(
            result.Criteria.Values,
            item =>
            {
                Assert.Equal(CriterionStatus.NotEvaluated, item.Status);
                Assert.Equal(EvidenceSource.None, item.Source);
            });
    }

    [Fact]
    public async Task EvaluateAsync_SubsetMissingOneRequestedCriterion_MarksOnlyRequestedCriteriaNotEvaluated()
    {
        CompletenessCriterion[] requested =
        [
            CompletenessCriterion.ClinicalQuestion,
            CompletenessCriterion.SymptomHistory,
            CompletenessCriterion.RelevantDiagnostics
        ];

        var partialJson = JsonSerializer.Serialize(new
        {
            criteria = new[]
            {
                new { criterion = "ClinicalQuestion", satisfied = true, reason = "Clear question." },
                new { criterion = "SymptomHistory", satisfied = true, reason = "Clear history." }
            }
        });

        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, partialJson)));

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync(
            "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
            requested,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Equal(3, result.Criteria.Count);
        Assert.False(result.Criteria.ContainsKey(CompletenessCriterion.CurrentMedications));
        Assert.All(
            requested,
            criterion => Assert.Equal(CriterionStatus.NotEvaluated, result.Criteria[criterion].Status));
    }

    [Fact]
    public async Task EvaluateAsync_OutOfOrderCriteriaAndBlankReasons_MapsOutcomesUsesJsonSchemaAndCapturesUsage()
    {
        ChatOptions? capturedOptions = null;

        var payload = JsonSerializer.Serialize(new
        {
            criteria = new[]
            {
                new { criterion = "RelevantDiagnostics", satisfied = false, reason = "   " },
                new { criterion = "CurrentMedications", satisfied = true, reason = "   " },
                new { criterion = "SymptomHistory", satisfied = false, reason = "  Missing symptom duration.  " },
                new { criterion = "ClinicalQuestion", satisfied = true, reason = "  Specific CAD evaluation requested.  " }
            }
        });

        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetService(typeof(ChatClientMetadata), null)
            .Returns(new ChatClientMetadata("openai"));
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedOptions = callInfo.Arg<ChatOptions?>();
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, payload))
                {
                    ModelId = "acme-cardiology-v1",
                    Usage = new UsageDetails { InputTokenCount = 123, OutputTokenCount = 45 }
                };
            });

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync(
            "67yo man. No regular meds. Requesting CAD workup.",
            AllCriteria,
            TestContext.Current.CancellationToken);

        Assert.IsType<ChatResponseFormatJson>(capturedOptions?.ResponseFormat);
        Assert.Equal(0f, capturedOptions?.Temperature);

        Assert.False(result.IsDegraded);
        Assert.Null(result.DegradedReason);
        Assert.Equal("openai", result.ProviderName);
        Assert.Equal("acme-cardiology-v1", result.ModelName);
        Assert.Equal(123, result.InputTokenCount);
        Assert.Equal(45, result.OutputTokenCount);

        var question = result.Criteria[CompletenessCriterion.ClinicalQuestion];
        Assert.Equal(CriterionStatus.Satisfied, question.Status);
        Assert.Equal(EvidenceSource.ReferralText, question.Source);
        Assert.Equal("Specific CAD evaluation requested.", question.Reason);

        var history = result.Criteria[CompletenessCriterion.SymptomHistory];
        Assert.Equal(CriterionStatus.Missing, history.Status);
        Assert.Equal(EvidenceSource.None, history.Source);
        Assert.Equal("Missing symptom duration.", history.Reason);

        var meds = result.Criteria[CompletenessCriterion.CurrentMedications];
        Assert.Equal(CriterionStatus.Satisfied, meds.Status);
        Assert.Equal(EvidenceSource.ReferralText, meds.Source);
        Assert.False(string.IsNullOrWhiteSpace(meds.Reason));

        var diag = result.Criteria[CompletenessCriterion.RelevantDiagnostics];
        Assert.Equal(CriterionStatus.Missing, diag.Status);
        Assert.Equal(EvidenceSource.None, diag.Source);
        Assert.False(string.IsNullOrWhiteSpace(diag.Reason));
    }

    [Fact]
    public async Task EvaluateAsync_TimeoutException_ReturnsDegradedWithTimedOutReason()
    {
        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutRejectedException("Timed out"));

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync("Referral text", AllCriteria, TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("timed out", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.All(
            AllCriteria,
            criterion => Assert.Equal(CriterionStatus.NotEvaluated, result.Criteria[criterion].Status));
    }

    [Fact]
    public async Task EvaluateAsync_HttpRequestException_ReturnsDegradedWithUnavailableReason()
    {
        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        var evaluator = CreateEvaluator(chatClient);
        var result = await evaluator.EvaluateAsync("Referral text", AllCriteria, TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("unavailable", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.All(
            AllCriteria,
            criterion => Assert.Equal(CriterionStatus.NotEvaluated, result.Criteria[criterion].Status));
    }

    [Fact]
    public async Task EvaluateAsync_CallerCancelled_RethrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var chatClient = Substitute.For<IChatClient>();
        chatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                callInfo.Arg<CancellationToken>().ThrowIfCancellationRequested();
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"));
            });

        var evaluator = CreateEvaluator(chatClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => evaluator.EvaluateAsync("Referral text", AllCriteria, cts.Token));
    }

    private static LlmCompletenessEvaluator CreateEvaluator(IChatClient chatClient) =>
        new(chatClient, Options.Create(new LlmOptions()));
}
