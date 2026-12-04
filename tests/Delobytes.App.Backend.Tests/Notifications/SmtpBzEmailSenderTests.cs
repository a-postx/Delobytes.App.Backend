using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Templates;
using Delobytes.App.Backend.Notifications.Infrastructure.Messaging;
using Delobytes.App.Backend.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Delobytes.App.Backend.Tests.Notifications;

/// <summary>
/// Verifies the SMTP.BZ HTTP sender: request shape, the Authorization header, response
/// parsing and error handling without leaking the API key.
/// </summary>
public class SmtpBzEmailSenderTests
{
    private const string ApiKey = "secret-key-123";

    private static NotificationsOptions DefaultOptions()
    {
        return new NotificationsOptions
        {
            Sender = new SenderOptions { FromEmail = "no-reply@delobytes.ru", FromName = "Delobytes" },
        };
    }

    private static RenderedEmailMessage NewMessage()
    {
        return new RenderedEmailMessage
        {
            Subject = "Subject",
            Html = "<html>hi</html>",
            Text = "plain text",
            ToEmail = "user@example.com",
            Tag = "auth.email_confirmation",
        };
    }

private static SmtpBzEmailSender CreateSender(StubHttpMessageHandler handler)
    {
        return new SmtpBzEmailSender(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.smtp.bz/v1/") },
            Microsoft.Extensions.Options.Options.Create(DefaultOptions()),
            ApiKey);
    }

    [Fact]
    public async Task SendAsync_PostsMultipartWithExpectedFieldsAndAuthHeader()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Enqueue(new HttpResponseMessage(HttpStatusCode.OK));

        SmtpBzEmailSender sender = CreateSender(handler);

        EmailSendResult result = await sender.SendAsync(NewMessage(), CancellationToken.None);

        result.Accepted.Should().BeTrue();

        RecordedHttpRequest request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/v1/smtp/send");
        request.Authorization.Should().Be(ApiKey);

        string body = request.Content!;
        body.Should().Contain("name=from");
        body.Should().Contain("name=name");
        body.Should().Contain("name=subject");
        body.Should().Contain("name=to");
        body.Should().Contain("name=html");
        body.Should().Contain("name=text");
        body.Should().Contain("name=tag");

        body.Should().Contain("no-reply@delobytes.ru");
        body.Should().Contain("Delobytes");
        body.Should().Contain("Subject");
        body.Should().Contain("user@example.com");
        body.Should().Contain("<html>hi</html>");
        body.Should().Contain("plain text");
        body.Should().Contain("auth.email_confirmation");
    }

    [Fact]
    public async Task SendAsync_OkResponse_ParsesProviderIdWhenPresent()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Enqueue(JsonResponse("{\"id\":\"msg-42\"}"));
        SmtpBzEmailSender sender = CreateSender(handler);

        EmailSendResult result = await sender.SendAsync(NewMessage(), CancellationToken.None);

        result.Accepted.Should().BeTrue();
        result.ProviderMessageId.Should().Be("msg-42");
    }

    [Fact]
    public async Task SendAsync_OkResponse_WithoutProviderIdStillAccepts()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Enqueue(JsonResponse("{\"status\":\"queued\"}"));
        SmtpBzEmailSender sender = CreateSender(handler);

        EmailSendResult result = await sender.SendAsync(NewMessage(), CancellationToken.None);

        result.Accepted.Should().BeTrue();
        result.ProviderMessageId.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_Unauthorized_ReturnsGenericErrorWithoutApiKey()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Enqueue(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        SmtpBzEmailSender sender = CreateSender(handler);

        EmailSendResult result = await sender.SendAsync(NewMessage(), CancellationToken.None);

        result.Accepted.Should().BeFalse();
        result.Error.Should().Be("smtp.bz: unauthorized");
        result.Error.Should().NotContain(ApiKey);
    }

    [Fact]
    public async Task SendAsync_BadRequest_ReturnsTruncatedProviderBody()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Enqueue(ErrorResponse("bad request with a long explanation", HttpStatusCode.BadRequest));
        SmtpBzEmailSender sender = CreateSender(handler);

        EmailSendResult result = await sender.SendAsync(NewMessage(), CancellationToken.None);

        result.Accepted.Should().BeFalse();
        result.Error.Should().NotBeNull();
        result.Error!.Length.Should().BeLessThanOrEqualTo(1000);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private static HttpResponseMessage ErrorResponse(string body, HttpStatusCode status)
    {
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(body),
        };
    }
}