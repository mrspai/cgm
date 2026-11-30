using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MockFhirApi.Tests;

public sealed class FhirTelemetryRedactionTests
{
    [Theory]
    [InlineData("/fhir/MedicationStatement")]
    [InlineData("/fhir/Observation")]
    public async Task GetFhirEndpoints_NeverLogPatientQueryParameter(string path)
    {
        const string sentinelPatientId = "PAT-SECRET-FHIR-999";

        var logCapture = new InMemoryLoggerProvider();
        await using var factory = new LoggingFhirFactory(logCapture);
        using var client = factory.CreateClient();

        var ct = TestContext.Current.CancellationToken;
        var response = await client.GetAsync($"{path}?patient={sentinelPatientId}", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        foreach (var entry in logCapture.Entries)
        {
            Assert.DoesNotContain(sentinelPatientId, entry.Message, StringComparison.OrdinalIgnoreCase);
            foreach (var pair in entry.State)
            {
                var value = pair.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(sentinelPatientId, value, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private sealed class LoggingFhirFactory(ILoggerProvider loggerProvider) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));
        }
    }

    private sealed record CapturedLogEntry(
        string Message,
        IReadOnlyDictionary<string, object?> State);

    private sealed class InMemoryLoggerProvider : ILoggerProvider
    {
        public ConcurrentBag<CapturedLogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new InMemoryLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class InMemoryLogger(ConcurrentBag<CapturedLogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var stateDict = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        stateDict[pair.Key] = pair.Value;
                    }
                }

                entries.Add(new CapturedLogEntry(formatter(state, exception), stateDict));
            }
        }
    }
}
