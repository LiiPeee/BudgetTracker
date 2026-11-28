using BudgetTracker.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Moq;
using Moq.Protected;
using System.Net;

namespace Test.Infrastructure;

[TestFixture]
public class EmailServiceTest
{
    private static (EmailService Service, List<Uri> Requests) BuildService(Dictionary<string, string?> settings)
    {
        var requests = new List<Uri>();
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Callback<HttpRequestMessage, CancellationToken>((request, _) => requests.Add(request.RequestUri!))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.Created));

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient("Brevo")).Returns(new HttpClient(handler.Object));

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return (new EmailService(httpClientFactory.Object, configuration), requests);
    }

    [Test]
    public async Task WithoutBrevoUrl_SendsToBrevoProduction()
    {
        var (service, requests) = BuildService([]);

        await service.SendCodeToEmailAsync("a@example.test", "1", "123456");

        Assert.That(requests.Single(), Is.EqualTo(new Uri("https://api.brevo.com/v3/smtp/email")));
    }

    [Test]
    public async Task WithBrevoUrl_SendsToTheConfiguredAddress()
    {
        var (service, requests) = BuildService(new() { ["Brevo:Url"] = "http://localhost:4010/v3/smtp/email" });

        await service.SendVerificationEmailAsync("a@example.test", "123456");

        Assert.That(requests.Single(), Is.EqualTo(new Uri("http://localhost:4010/v3/smtp/email")));
    }
}
