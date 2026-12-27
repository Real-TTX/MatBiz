using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>
/// Reading a PDF in a process of its own (W-04). The library that opens it can be made to call itself without end or to ask for more memory than there is, and
/// either ends the process it runs in. So that is one which has nothing: no web server, no database, no data folder, no settings and no secrets, only the
/// bytes on its input and what it read on its output. It has little memory, little time, and any end but a clean one means "cannot be read".
/// </summary>
/// <remarks>
/// Input: four bytes (little endian) with the length of a JSON array of texts (what is the company's own), the array, the file until the end. Output: the
/// JSON of a <see cref="ReadInvoiceDto"/>, or <c>null</c>, and the exit code 0. A length of zero (no array) asks for the text of the first pages (C-06): then the
/// output is the JSON of a <see cref="PdfText"/>, or <c>null</c>.
/// </remarks>
public static class InvoiceReaderProcess
{
    /// <summary>The one argument the host is started with to be this process.</summary>
    public const string Verb = "--read-invoice";

    /// <summary>The most memory of the process that reads: two of them and the application fit into a container of 900 MB.</summary>
    internal const long MemoryLimit = 256L * 1024 * 1024;

    /// <summary>The longest answer that is taken: an invoice with every line it may have stays far below.</summary>
    internal const int MostAnswer = 8 * 1024 * 1024;

    /// <summary>The most characters of the text of a file that is given to somebody else to read (C-06).</summary>
    internal const int MostText = 20_000;

    private const int MostOwn = 1024 * 1024;

    /// <summary>A stack that parsers of nested files do not get to the end of before their own limits hold.</summary>
    internal const int StackSize = 16 * 1024 * 1024;

    /// <summary>The process ends by itself after that, should the one that started it be gone.</summary>
    private static readonly TimeSpan LongestLife = TimeSpan.FromSeconds(45);

    /// <summary>How long the end of a killed process is waited for before its place is given to the next.</summary>
    private static readonly TimeSpan End = TimeSpan.FromSeconds(5);

    /// <summary>What .NET needs of the environment to start; everything else stays with the application (its settings have passwords).</summary>
    private static readonly string[] Needed =
        ["SystemRoot", "windir", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "LD_LIBRARY_PATH", "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"];

    // ------------------------------------------------------------------------------------------------------------- the process that reads

    /// <summary>
    /// The process with the argument <see cref="Verb"/>: reads one file from its input and ends. Started by hand it does nothing.
    /// </summary>
    /// <returns>The exit code: 0 with an answer, 1 when the file ended it, 2 without a file.</returns>
    public static int Run()
    {
        if (!Console.IsInputRedirected)
        {
            Console.Error.WriteLine(Verb + ": MatBiz starts this itself to read a PDF.");
            return 2;
        }

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Console.SetOut(TextWriter.Null);
        using var life = new Timer(_ => Environment.Exit(1), null, LongestLife, Timeout.InfiniteTimeSpan);
        GoFirst();
        var code = 1;
        var thread = new Thread(() => code = Read(input, output), StackSize) { Name = "invoice-reader" };
        thread.Start();
        thread.Join();
        return code;
    }

    /// <summary>Reads what is on <paramref name="input"/> and writes the answer.</summary>
    internal static int Read(Stream input, Stream output)
    {
        try
        {
            var length = new byte[sizeof(int)];
            if (input.ReadAtLeast(length, length.Length, throwOnEndOfStream: false) < length.Length || BinaryPrimitives.ReadInt32LittleEndian(length) is < 0 or > MostOwn)
            {
                return 2;
            }

            var own = new byte[BinaryPrimitives.ReadInt32LittleEndian(length)];
            input.ReadExactly(own);
            var isText = own.Length == 0;
            var options = new EInvoiceReadOptions { Own = isText ? [] : JsonSerializer.Deserialize<string[]>(own, BizJson.Options) ?? [] };
            using var content = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = input.Read(buffer)) > 0;)
            {
                if (content.Length + read > options.MaxBytes)
                {
                    return 1;
                }

                content.Write(buffer, 0, read);
            }

            if (isText && content.Length == 0)
            {
                return 2;
            }

            var answer = isText
                ? JsonSerializer.SerializeToUtf8Bytes(EInvoiceReader.Text(content.ToArray(), MostText) is { } text ? new PdfText(text.Text, text.IsPartial) : null, BizJson.Options)
                : JsonSerializer.SerializeToUtf8Bytes(EInvoiceReader.Read(content.ToArray(), options) is { } invoice ? InvoiceFileReader.Dto(invoice) : null, BizJson.Options);
            output.Write(answer);
            output.Flush();
            return 0;
        }
        catch (Exception)
        {
            // out of memory, or whatever the file does to the library: there is no answer, and nobody reads a message
            return 1;
        }
    }

    /// <summary>When the memory of the machine or the container runs out, Linux ends this process and not the application or the database.</summary>
    private static void GoFirst()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            File.WriteAllText("/proc/self/oom_score_adj", "1000");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // not everywhere allowed; the limit of its own memory holds anyway
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the one that starts it

    /// <summary>
    /// What <paramref name="program"/> reads in <paramref name="content"/>. When this returns or throws, the process is gone with everything it started.
    /// </summary>
    /// <returns>The invoice, or null for none; and why the file could not be read, null when there was an answer.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> ended the reading.</exception>
    internal static Task<(ReadInvoiceDto? Read, string? Failure)> ReadAsync(InvoiceReaderProgram program, byte[] content, IReadOnlyList<string> own, CancellationToken ct) =>
        AnswerOfAsync<ReadInvoiceDto>(program, content, own, ct);

    /// <summary>The text of the first pages of <paramref name="content"/> (C-06), under the same rules.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> ended the reading.</exception>
    internal static Task<(PdfText? Read, string? Failure)> TextAsync(InvoiceReaderProgram program, byte[] content, CancellationToken ct) =>
        AnswerOfAsync<PdfText>(program, content, own: null, ct);

    private static async Task<(T? Read, string? Failure)> AnswerOfAsync<T>(InvoiceReaderProgram program, byte[] content, IReadOnlyList<string>? own, CancellationToken ct)
        where T : class
    {
        using var process = new Process { StartInfo = StartOf(program) };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            return (null, "the process did not start: " + e.GetType().Name);
        }

        var streams = Task.CompletedTask;
        try
        {
            GiveWay(process);
            var answer = AnswerAsync(process.StandardOutput.BaseStream, ct);
            var question = AskAsync(process.StandardInput.BaseStream, content, own, ct);
            streams = Task.WhenAll(answer, question, process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct));

            // a pipe does not always listen to the token: the end of the process ends what still hangs in it
            await question.WaitAsync(ct);
            if (await answer.WaitAsync(ct) is not { } bytes)
            {
                return (null, "the answer is too long");
            }

            await process.WaitForExitAsync(ct);
            return process.ExitCode != 0 ? (null, "exit code " + process.ExitCode) : (JsonSerializer.Deserialize<T>(bytes, BizJson.Options), null);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return (null, e.GetType().Name);
        }
        finally
        {
            await EndAsync(process, streams);
        }
    }

    internal static ProcessStartInfo StartOf(InvoiceReaderProgram program)
    {
        var start = new ProcessStartInfo(program.FileName, program.Arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var needed = Needed.Select(n => (Name: n, Value: Environment.GetEnvironmentVariable(n))).Where(n => !string.IsNullOrEmpty(n.Value)).ToList();
        start.Environment.Clear();
        foreach (var (name, value) in needed)
        {
            start.Environment[name] = value;
        }

        start.Environment["DOTNET_GCHeapHardLimit"] = "0x" + MemoryLimit.ToString("X", System.Globalization.CultureInfo.InvariantCulture);

        // the settings of the server are for one that runs for weeks: here one small heap, no thread beside it, nothing to connect a debugger to
        start.Environment["DOTNET_gcServer"] = "0";
        start.Environment["DOTNET_gcConcurrent"] = "0";
        start.Environment["DOTNET_TieredPGO"] = "0";
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        return start;
    }

    private static async Task AskAsync(Stream input, byte[] content, IReadOnlyList<string>? own, CancellationToken ct)
    {
        try
        {
            await using (input)
            {
                var names = own is null ? [] : JsonSerializer.SerializeToUtf8Bytes(own, BizJson.Options);
                var length = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(length, names.Length);
                await input.WriteAsync(length, ct);
                await input.WriteAsync(names, ct);
                await input.WriteAsync(content, ct);
            }
        }
        catch (IOException)
        {
            // it ended before it had read everything: its exit code says the rest
        }
    }

    /// <summary>The answer; null when it is longer than any can be.</summary>
    private static async Task<byte[]?> AnswerAsync(Stream output, CancellationToken ct)
    {
        using var answer = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = await output.ReadAsync(buffer, ct)) > 0;)
        {
            if (answer.Length + read > MostAnswer)
            {
                return null;
            }

            answer.Write(buffer, 0, read);
        }

        return answer.ToArray();
    }

    /// <summary>People at their pages go first.</summary>
    private static void GiveWay(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // it is through already, or nobody may change it
        }
    }

    private static async Task EndAsync(Process process, Task streams)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            using var patience = new CancellationTokenSource(End);
            await process.WaitForExitAsync(patience.Token);
            await streams.WaitAsync(patience.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or Win32Exception or IOException or AggregateException)
        {
            // the streams end with the process; what they say then is of no interest
        }
    }
}
