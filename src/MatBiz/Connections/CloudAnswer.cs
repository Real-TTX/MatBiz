using System.Net;

namespace MatBiz.Host.Connections;

/// <summary>
/// How a MatCloud answered one question, for the code that asks through MatPlatform (C-04): <c>MatCloudConnection</c> keeps to itself that nobody
/// answered while a code waits and that a sign-out was refused. The one who asks calls <see cref="Listen"/> before, <see cref="CloudAnswers"/> notes the
/// status of the answer in it; the words of the other side are never in here.
/// </summary>
internal sealed class CloudAnswer
{
    private static readonly AsyncLocal<CloudAnswer?> Listening = new();

    private bool _asked;
    private bool _withKey;
    private HttpStatusCode? _status;

    /// <summary>The one that listens in this flow; null when nobody does.</summary>
    public static CloudAnswer? Current => Listening.Value;

    /// <summary>A question went out and nobody answered (in time, or with an answer that can be read).</summary>
    public bool IsMissing => _asked && _status is null;

    /// <summary>
    /// MatCloud did not confirm a sign-out: the device is still there. Confirmed is an answer of success, and 401 to a key: MatCloud does not know it.
    /// Without a question (a lost connection has no key left) there is nothing to confirm.
    /// </summary>
    public bool LeftDevice => _asked && !(_status is { } status && ((int)status is >= 200 and < 300 || (status == HttpStatusCode.Unauthorized && _withKey)));

    /// <summary>Listens to the questions of the calling method (and of what it calls) from here on.</summary>
    public static CloudAnswer Listen()
    {
        var answer = new CloudAnswer();
        Listening.Value = answer;
        return answer;
    }

    /// <summary>A question goes out, <paramref name="withKey"/> or without the key of the device (it may not be readable any more).</summary>
    public void Ask(bool withKey) => (_asked, _withKey, _status) = (true, withKey, null);

    /// <summary>The answer is here.</summary>
    public void Note(HttpStatusCode status) => _status = status;
}
