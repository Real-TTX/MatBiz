using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Client;

/// <summary><c>PUT</c> and <c>DELETE</c> of a module carry the revision the client saw (K-16, <c>ApiRevision</c>).</summary>
[Collection(ClientCollection.Name)]
public sealed class RevisionTests(ClientFactory app)
{
    [DatabaseFact]
    public async Task A_put_with_an_old_revision_answers_409_with_the_current_record_and_saves_nothing()
    {
        var company = await app.CreateCompanyAsync("Revision");
        var admin = TestActors.Admin(company.Id);
        var id = (await app.AddThingsAsync(admin, 1, title: "Alt"))[0];
        var client = app.ClientAs(admin);

        using (var stale = await client.PutAsJsonAsync(ClientKit.Api + "alpha/things/" + id, new ThingInput(null, "Neu", 0)))
        {
            var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
            var current = problem.GetProperty("current");
            Assert.Equal(("Alt 1", 1L), (current.GetProperty("title").GetString(), current.GetProperty("revision").GetInt64()));
            Assert.Equal(1, problem.GetProperty("currentRevision").GetInt64());
        }

        Assert.Equal(1, await app.CountAsync(admin, "Alt 1"));
        Assert.Equal(0, await app.CountAsync(admin, "Neu"));

        using (var fresh = await client.PutAsJsonAsync(ClientKit.Api + "alpha/things/" + id, new ThingInput(null, "Neu", 1)))
        {
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
            Assert.Equal(2, (await fresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64());
        }

        using (var oldDelete = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, ClientKit.Api + "alpha/things/" + id) { Content = JsonContent.Create(new ThingInput(null, null, 1)) }))
        {
            await oldDelete.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
        }

        using (var delete = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, ClientKit.Api + "alpha/things/" + id) { Content = JsonContent.Create(new ThingInput(null, null, 2)) }))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        Assert.Equal(0, await app.CountAsync(admin, "Neu"));
    }
}

/// <summary><c>Idempotency-Key</c> and the id a client chooses (K-16).</summary>
[Collection(ClientCollection.Name)]
public sealed class IdempotencyTests(ClientFactory app)
{
    [DatabaseFact]
    public async Task The_same_key_with_the_same_body_answers_the_same_and_creates_nothing_twice()
    {
        var company = await app.CreateCompanyAsync("Idempotenz");
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        var key = Guid.NewGuid().ToString("D");

        var (status, body) = await PostAsync(client, new ThingInput(null, "Einmal", null), key);
        Assert.Equal(HttpStatusCode.Created, status);
        var again = await PostAsync(client, new ThingInput(null, "Einmal", null), key);
        Assert.Equal(status, again.Status);
        Assert.Equal(Same(body), Same(again.Body));
        Assert.Equal(1, await app.CountAsync(admin, "Einmal"));

        var other = await PostAsync(client, new ThingInput(null, "Anders", null), key);
        Assert.Equal((HttpStatusCode)422, other.Status);
        Assert.Equal(ApiCodes.IdempotencyMismatch, JsonDocument.Parse(other.Body).RootElement.GetProperty("code").GetString());
        Assert.Equal(0, await app.CountAsync(admin, "Anders"));

        // another caller may use the same key for its own call
        var stranger = await PostAsync(app.ClientAs(TestActors.Person(company.Id)), new ThingInput(null, "Fremd", null), key);
        Assert.Equal(HttpStatusCode.Created, stranger.Status);
    }

    [DatabaseFact]
    public async Task A_create_with_a_known_client_id_answers_the_existing_record()
    {
        var company = await app.CreateCompanyAsync("Client-Id");
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        var id = Guid.NewGuid();

        var first = await PostAsync(client, new ThingInput(id, "Gewaehlt", null), key: null);
        Assert.Equal(HttpStatusCode.Created, first.Status);
        var second = await PostAsync(client, new ThingInput(id, "Gewaehlt", null), key: null);
        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Equal(id, JsonDocument.Parse(second.Body).RootElement.GetProperty("id").GetGuid());

        // after the 24 hours of a key as well
        var key = Guid.NewGuid().ToString("D");
        await PostAsync(client, new ThingInput(id, "Gewaehlt", null), key);
        app.Clock.Advance(TimeSpan.FromHours(25));
        var late = await PostAsync(client, new ThingInput(id, "Gewaehlt", null), key);
        Assert.Equal(HttpStatusCode.OK, late.Status);
        Assert.Equal(1, await app.CountAsync(admin, "Gewaehlt"));
    }

    // the kept answer is jsonb: the same JSON, perhaps written another way
    private static string Same(string json)
    {
        var root = JsonDocument.Parse(json).RootElement;
        return string.Join("|", root.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "=" + p.Value.GetRawText()));
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(HttpClient client, ThingInput input, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ClientKit.Api + "alpha/things") { Content = JsonContent.Create(input) };
        if (key is not null)
        {
            request.Headers.Add(ApiHeaders.IdempotencyKey, key);
        }

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
