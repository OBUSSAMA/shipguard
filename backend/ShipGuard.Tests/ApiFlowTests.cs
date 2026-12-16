using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace ShipGuard.Tests;

/// <summary>
/// End-to-end API tests on a real PostgreSQL (Testcontainers). Redis points to a port where nothing runs:
/// this also proves the app keeps working when Redis is down (idempotency, rate limiting and the risk cache degrade gracefully).
/// Skipped automatically when Docker is not available.
/// </summary>
public class ApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _pg;
    public WebApplicationFactory<Program>? Factory { get; private set; }
    public bool Available { get; private set; }

    public async Task InitializeAsync()
    {
        try
        {
            _pg = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
            await _pg.StartAsync();
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseSetting("ConnectionStrings:Default", _pg.GetConnectionString());
                b.UseSetting("Redis:ConnectionString", "localhost:6399,abortConnect=false,connectTimeout=100");
                b.UseSetting("Demo:Seed", "false");
            });
            Available = true;
        }
        catch { Available = false; }
    }

    public async Task DisposeAsync()
    {
        if (Factory != null) await Factory.DisposeAsync();
        if (_pg != null) await _pg.DisposeAsync();
    }
}

public class ApiFlowTests(ApiFixture fx) : IClassFixture<ApiFixture>
{
    private async Task<HttpClient> SignedInClient()
    {
        Skip.IfNot(fx.Available, "Docker is not available");
        var client = fx.Factory!.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/register-tenant", new { organizationName = "Test Org", fullName = "Tess Tester", email = $"{Guid.NewGuid()}@test.dev", password = "Test1234" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var token = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static object Body(string origin, string dest, double kg, decimal value, Guid? carrierId = null) =>
        new { originCity = origin, destinationCity = dest, weightKg = kg, lengthCm = 40, widthCm = 30, heightCm = 20, declaredValue = value, currency = "EUR", serviceLevel = "STANDARD", carrierId };

    private static async Task<HttpResponseMessage> Create(HttpClient c, object body, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/shipments") { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req);
    }

    [SkippableFact]
    public async Task RequiresAuthentication()
    {
        Skip.IfNot(fx.Available, "Docker is not available");
        (await fx.Factory!.CreateClient().GetAsync("/api/shipments")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [SkippableFact]
    public async Task LowRiskShipmentIsAutoRoutedAndBooked()
    {
        var c = await SignedInClient();
        var res = await Create(c, Body("Casablanca", "Rabat", 5, 100), Guid.NewGuid().ToString());
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("status").GetString().Should().Be("BOOKED");
        json.GetProperty("riskBand").GetString().Should().Be("AUTO_ROUTE");
        json.GetProperty("trackingNumber").GetString().Should().NotBeNullOrEmpty();
    }

    [SkippableFact]
    public async Task HighRiskShipmentIsHeld()
    {
        var c = await SignedInClient();
        var carriers = await c.GetFromJsonAsync<JsonElement>("/api/carriers");
        var sahara = carriers.EnumerateArray().First(x => x.GetProperty("code").GetString() == "SAHARA").GetProperty("id").GetGuid();
        var res = await Create(c, Body("Casablanca", "Dubai", 1000, 200000, sahara), Guid.NewGuid().ToString());
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("riskBand").GetString().Should().Be("HOLD");
        json.GetProperty("status").GetString().Should().Be("HELD");
    }

    [SkippableFact]
    public async Task SameIdempotencyKeyReturnsTheSameShipment()
    {
        var c = await SignedInClient();
        var key = Guid.NewGuid().ToString();
        var first = await (await Create(c, Body("Casablanca", "Rabat", 5, 100), key)).Content.ReadFromJsonAsync<JsonElement>();
        var again = await Create(c, Body("Casablanca", "Rabat", 5, 100), key);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        again.Headers.GetValues("Idempotent-Replay").Single().Should().Be("true");
        (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid().Should().Be(first.GetProperty("id").GetGuid());
    }

    [SkippableFact]
    public async Task SameKeyWithDifferentBodyIsRejected()
    {
        var c = await SignedInClient();
        var key = Guid.NewGuid().ToString();
        await Create(c, Body("Casablanca", "Rabat", 5, 100), key);
        (await Create(c, Body("Casablanca", "Rabat", 9, 100), key)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [SkippableFact]
    public async Task WebhookWithBadSignatureIsRejected()
    {
        var c = await SignedInClient();
        var carriers = await c.GetFromJsonAsync<JsonElement>("/api/carriers");
        var id = carriers[0].GetProperty("id").GetGuid();
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/webhooks/carrier/{id}") { Content = new StringContent("{\"id\":\"e1\",\"type\":\"delivered\",\"trackingNumber\":\"x\"}") };
        req.Headers.Add("X-ShipGuard-Signature", "t=1,v1=bad");
        (await fx.Factory!.CreateClient().SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [SkippableFact]
    public async Task SimulatedCarrierEventUpdatesTrackingAndIsDeduplicated()
    {
        var c = await SignedInClient();
        var created = await (await Create(c, Body("Casablanca", "Rabat", 5, 100), Guid.NewGuid().ToString())).Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        var sim = await c.PostAsync($"/api/shipments/{id}/simulate-tracking?type=picked_up&duplicate=true", null);
        sim.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await sim.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("first").GetString().Should().Be("PROCESSED");
        json.GetProperty("second").GetString().Should().Be("DUPLICATE");
        (await c.GetFromJsonAsync<JsonElement>($"/api/shipments/{id}")).GetProperty("status").GetString().Should().Be("PICKED_UP");
    }
}
