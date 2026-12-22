// Types that break the rules of ARCHITECTURE section 3 on purpose: ArchitectureRulesTests shows that each rule reports its type. The real
// tests skip the namespace MatBiz.Tests.Architecture.Bad (ArchitectureRules.BadNamespace).

using MatBiz.Contracts.Sample;
using MatBiz.Tests.Architecture.Bad.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tests.Architecture.Bad.Data
{
    /// <summary>An entity that is public (it should be internal).</summary>
    public sealed class BadEntity
    {
        public long Id { get; set; }
    }

    /// <summary>A DbContext that is public (it should be internal).</summary>
    public sealed class BadDbContext(DbContextOptions<BadDbContext> options) : DbContext(options)
    {
        public DbSet<BadEntity> Entities => Set<BadEntity>();
    }
}

namespace MatBiz.Tests.Architecture.Bad.Business
{
    /// <summary>A service that hands out a query instead of DTOs.</summary>
    public sealed class QueryableService
    {
        public IQueryable<SampleNoteDto> Notes() => Enumerable.Empty<SampleNoteDto>().AsQueryable();
    }

    /// <summary>A service that returns an entity instead of a DTO.</summary>
    public sealed class EntityService
    {
        public BadEntity Find(long id) => new() { Id = id };
    }

    /// <summary>A service that reads the request instead of asking IBizHost.</summary>
    public sealed class RequestService(IHttpContextAccessor accessor)
    {
        public string Path => accessor.HttpContext?.Request.Path.Value ?? string.Empty;
    }
}

namespace MatBiz.Tests.Architecture.Bad.Pages
{
    /// <summary>A page that reaches past the services into the data: in a signature and in a method body.</summary>
    public sealed class DataReadingPage
    {
        public int Count(BadDbContext db) => db.Entities.Count();

        public Type Kind() => typeof(BadEntity);
    }

    /// <summary>A page that takes its page number from the route value <c>page</c>; what says "from the query" is right.</summary>
    public sealed class AlwaysFirstPage : PageModel
    {
        [BindProperty(SupportsGet = true, Name = "page")]
        public int Number { get; set; }

        [FromQuery(Name = "page")]
        public int Right { get; set; }

        public void OnGetPreview(int? page) => Number = page ?? 1;

        public void OnGetRight([FromQuery(Name = "page")] int? page) => Right = page ?? 1;
    }
}
