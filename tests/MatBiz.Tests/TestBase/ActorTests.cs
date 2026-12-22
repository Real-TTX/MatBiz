using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.TestBase;

/// <summary>Acting as someone: <see cref="BizFactory.AsAsync{T}"/> for services, <see cref="BizFactory.ClientAs"/> for requests.</summary>
[Collection(AppCollection.Name)]
public sealed class ActorTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_service_sees_the_actor_of_the_scope()
    {
        var inside = await app.AsAsync(TestActors.Person(7, "sample.read", "sample.write"), sp => Task.FromResult(Probe(sp).See()));
        var outside = await app.InScopeAsync(sp => Task.FromResult(Probe(sp).See()));

        Assert.Equal(TestActors.PersonId, inside.PersonId);
        Assert.Equal(7, inside.CompanyId);
        Assert.Equal(["sample.read", "sample.write"], inside.Rights);
        Assert.False(inside.IsAdmin);

        Assert.Null(outside.PersonId);
        Assert.Null(outside.CompanyId);
        Assert.Empty(outside.Rights);
        Assert.False(outside.IsAdmin);
    }

    [DatabaseFact]
    public async Task Scopes_nest_and_end()
    {
        var seen = await app.AsAsync(TestActors.Admin(1), async sp =>
        {
            var host = sp.GetRequiredService<IBizHost>();
            long? inner;
            using (host.RunAs(TestActors.System(2)))
            {
                inner = host.Actor.CompanyId;
            }

            await Task.Yield();
            return (inner, after: host.Actor.CompanyId);
        });

        Assert.Equal(2, seen.inner);
        Assert.Equal(1, seen.after);
    }

    [DatabaseFact]
    public async Task A_request_of_ClientAs_runs_as_its_actor()
    {
        var admin = await app.ClientAs(TestActors.Admin(3)).GetJsonAsync<ActorSeen>(ActorProbe.Path);
        var person = await app.ClientAs(TestActors.Person(4, "sample.read")).GetJsonAsync<ActorSeen>(ActorProbe.Path);
        var nobody = await app.NewClient().GetJsonAsync<ActorSeen>(ActorProbe.Path);

        Assert.Equal((TestActors.AdminId, 3L, true), (admin.PersonId, admin.CompanyId, admin.IsAdmin));
        Assert.Equal((TestActors.PersonId, 4L, false), (person.PersonId, person.CompanyId, person.IsAdmin));
        Assert.Equal(["sample.read"], person.Rights);
        Assert.Null(nobody.PersonId);
        Assert.Null(nobody.CompanyId);
    }

    [DatabaseFact]
    public async Task A_made_up_header_value_is_nobody()
    {
        var client = app.NewClient();
        client.DefaultRequestHeaders.Add(TestBizHost.Header, "made-up");

        var seen = await client.GetJsonAsync<ActorSeen>(ActorProbe.Path);

        Assert.Null(seen.PersonId);
        Assert.False(seen.IsAdmin);
    }

    private static ActorProbe Probe(IServiceProvider sp) => ActivatorUtilities.CreateInstance<ActorProbe>(sp);
}
