using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using ReferralCheck.Api.Features.CheckReferral;

namespace ReferralCheck.Api.Tests;

/// <summary>
/// Test factory for ReferralCheck.Api endpoint integration tests replacing only IFhirClient and IChatClient.
/// </summary>
public sealed class ReferralCheckTestFactory : WebApplicationFactory<Program>
{
    public IFhirClient FhirClient { get; } = Substitute.For<IFhirClient>();

    public IChatClient ChatClient { get; } = Substitute.For<IChatClient>();

    public ReferralCheckTestFactory()
    {
        FhirClient.GetPatientEvidenceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(EmptyEvidence());

        ChatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"criteria":[]}""")));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFhirClient>();
            services.AddSingleton(FhirClient);

            services.RemoveAll<IChatClient>();
            services.AddSingleton(ChatClient);
        });
    }

    public static FhirPatientEvidence EmptyEvidence() =>
        new(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(true, [], false),
            Observations: new FhirEndpointOutcome<ObservationDto>(true, [], false));
}
