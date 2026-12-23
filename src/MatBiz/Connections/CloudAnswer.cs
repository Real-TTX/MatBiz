using System.Net;

namespace MatBiz.Host.Connections;

/// <summary>
/// How a MatCloud answered one question, for the code that asks through MatPlatform (C-04): <c>MatCloudConnection</c> keeps to itself that nobody
/// answered while a code waits, that a sign-out was refused, and how far a mail came before the answer went missing (C-05). The one who asks calls
/// <see cref="Listen"/> before, <see cref="CloudAnswers"/> notes the status of the answer in it; the words of the other side are never in here.
/// </summary>
internal sealed class CloudAnswer
{
    private static readonly AsyncLocal<CloudAnswer?> Listening = new();

    private bool _asked;
    private string? _key;
    private HttpStatusCode? _status;

    /// <summary>The one that listens in this flow; null when nobody does.</summary>
    public static CloudAnswer? Current => Listening.Value;

    /// <summary>A question went out and nobody answered (in time, or with an answer that can be read).</summary>
    public bool IsMissing => _asked && _status is null;

    /// <summary>The status of the answer; null while there is none.</summary>
    public HttpStatusCode? Status => _status;

    /// <summary>The content of the question began to go out: from here on the other side may have acted on it.</summary>
    public bool IsHandedOver { get; private set; }

    /// <summary>The refusal carries words of an application (JSON): it comes from MatCloud and not from something in front of it.</summary>
    public bool HasWords { get; private set; }

    /// <summary>
    /// MatCloud did not confirm a sign-out: the device is still there. Confirmed is an answer of success, and 401 to a key: MatCloud does not know it.
    /// Without a question (a lost connection has no key left) there is nothing to confirm.
    /// </summary>
    public bool LeftDevice => _asked && !(_status is { } status && ((int)status is >= 200 and < 300 || (status == HttpStatusCode.Unauthorized && _key is not null)));

    /// <summary>Listens to the questions of the calling method (and of what it calls) from here on.</summary>
    public static CloudAnswer Listen()
    {
        var answer = new CloudAnswer();
        Listening.Value = answer;
        return answer;
    }

    /// <summary>A question goes out with <paramref name="key"/>, the key of the device (null without one; it may not be readable any more).</summary>
    public void Ask(string? key) => (_asked, _key, _status, IsHandedOver, HasWords) = (true, key, null, false, false);

    /// <summary>The content of the question begins to go out.</summary>
    public void HandOver() => IsHandedOver = true;

    /// <summary>The answer is here, <paramref name="withWords"/> or without words of an application.</summary>
    public void Note(HttpStatusCode status, bool withWords = false) => (_status, HasWords) = (status, withWords);

    /// <summary><paramref name="text"/> without the key of the device, should the other side have sent it back.</summary>
    public string WithoutKey(string text) => _key is null ? text : text.Replace(_key, "***", StringComparison.OrdinalIgnoreCase);
}
