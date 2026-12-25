using MatBiz.Contracts.Pos;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IReceiptSigner"/> while no module brings a technical security device (X-05): nothing is signed.</summary>
public sealed class NullReceiptSigner : IReceiptSigner
{
    public bool Available => false;

    public Task<ReceiptSignature?> SignAsync(ReceiptToSign receipt, CancellationToken ct = default) => Task.FromResult<ReceiptSignature?>(null);
}
