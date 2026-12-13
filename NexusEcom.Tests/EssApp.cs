using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace NexusEcom.Tests;

/// <summary>
/// Runs the real app in memory (Testing environment, in-memory database with demo data,
/// throwaway JWT key and admin password).
/// </summary>
public class EssApp : WebApplicationFactory<Program>
{
    public const string AdminPassword = "Test-Admin-Password-123";
    protected virtual int AuthPermitsPerMinute => 10_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("JwtSettings:SecretKey", "test-only-signing-key-0123456789-abcdefghijklmnop");
        builder.UseSetting("Bootstrap:AdminPassword", AdminPassword);
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", AuthPermitsPerMinute.ToString());
        builder.UseSetting("SecretsPath", Path.Combine(Path.GetTempPath(), "ess-tests-no-secrets"));

        // CI sets this to a PostgreSQL service container, so the same tests also prove the real
        // database path (migrations, UTC timestamps, foreign keys, unique indexes).
        var pg = Environment.GetEnvironmentVariable("ESS_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(pg))
            builder.UseSetting("ConnectionStrings:EssDb", pg);
    }

    public async Task<string> LoginAsync(string employeeNumber, string password)
    {
        var response = await CreateClient().PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("return_value").GetString()!;
    }

    public HttpClient ClientWithToken(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Admin creates an employee, issues a code, the employee activates and logs in.</summary>
    public async Task<(HttpClient Employee, string Token)> CreateActivatedEmployeeAsync(
        string employeeNumber, string role = "Employee", int annualLeaveDays = 21)
    {
        const string password = "Employee-Pass-2026";
        var admin = ClientWithToken(await LoginAsync("EMP000", AdminPassword));

        (await admin.PostAsJsonAsync("/DataTransfer/CreateEmployee", new
        {
            employeeNumber,
            fullName = $"Test {employeeNumber}",
            email = $"{employeeNumber.ToLowerInvariant()}@test.example",
            phoneNumber = "+254700000000",
            role,
            annualLeaveDays
        })).EnsureSuccessStatusCode();

        var issued = await (await admin.PostAsync($"/DataTransfer/IssueActivationCode/{employeeNumber}", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        var code = issued.GetProperty("data").GetProperty("activationCode").GetString();

        (await CreateClient().PostAsJsonAsync("/DataTransfer/Register",
            new { employeeNumber, password, activationCode = code })).EnsureSuccessStatusCode();

        var token = await LoginAsync(employeeNumber, password);
        return (ClientWithToken(token), token);
    }
}

/// <summary>Same app with the production login limit, to test the limiter itself.</summary>
public sealed class StrictRateLimitEssApp : EssApp
{
    protected override int AuthPermitsPerMinute => 3;
}
