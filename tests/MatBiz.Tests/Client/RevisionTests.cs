using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
    public async Task A_call_that_ended_with_its_server_does_not_block_its_key_for_a_day()
    {
        var company = await app.CreateCompanyAsync("Abgebrochen");
        var key = Guid.NewGuid().ToString("D");
        Task<IdempotencyBegin> BeginAsync() => app.AsAsync(TestActors.Admin(company.Id), sp =>
            sp.GetRequiredService<IdempotencyStore>().BeginAsync("geraet", key, "POST", "/things", "hash"));

        var first = await BeginAsync();
        Assert.Equal(IdempotencyOutcome.Started, first.Outcome);
        Assert.Equal(IdempotencyOutcome.InProgress, (await BeginAsync()).Outcome);

        // the server went down in the middle: no answer was kept, and the time a call can take is over
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<IdempotencyKey>()
            .Where(k => k.Id == first.Id).ExecuteUpdateAsync(u => u.SetProperty(k => k.CreatedAt, k => k.CreatedAt - IdempotencyStore.LongestCall - TimeSpan.FromMinutes(1))));
        var next = await BeginAsync();
        Assert.Equal((IdempotencyOutcome.Started, first.Id), (next.Outcome, next.Id));

        // one of them goes on, the others wait for it
        Assert.Equal(IdempotencyOutcome.InProgress, (await BeginAsync()).Outcome);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IdempotencyStore>().CompleteAsync(next.Id!.Value, 201, "{}"));
        Assert.Equal(IdempotencyOutcome.Replay, (await BeginAsync()).Outcome);
    }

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
    public async Task A_call_with_a_key_runs_to_its_end_when_the_client_gives_up()
    {
        var company = await app.CreateCompanyAsync("Client weg");
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        foreach (var path in new[] { "alpha/things", "alpha/things/request" })
        {
            var key = Guid.NewGuid().ToString("D");
            var input = new ThingInput(null, "Weg " + path, null);
            Assert.False(await GiveUpAsync(path, input, key), path);

            // the client asks again: it gets the answer of the first call, which may still be on its way
            using var again = await AnswerAsync(client, path, input, key);
            Assert.Equal(1, await app.CountAsync(admin, input.Title!));
            Assert.Equal((path, HttpStatusCode.Created, true), (path, again.StatusCode, again.Headers.Contains("Idempotent-Replayed")));
            Assert.Equal(input.Title, JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement.GetProperty("title").GetString());

            // without a key a call stops with its client, as before
            Assert.True(await GiveUpAsync(path, input with { Title = "Ohne " + path }, key: null), path);
        }

        // whether the call was told to stop when its client gave up
        async Task<bool> GiveUpAsync(string path, ThingInput input, string? key)
        {
            var stop = app.Gate.Hold(input.Title!);
            using var gone = new CancellationTokenSource();
            var call = SendAsync(client, path, input, key, gone.Token);
            await stop.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await gone.CancelAsync();
            stop.Go.SetResult();
            var told = await stop.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
            return told;
        }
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
        using var response = await SendAsync(client, "alpha/things", input, key, CancellationToken.None);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, ThingInput input, string? key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ClientKit.Api + path) { Content = JsonContent.Create(input) };
        if (key is not null)
        {
            request.Headers.Add(ApiHeaders.IdempotencyKey, key);
        }

        return await client.SendAsync(request, ct);
    }

    // the answer once the first call with the key is over
    private static async Task<HttpResponseMessage> AnswerAsync(HttpClient client, string path, ThingInput input, string key)
    {
        for (var i = 0; ; i++)
        {
            var response = await SendAsync(client, path, input, key, CancellationToken.None);
            if (response.StatusCode != HttpStatusCode.Conflict || i == 100)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(50);
        }
    }
}
