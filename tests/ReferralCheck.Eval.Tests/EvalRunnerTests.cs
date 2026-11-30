using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ReferralCheck.Eval;
using Xunit;

namespace ReferralCheck.Eval.Tests;

public sealed class EvalRunnerTests
{
    [Fact]
    public void EvalOptionsResolve_AppliesCliOverEnvOverConfigOverDefaults()
    {
        const string configJson = """
            {
              "BaseUrl": "http://config-host:5100/",
              "OutputDir": "config-out"
            }
            """;

        var fromConfig = EvalOptions.Resolve([], _ => null, configJson);
        Assert.Equal("http://config-host:5100", fromConfig.BaseUrl);
        Assert.Equal("config-out", fromConfig.OutputDir);

        var fromEnv = EvalOptions.Resolve(
            [],
            key => key switch
            {
                "REFERRALCHECK_BASE_URL" => "http://env-host:5200/",
                "REFERRALCHECK_OUTPUT_DIR" => "env-out",
                _ => null
            },
            configJson);
        Assert.Equal("http://env-host:5200", fromEnv.BaseUrl);
        Assert.Equal("env-out", fromEnv.OutputDir);

        var fromCli = EvalOptions.Resolve(
            ["--base-url", "http://cli-host:5300/", "--output-dir=cli-out"],
            key => key switch
            {
                "REFERRALCHECK_BASE_URL" => "http://env-host:5200/",
                "REFERRALCHECK_OUTPUT_DIR" => "env-out",
                _ => null
            },
            configJson);
        Assert.Equal("http://cli-host:5300", fromCli.BaseUrl);
        Assert.Equal("cli-out", fromCli.OutputDir);
    }

    [Fact]
    public async Task RunAsync_PostsExpectedPayloadAndContinuesWhenSingleCaseFails()
    {
        var recordedUris = new List<string>();
        var handler = new StubHttpMessageHandler((request, callIndex) =>
        {
            recordedUris.Add(request.RequestUri!.PathAndQuery);

            if (callIndex == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("boom", Encoding.UTF8, "text/plain")
                };
            }

            var json = """
                {
                  "correlationId": "eval-c1",
                  "status": "Complete",
                  "degradedReason": null,
                  "missingCount": 0,
                  "criteria": [
                    { "criterion": "ClinicalQuestion", "status": "Satisfied", "source": "ReferralText", "reason": "Clear question" },
                    { "criterion": "SymptomHistory", "status": "Satisfied", "source": "ReferralText", "reason": "Clear history" },
                    { "criterion": "CurrentMedications", "status": "Satisfied", "source": "Fhir", "reason": "Active FHIR meds" },
                    { "criterion": "RelevantDiagnostics", "status": "Satisfied", "source": "ReferralText", "reason": "ECG NAD" }
                  ]
                }
                """;

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5099") };
        var cases = new[]
        {
            EvalDataset.All.First(c => c.CaseId == "FH-02"),
            EvalDataset.All.First(c => c.CaseId == "HP-01")
        };

        var report = await EvalRunner.RunAsync(
            httpClient,
            "http://localhost:5099",
            cases,
            TimeProvider.System,
            TestContext.Current.CancellationToken);

        Assert.Equal(["/api/referrals/check", "/api/referrals/check"], recordedUris);
        Assert.Equal(2, report.Summary.TotalCases);
        Assert.Equal(1, report.Summary.ExactMatchCount);
        Assert.Equal(1, report.Summary.DegradedCount);
        Assert.Equal(4, report.Summary.NotEvaluatedCriteriaCount);
        Assert.True(report.Cases[0].ExactMatch);
        Assert.False(report.Cases[1].ExactMatch);
        Assert.NotNull(report.Cases[1].TransportError);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, int, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        private int _callIndex;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var index = _callIndex++;
            return Task.FromResult(responder(request, index));
        }
    }
}
