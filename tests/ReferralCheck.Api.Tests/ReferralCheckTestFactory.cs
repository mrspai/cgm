using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;

namespace ReferralCheck.Api.Tests;

/// <summary>
/// Test factory for ReferralCheck.Api replacing only IChatClient, the FHIR HTTP handler boundary, and TimeProvider.
/// </summary>
public sealed class ReferralCheckTestFactory : WebApplicationFactory<Program>
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> FhirHandler { get; set; } =
        static (request, _) => Task.FromResult(EmptyBundleResponse(request));

    public Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> ChatHandler { get; set; } =
        static (_, _, _) => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"criteria":[]}""")));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new StubTimeProvider(() => UtcNow));

            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(new StubChatClient(
                (messages, options, ct) => ChatHandler(messages, options, ct)));

            services.ConfigureAll<HttpClientFactoryOptions>(options =>
            {
                options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                {
                    if (handlerBuilder.Name == "fhir")
                    {
                        handlerBuilder.PrimaryHandler = new DelegatingFhirHandler(
                            (req, ct) => FhirHandler(req, ct));
                    }
                });
            });
        });
    }

    public static HttpResponseMessage EmptyBundleResponse(HttpRequestMessage _)
    {
        return JsonResponse("""{"resourceType":"Bundle","type":"searchset","entry":[]}""");
    }

    public static HttpResponseMessage JsonResponse(object payload, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var json = payload is string s ? s : JsonSerializer.Serialize(payload);
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class StubTimeProvider(Func<DateTimeOffset> getUtcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => getUtcNow();
    }

    private sealed class DelegatingFhirHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class StubChatClient(
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            handler(messages.ToList(), options, cancellationToken);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
