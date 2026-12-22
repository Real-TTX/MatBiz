using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Devices;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary><see cref="MatBizClient"/> of MatBiz.Contracts against the app (K-16): sign-in, <c>me</c>, <c>changes</c>, disconnect.</summary>
[Collection(AppCollection.Name)]
public sealed class MatBizClientTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_client_signs_in_reads_me_and_changes_and_disconnects()
    {
        var company = await app.CreateCompanyAsync("Klient");
        var account = await app.CreateAccountAsync(companies: company);
        using var http = app.CreateClient();
        var client = new MatBizClient(http, http.BaseAddress!);

        var start = await client.StartDeviceAsync(DeviceClients.Desktop, "KLAUS-PC", "windows");
        Assert.Equal(DevicePollState.Pending, (await client.PollDeviceAsync(start.DeviceCode)).State);
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().DecideAsync(start.UserCode, allow: true));
        var poll = await client.PollDeviceAsync(start.DeviceCode);
        Assert.Equal(DevicePollState.Token, poll.State);
        Assert.Equal(poll.Token!.Token, client.Token);
        Assert.Equal(DevicePollState.Expired, (await client.PollDeviceAsync(start.DeviceCode)).State);

        var me = await client.MeAsync();
        Assert.Equal(account.Email, me.Person!.Email);
        Assert.Equal("KLAUS-PC", me.Device!.Name);
        Assert.Equal(company.AppId, me.Company!.Id);

        client.Company = company.AppId;
        var changes = await client.ChangesAsync(null);
        Assert.True(changes.Full);
        var next = await client.ChangesAsync(changes.Cursor);
        Assert.False(next.Full);

        await client.DisconnectAsync();
        Assert.Null(client.Token);
        client.Token = poll.Token.Token;
        var error = await Assert.ThrowsAsync<MatBizApiException>(() => client.MeAsync());
        Assert.Equal((401, ApiCodes.Unauthorized), (error.Status, error.Code));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [DatabaseFact]
    public async Task A_refused_company_is_an_exception_with_its_code()
    {
        var company = await app.CreateCompanyAsync("Klient-Fremd");
        var account = await app.CreateAccountAsync();
        using var http = app.CreateClient();
        var client = new MatBizClient(http, http.BaseAddress!, await app.DeviceTokenAsync(account, "LENA-PC"), company.AppId);

        var error = await Assert.ThrowsAsync<MatBizApiException>(() => client.MeAsync());
        Assert.Equal((403, ApiCodes.CompanyForbidden), (error.Status, error.Code));
    }

    [Fact]
    public void Unknown_fields_and_enum_values_do_not_break_the_client()
    {
        const string json = """
            {
              "person": { "id": "8c0c3a4e-2f4f-4c55-9a3f-2b0d9f0a1c11", "name": "Anna", "email": "anna@example.com", "language": "de", "timeZone": "Europe/Berlin", "nickname": "A" },
              "device": null,
              "server": { "name": "MatBiz", "version": "9.9.9", "time": "2030-01-01T00:00:00Z", "region": "eu" },
              "companies": [],
              "company": null,
              "rights": [ "contacts.read" ],
              "modules": [],
              "features": [],
              "somethingNew": { "deep": [ 1, 2, 3 ] }
            }
            """;
        var me = JsonSerializer.Deserialize(json, MatBizJson.Default.MeDto)!;
        Assert.Equal("Anna", me.Person!.Name);
        Assert.Equal(["contacts.read"], me.Rights);

        var options = new JsonSerializerOptions { Converters = { new TolerantEnumConverterFactory() } };
        Assert.Equal(DevicePollState.Denied, JsonSerializer.Deserialize<DevicePollState>("\"denied\"", options));
        Assert.Equal(default, JsonSerializer.Deserialize<DevicePollState>("\"SomethingNew\"", options));
        Assert.Equal(default, JsonSerializer.Deserialize<DevicePollState>("42", options));
        Assert.Equal("\"Expired\"", JsonSerializer.Serialize(DevicePollState.Expired, options));
    }
}
