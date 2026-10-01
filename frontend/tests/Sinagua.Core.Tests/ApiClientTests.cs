using System.Net;
using System.Text;
using Sinagua.Core.Api;

namespace Sinagua.Core.Tests;

public class ApiClientTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (SinaguaApiClient, StubHandler) Client(HttpStatusCode status, string body, string? token = null)
    {
        var handler = new StubHandler(status, body);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/api/v1/") };
        return (new SinaguaApiClient(http, new InMemoryTokenStore { Token = token }), handler);
    }

    [Fact]
    public async Task Parses_data_envelope_in_snake_case()
    {
        var (api, handler) = Client(HttpStatusCode.OK,
            """{"data":{"status":"ok","app":"SINAGUA","api_version":"v1","time":"2026-10-01T05:00:00+00:00"}}""");

        var health = await api.HealthAsync();

        Assert.Equal("v1", health.ApiVersion);
        Assert.Equal("http://localhost/api/v1/health", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task Sends_bearer_token_and_snake_case_body()
    {
        var id = Guid.NewGuid();
        var (api, handler) = Client(HttpStatusCode.Created,
            $$$"""{"data":{"id":"{{{id}}}","name":"Caja","receipt_prefix":"E01","is_active":true,"community_id":"{{{id}}}"}}""", token: "abc");

        var device = await api.RegisterDeviceAsync(new RegisterDeviceRequest(id, "Caja"));

        Assert.Equal("E01", device.ReceiptPrefix);
        Assert.Equal("Bearer abc", handler.LastRequest!.Headers.Authorization!.ToString());
        Assert.Contains("\"name\":\"Caja\"", handler.LastBody);
    }

    [Fact]
    public async Task Error_envelope_becomes_api_exception()
    {
        var (api, _) = Client(HttpStatusCode.Conflict,
            """{"error":{"code":"device_not_registered","message":"El equipo no está registrado."}}""");

        var ex = await Assert.ThrowsAsync<ApiException>(() => api.PullAsync(Guid.NewGuid(), 0, 10));

        Assert.Equal("device_not_registered", ex.Code);
        Assert.Equal(HttpStatusCode.Conflict, ex.Status);
    }
}
