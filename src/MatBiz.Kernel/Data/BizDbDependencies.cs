using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Data;

/// <summary>
/// What every <see cref="BizDbContext"/> needs from MatBiz, so a module's context has one parameter besides its options: who acts and the
/// connection (<see cref="IBizHost"/>), where audit records go (<see cref="IAuditSink"/>) and the layout of the database
/// (<see cref="BizDataOptions"/>). Registered scoped by the kernel.
/// </summary>
/// <param name="host">The host of the call.</param>
/// <param name="audit">The audit sink.</param>
/// <param name="data">The layout of the database (the prefix of the schemas).</param>
public sealed class BizDbDependencies(IBizHost host, IAuditSink audit, BizDataOptions data)
{
    /// <summary>For <c>dotnet ef</c>: nobody acts, nothing is audited, no prefix, a database that is never opened.</summary>
    public static BizDbDependencies DesignTime { get; } = new(new DesignTimeHost(), NoAuditSink.Instance, new BizDataOptions());

    /// <summary>Who acts, the clock, the connection.</summary>
    public IBizHost Host { get; } = host;

    /// <summary>Where audit records go.</summary>
    public IAuditSink Audit { get; } = audit;

    /// <summary>The layout of the database.</summary>
    public BizDataOptions Data { get; } = data;

    /// <summary>The host of <c>dotnet ef</c>: nobody, the system clock, a database on this machine that the tool never opens for <c>migrations add</c>.</summary>
    private sealed class DesignTimeHost : IBizHost
    {
        public BizActor Actor => BizActor.Nobody;

        public TimeProvider Clock => TimeProvider.System;

        public string ConnectionString => "Host=localhost;Database=matbiz_design;Username=matbiz;Password=matbiz";

        public string DataDirectory => Path.GetTempPath();

        public string BasePath => "/";

        public string Layout => "_Layout";

        public IDisposable RunAs(BizActor actor) => new Nothing();

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
