using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using MatBiz.Contracts.Assistant;
using MatBiz.Kernel.Texts;

namespace MatBiz.Assistant.Business;

/// <summary>What the model is told: the files in <c>Prompts/</c>, and the message made of what is on the screen.</summary>
internal static class Prompts
{
    private static readonly ConcurrentDictionary<string, string> Files = new(StringComparer.Ordinal);

    /// <summary>The instructions for reading an invoice.</summary>
    public static string Invoice => File("IncomingInvoice.en.txt");

    /// <summary>About how long a text of <paramref name="kind"/> should be; <see cref="ModelText.MaxLength"/> is where it is cut.</summary>
    public static int LengthOf(ProposalKind kind) => kind switch
    {
        ProposalKind.ItemDescription => 1200,
        ProposalKind.DunningText => 900,
        ProposalKind.LineText => 500,
        _ => 400,
    };

    /// <summary>The instructions for a text.</summary>
    /// <param name="kind">Which field.</param>
    /// <param name="language">The language of the text.</param>
    /// <param name="tone">The tone (<c>assistant.tone</c>).</param>
    /// <param name="address">How the reader is addressed (<c>assistant.address</c>).</param>
    /// <param name="instructions">What the company adds (<c>assistant.instructions</c>).</param>
    public static string Text(ProposalKind kind, string language, string tone, string address, string? instructions) =>
        new StringBuilder(File($"Rules.{language}.txt"))
            .Replace("{task}", File($"{kind}.{language}.txt"))
            .Replace("{tone}", Kernel.Texts.Text.In(language, "assistant.Prompt.Tone." + tone))
            .Replace("{address}", Kernel.Texts.Text.In(language, "assistant.Prompt.Address." + address))
            .Replace("{length}", LengthOf(kind).ToString(CultureInfo.InvariantCulture))

            // last: what a person wrote is not searched for places to fill
            .Replace("{instructions}", string.IsNullOrWhiteSpace(instructions) ? string.Empty : "- " + instructions.Trim())
            .ToString().Trim();

    /// <summary>What is on the screen as a message; only what is there.</summary>
    public static string Details(TextSuggestionInput input, string language)
    {
        var text = new StringBuilder();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                text.Append(Kernel.Texts.Text.In(language, "assistant.Prompt." + key)).Append(": ").Append(value.Trim()).Append('\n');
            }
        }

        Add("Document", input.DocumentType);
        Add("Subject", input.Subject);
        var culture = CultureInfo.GetCultureInfo(language);
        var lines = input.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Name)).Take(TextSuggestionInput.MostLines).ToList();
        if (lines.Count > 0)
        {
            text.Append(Kernel.Texts.Text.In(language, "assistant.Prompt.Lines")).Append(":\n");
            foreach (var line in lines)
            {
                text.Append("- ");
                if (line.Quantity is { } quantity)
                {
                    text.Append(quantity.ToString("0.####", culture)).Append(' ');
                    if (!string.IsNullOrWhiteSpace(line.Unit))
                    {
                        text.Append(line.Unit.Trim()).Append(' ');
                    }
                }

                text.Append(line.Name.Trim()).Append('\n');
            }
        }

        Add("Present", input.Text);
        return text.Length == 0 ? Kernel.Texts.Text.In(language, "assistant.Prompt.Nothing") : text.ToString().TrimEnd();
    }

    private static string File(string name) => Files.GetOrAdd(name, static n =>
    {
        using var stream = typeof(Prompts).Assembly.GetManifestResourceStream("MatBiz.Assistant.Prompts." + n)
            ?? throw new InvalidOperationException($"The prompt {n} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    });
}
