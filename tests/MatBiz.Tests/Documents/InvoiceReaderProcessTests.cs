using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Rendering.EInvoicing;
using MatBiz.Tests.Purchasing;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Documents;

/// <summary>
/// PDFs of strangers are read in a process of their own (W-04): whatever one does to the library that opens it, the application goes on, and its place is free
/// for the next. The harmful files here end the process that reads them, so none of these tests ever opens one itself.
/// </summary>
public sealed class InvoiceReaderProcessTests
{
    private static readonly InvoiceReaderProgram Program = InvoiceReaderProgram.Of(typeof(HostSettings).Assembly) ?? throw new InvalidOperationException("The host is not beside the tests.");

    private readonly Notes _log = new();

    private InvoiceFileReader Reader(InvoiceReaderProgram? program, double seconds = 60) => new(_log, program) { Limit = TimeSpan.FromSeconds(seconds) };

    private static string Json(ReadInvoiceDto? read) => JsonSerializer.Serialize(read, BizJson.Options);

    [Fact]
    public async Task An_ordinary_pdf_is_read_as_in_the_process_itself()
    {
        using var reader = Reader(Program);
        var zugferd = StrangerPdf.Invoice(new SupplierPaper { Lines = [new("Verst\u00e4rker", 2m, 100m)] }.Xml(), "Rechnung");
        var read = await reader.ReadAsync(zugferd, []);
        Assert.Equal((InvoiceSources.PdfXml, true, "RE-4711", 238m, "Verst\u00e4rker"), (read!.Source, read.Exact, read.Number, read.Totals!.Payable, read.Lines[0].Name));
        Assert.Equal(Json(InvoiceFileReader.Dto(EInvoiceReader.Read(zugferd)!)), Json(read));

        // what is the company's own goes along: its VAT id is never the supplier's
        var text = StrangerPdf.Invoice(null, "Muster GmbH, USt-IdNr. DE136695976", "An Einkauf GmbH, USt-IdNr. DE811569869", "Rechnungsnummer: 2026-77", "Rechnungsdatum: 10.06.2026", "Gesamtbetrag 119,00 EUR");
        string[] own = ["DE136695976"];
        read = await reader.ReadAsync(text, own);
        Assert.Equal((InvoiceSources.Pdf, false), (read!.Source, read.Exact));
        Assert.Equal(Json(InvoiceFileReader.Dto(EInvoiceReader.Read(text, new EInvoiceReadOptions { Own = own })!)), Json(read));
        Assert.NotEqual("DE136695976", read.Seller?.VatId);

        // a PDF that is none is no failure of the process
        Assert.Null(await reader.ReadAsync("%PDF-1.7\nnothing"u8.ToArray(), []));
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public async Task A_harmful_pdf_ends_only_the_process_that_reads_it()
    {
        using var reader = Reader(Program, 12);
        var normal = StrangerPdf.Invoice(new SupplierPaper().Xml(), "Rechnung");
        foreach (var (name, make) in StrangerPdf.Harmful)
        {
            // both places at once, and both are free again
            var file = make();
            Assert.True(file.Length < 1024 * 1024, name + " is a small file");
            var both = await Task.WhenAll(reader.ReadAsync(file, []), reader.ReadAsync(file, []));
            Assert.All(both, Assert.Null);

            // the end of its memory can come as an error the reader still answers "cannot be read" to; the others are gone without a word
            Assert.True(_log.Lines.Count == 2 || name == StrangerPdf.ManyLetters, $"{name}: {string.Join(' ', _log.Lines)}");
            _log.Lines.Clear();
            Assert.True((await reader.ReadAsync(normal, []))?.Number == "RE-4711", "nothing is read after " + name);
        }
    }

    [Fact]
    public async Task What_takes_too_long_is_ended_and_keeps_nobody_from_an_xml()
    {
        using var reader = Reader(Program, 5);
        var endless = StrangerPdf.Endless();
        var slow = Enumerable.Range(0, 3).Select(_ => reader.ReadAsync(endless, [])).ToList();
        Assert.Equal("RE-4711", (await reader.ReadAsync(new SupplierPaper().Xml(), []))!.Number);
        Assert.Contains(slow, s => !s.IsCompleted);
        Assert.All(await Task.WhenAll(slow), Assert.Null);

        // the request of the person ends: so does the process, and the caller hears it
        using var gone = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(endless, [], gone.Token));
    }

    [Fact]
    public async Task Whatever_the_process_does_there_is_no_error()
    {
        var pdf = StrangerPdf.Invoice(null, "Rechnung");
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        InvoiceReaderProgram Prints(string path) => OperatingSystem.IsWindows() ? new("cmd", ["/c", "type", path]) : new("/bin/cat", [path]);
        try
        {
            // an answer without end is not read to the end, and one that is no answer is none
            await File.WriteAllTextAsync(file, new string('a', InvoiceReaderProcess.MostAnswer + 1));
            Assert.Null(await Reader(Prints(file)).ReadAsync(pdf, []));
            Assert.Contains("too long", Assert.Single(_log.Lines), StringComparison.Ordinal);
            await File.WriteAllTextAsync(file, "<html>");
            Assert.Null(await Reader(Prints(file)).ReadAsync(pdf, []));
            Assert.Contains("JsonException", _log.Lines[1], StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }

        // it does not start, or ends with a failure, or the application never said how
        Assert.Null(await Reader(new InvoiceReaderProgram(file, [])).ReadAsync(pdf, []));
        Assert.Null(await Reader(new InvoiceReaderProgram(Program.FileName, ["--no-such-thing"])).ReadAsync(pdf, []));
        Assert.Null(await Reader(null).ReadAsync(pdf, []));
        Assert.Equal(5, _log.Lines.Count);
        Assert.NotNull(await Reader(null).ReadAsync(new SupplierPaper().Xml(), []));
    }

    [Fact]
    public void The_process_gets_nothing_of_the_application()
    {
        const string Secret = "MATBIZ__Database__Password_OfTheTest";
        Environment.SetEnvironmentVariable(Secret, "geheim");
        try
        {
            var start = InvoiceReaderProcess.StartOf(Program);
            Assert.False(start.Environment.ContainsKey(Secret));
            Assert.All(start.Environment.Keys, k => Assert.True(k is "SystemRoot" or "windir" or "LD_LIBRARY_PATH" || k.StartsWith("DOTNET_", StringComparison.Ordinal), k));
            Assert.Equal("0x10000000", start.Environment["DOTNET_GCHeapHardLimit"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Secret, null);
        }
    }

    /// <summary>The text for the assistant (C-06) comes out of the same process: only of a PDF, never more than a question may have.</summary>
    [Fact]
    public async Task The_text_of_a_pdf_comes_out_of_the_process()
    {
        using var reader = Reader(Program);
        var text = await reader.TextAsync(StrangerPdf.Invoice(null, "Rechnung RE-9001", "Gesamtbetrag 119,00 EUR"));
        Assert.Contains("RE-9001", text!.Text, StringComparison.Ordinal);
        Assert.Contains("119,00", text.Text, StringComparison.Ordinal);
        Assert.False(text.IsPartial);

        // what is left out is said: more text than a question may have, and more pages than are looked at
        var much = (await reader.TextAsync(StrangerPdf.Invoice(null, [.. Enumerable.Repeat("Eine Zeile mit etwas Text", 3000)])))!;
        Assert.InRange(much.Text.Length, 10_000, InvoiceReaderProcess.MostText);
        Assert.True(much.IsPartial);
        Assert.False((await reader.TextAsync(StrangerPdf.Pages(["Rechnung"], ["Seite 2"], ["Seite 3"])))!.IsPartial);
        var four = (await reader.TextAsync(StrangerPdf.Pages(["Rechnung"], ["Seite 2"], ["Seite 3"], ["Seite 4"])))!;
        Assert.True(four.IsPartial);
        Assert.Contains("Seite 3", four.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Seite 4", four.Text, StringComparison.Ordinal);

        // one that carries an e-invoice says nothing more, also when that one is broken
        Assert.Null(await reader.TextAsync(StrangerPdf.Invoice("<rsm:CrossIndustryInvoice xmlns:rsm=\"x\"><broken"u8.ToArray(), "Rechnung RE-9001")));
        Assert.Null(await reader.TextAsync(StrangerPdf.Invoice("nothing of use"u8.ToArray(), "Rechnung RE-9001")));

        // a scan has none, and what is no PDF never gets there
        Assert.True(string.IsNullOrWhiteSpace((await reader.TextAsync(StrangerPdf.Invoice(null)))?.Text));
        Assert.Null(await reader.TextAsync("%PDF-1.7\nnothing"u8.ToArray()));
        Assert.Null(await reader.TextAsync([]));
        Assert.Empty(_log.Lines);
        Assert.Null(await Reader(null).TextAsync(StrangerPdf.Invoice(null, "Rechnung")));
    }

    /// <summary>The verb given by hand: no server starts, nothing is written, it ends at once.</summary>
    [Fact]
    public async Task The_verb_by_hand_does_nothing()
    {
        var folder = Directory.CreateTempSubdirectory("matbiz-verb");
        try
        {
            var start = InvoiceReaderProcess.StartOf(Program);
            start.WorkingDirectory = folder.FullName;
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            var said = await process.StandardOutput.ReadToEndAsync();
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(patience.Token);
            Assert.Equal((2, string.Empty), (process.ExitCode, said));
            Assert.Empty(folder.GetFileSystemInfos());
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        // what is no question is none
        Assert.Equal(2, InvoiceReaderProcess.Read(new MemoryStream([1, 0]), Stream.Null));
        Assert.Equal(2, InvoiceReaderProcess.Read(new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F, 1]), Stream.Null));
        Assert.Equal(1, InvoiceReaderProcess.Read(new MemoryStream([9, 0, 0, 0, .. "[]"u8]), Stream.Null));
        using var answer = new MemoryStream();
        Assert.Equal(0, InvoiceReaderProcess.Read(new MemoryStream([2, 0, 0, 0, .. "[]"u8, .. new SupplierPaper().Xml()]), answer));
        Assert.Contains("RE-4711", Encoding.UTF8.GetString(answer.ToArray()), StringComparison.Ordinal);
    }

    private sealed class Notes : ILogger<InvoiceFileReader>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }
}
