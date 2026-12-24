using System.Reflection;
using System.Runtime.InteropServices;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>
/// The program that reads the PDF of a stranger in a process of its own (W-04): the host itself with the one argument <see cref="InvoiceReaderProcess.Verb"/>.
/// Only the host knows what it is started with, so it registers this; an application that does not reads no PDFs.
/// </summary>
/// <param name="FileName">The program.</param>
/// <param name="Arguments">Its arguments.</param>
public sealed record InvoiceReaderProgram(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// How <paramref name="host"/>, the assembly with the entry point, is started: its file with the <c>dotnet</c> this process runs on (the container, tests,
    /// <c>dotnet run</c>), or the program itself when it brings its runtime along. Null when neither is there.
    /// </summary>
    public static InvoiceReaderProgram? Of(Assembly host)
    {
        ArgumentNullException.ThrowIfNull(host);
#pragma warning disable IL3000 // empty in a program of one file, which is the second case
        var file = host.Location;
#pragma warning restore IL3000
        if (file.Length > 0 && File.Exists(Path.ChangeExtension(file, ".runtimeconfig.json")))
        {
            // <dotnet>/shared/Microsoft.NETCore.App/<version>/
            var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
            if (File.Exists(dotnet))
            {
                return new InvoiceReaderProgram(dotnet, [file, InvoiceReaderProcess.Verb]);
            }
        }

        return Environment.ProcessPath is { } own && string.Equals(Path.GetFileNameWithoutExtension(own), host.GetName().Name, StringComparison.OrdinalIgnoreCase)
            ? new InvoiceReaderProgram(own, [InvoiceReaderProcess.Verb])
            : null;
    }
}
