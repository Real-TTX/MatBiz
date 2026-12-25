using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Pos.Pages.Registers;

/// <summary>The tills of the company (<c>/pos/Registers</c>).</summary>
[RequireRight(PosRights.Manage)]
public sealed class IndexModel(RegisterService registers, IBizHost host) : PosPage(host)
{
    /// <summary>The tills, those in use first.</summary>
    public IReadOnlyList<PosRegisterDto> Registers { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Registers = await registers.ListAsync(ct);
}
