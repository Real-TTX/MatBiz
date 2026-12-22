using System.Collections.Concurrent;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Tests.Files;

/// <summary>
/// The app of the file tests: a test owner of the kind <c>filestest.thing</c> (<see cref="ThingAccess"/>), uploads limited to 1 MB, and the API
/// of files and attachments under <c>/api/apps/v1</c> (K-16 mounts it in the product).
/// </summary>
public sealed class FilesFactory : BizFactory
{
    /// <summary>The kind of record of the test owner.</summary>
    public const string ThingType = "filestest.thing";

    /// <summary>The limit of an upload in these tests.</summary>
    public const int MaxSizeMb = 1;

    public FilesFactory()
        : base(services =>
        {
            services.AddAttachmentAccess<ThingAccess>();
            services.AddSingleton(new KernelFileOptions { MaxSizeMb = MaxSizeMb });
            services.AddSingleton<IStartupFilter, FilesApiEndpoints>();
        })
    {
    }

    /// <summary>The things of the test owner: the company each one is in and what a person (not an administrator) may do with it.</summary>
    public static ConcurrentDictionary<Guid, Thing> Things { get; } = new();

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>A new thing in <paramref name="companyId"/>.</summary>
    public static RecordRef NewThing(long companyId, bool read = true, bool write = true)
    {
        var id = Guid.CreateVersion7();
        Things[id] = new Thing(companyId, read, write);
        return new RecordRef(ThingType, id);
    }

    /// <summary>The data folder's files, relative to it, with '/' between folders.</summary>
    public IReadOnlyList<string> DataFiles() =>
        Directory.Exists(DataDirectory)
            ? [.. Directory.EnumerateFiles(DataDirectory, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(DataDirectory, f).Replace('\\', '/')).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>A thing of the test owner.</summary>
    public sealed record Thing(long CompanyId, bool Read, bool Write);

    /// <summary>The test owner: a thing exists in its company; an administrator may do everything, a person what <see cref="Thing"/> says.</summary>
    private sealed class ThingAccess(IBizHost host) : IAttachmentAccess
    {
        public string RecordType => ThingType;

        public Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
        {
            var actor = host.Actor;
            if (!Things.TryGetValue(recordId, out var thing) || thing.CompanyId != actor.CompanyId)
            {
                return Task.FromResult(AttachmentRights.None);
            }

            return Task.FromResult(actor.IsAdmin ? new AttachmentRights(true, true) : new AttachmentRights(thing.Read, thing.Read && thing.Write));
        }
    }

    /// <summary>Mounts <see cref="FilesApi"/> under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class FilesApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/attachments", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/files", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => FilesApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}
