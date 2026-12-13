using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NexusEcom.Tests;

public class SecurityAndLeaveTests(EssApp app) : IClassFixture<EssApp>
{
    private static async Task<JsonElement> Data(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await app.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected()
    {
        var response = await app.CreateClient().GetAsync("/LeaveApplication/balance/EMP001", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Employee_cannot_read_another_employees_balance()
    {
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-OWNER");
        var response = await employee.GetAsync("/LeaveApplication/balance/EMP001", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Regression: the load test found every leave submission returned 500 (missing Status / balance link).
    [Fact]
    public async Task Leave_can_be_submitted_and_approval_deducts_days_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-LEAVE", annualLeaveDays: 21);

        var submit = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { leaveTypeId = 1, startDate = "2027-01-11", endDate = "2027-01-15" }, ct);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        var leave = (await Data(submit)).EnumerateArray().Single();
        Assert.Equal("Pending", leave.GetProperty("status").GetString());
        Assert.Equal(5, leave.GetProperty("totalDays").GetInt32());
        var leaveId = leave.GetProperty("leaveId").GetInt32();

        var admin = app.ClientWithToken(await app.LoginAsync("EMP000", EssApp.AdminPassword));
        var approve = await admin.PutAsJsonAsync($"/LeaveApplication/status/{leaveId}", new { status = "approved" }, ct);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var balance = await Data(await employee.GetAsync("/LeaveApplication/balance/T-LEAVE", ct));
        Assert.Equal(16, balance.GetProperty("remainingDays").GetInt32());
        Assert.Equal(5, balance.GetProperty("consumedDays").GetInt32());
        Assert.Equal(0, balance.GetProperty("pendingDays").GetInt32());

        // A decided request can't be decided again (no double deduction).
        var again = await admin.PutAsJsonAsync($"/LeaveApplication/status/{leaveId}", new { status = "Approved" }, ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // Regression for the load-test finding: 10 simultaneous requests booked 61 days against a 60-day balance.
    [Fact]
    public async Task Simultaneous_requests_cannot_overbook_the_balance()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-RACE", annualLeaveDays: 5);

        // 20 one-day requests at the same moment against a 5-day balance.
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            employee.PostAsJsonAsync("/LeaveApplication/submit",
                new { leaveTypeId = 1, startDate = $"2027-04-{i + 1:D2}", endDate = $"2027-04-{i + 1:D2}" }, ct)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses, r => Assert.True(
            r.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.Conflict,
            $"unexpected {(int)r.StatusCode}"));

        var balance = await Data(await employee.GetAsync("/LeaveApplication/balance/T-RACE", ct));
        Assert.Equal(5, balance.GetProperty("pendingDays").GetInt32());
        Assert.Equal(5, balance.GetProperty("remainingDays").GetInt32());
    }

    [Fact]
    public async Task Rejecting_a_request_gives_the_days_back()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-REJECT", annualLeaveDays: 3);

        var first = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { leaveTypeId = 1, startDate = "2027-05-03", endDate = "2027-05-05" }, ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var leaveId = (await Data(first)).EnumerateArray().Single().GetProperty("leaveId").GetInt32();

        // All 3 days are reserved, so another request doesn't fit...
        var blocked = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { leaveTypeId = 1, startDate = "2027-06-01", endDate = "2027-06-01" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);

        // ...until HR rejects the first one.
        var admin = app.ClientWithToken(await app.LoginAsync("EMP000", EssApp.AdminPassword));
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync($"/LeaveApplication/status/{leaveId}", new { status = "Rejected" }, ct)).StatusCode);

        var retry = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { leaveTypeId = 1, startDate = "2027-06-01", endDate = "2027-06-01" }, ct);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Leave_beyond_the_remaining_balance_is_refused()
    {
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-GREEDY", annualLeaveDays: 3);
        var submit = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { leaveTypeId = 1, startDate = "2027-02-01", endDate = "2027-02-10" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, submit.StatusCode);
    }

    [Fact]
    public async Task Employee_cannot_file_leave_for_someone_else()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-SNEAKY");
        var submit = await employee.PostAsJsonAsync("/LeaveApplication/submit",
            new { employeeId = "EMP002", leaveTypeId = 1, startDate = "2027-03-01", endDate = "2027-03-01" }, ct);

        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        Assert.All((await Data(submit)).EnumerateArray(), l => Assert.Equal("T-SNEAKY", l.GetProperty("employeeId").GetString()));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var ct = TestContext.Current.CancellationToken;
        await app.CreateActivatedEmployeeAsync("T-LOCK");
        var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber = "T-LOCK", password = EssApp.NewPassword() }, ct);

        var correct = await client.PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber = "T-LOCK", password = EssApp.EmployeePassword }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_revokes_existing_tokens()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-ROTATE");
        Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync("/LeaveApplication/balance/T-ROTATE", ct)).StatusCode);

        await Task.Delay(1100, ct); // tokens have one-second precision
        var change = await employee.PostAsJsonAsync("/DataTransfer/ChangePassword",
            new { currentPassword = EssApp.EmployeePassword, newPassword = EssApp.NewPassword() }, ct);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await employee.GetAsync("/LeaveApplication/balance/T-ROTATE", ct)).StatusCode);
    }

    [Fact]
    public async Task Deleted_users_token_stops_working()
    {
        var ct = TestContext.Current.CancellationToken;
        var (employee, _) = await app.CreateActivatedEmployeeAsync("T-GONE");
        var admin = app.ClientWithToken(await app.LoginAsync("EMP000", EssApp.AdminPassword));

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/DataTransfer/DeleteUser/T-GONE", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await employee.GetAsync("/LeaveApplication/balance/T-GONE", ct)).StatusCode);
    }

    [Fact]
    public async Task HR_cannot_create_an_admin()
    {
        var (hr, _) = await app.CreateActivatedEmployeeAsync("T-HR", role: "HR");
        var response = await hr.PostAsJsonAsync("/DataTransfer/CreateEmployee", new
        {
            employeeNumber = "T-NEWADMIN",
            fullName = "Sneaky Admin",
            email = "sneaky@test.example",
            phoneNumber = "+254700000001",
            role = "Admin"
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_and_wrong_password_logins_look_the_same()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        var unknown = await client.PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber = "NOPE-404", password = EssApp.NewPassword() }, ct);
        var wrong = await client.PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber = "EMP000", password = EssApp.NewPassword() }, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(ct), await wrong.Content.ReadAsStringAsync(ct));
    }
}

public class RateLimitTests(StrictRateLimitEssApp app) : IClassFixture<StrictRateLimitEssApp>
{
    [Fact]
    public async Task Login_is_rate_limited_per_client()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            codes.Add((await client.PostAsJsonAsync("/DataTransfer/Login", new { employeeNumber = "NOPE", password = EssApp.NewPassword() }, ct)).StatusCode);

        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }
}
