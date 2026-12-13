namespace NexusStudio.AppCore.Commands;

/// <summary>
/// Exit codes, the same on every transport (the efc/1 table): a command's result, the process code of a client.
/// Clients branch on these and on <see cref="Reasons"/>, never on the text of an error.
/// </summary>
public static class Exit
{
    public const int Ok = 0;
    public const int Failed = 1;
    /// <summary>Bad request or arguments.</summary>
    public const int BadArgs = 2;
    public const int NoCommand = 3;
    /// <summary>An exception, or interrupted (the server restarted).</summary>
    public const int Crashed = 4;
    /// <summary>Time is up (the call may still finish: wait for it by id).</summary>
    public const int Timeout = 5;
    /// <summary>Another changing call holds the lock.</summary>
    public const int Busy = 6;
    public const int Cancelled = 7;
    /// <summary>No rights, or the human did not confirm.</summary>
    public const int Denied = 8;
    /// <summary>No server (host, game) to talk to.</summary>
    public const int NoServer = 10;
    /// <summary>The target is ambiguous (several games or channels match).</summary>
    public const int Ambiguous = 11;
    /// <summary>The target does not answer; the request was not sent.</summary>
    public const int NoTarget = 12;
    /// <summary>The server is silent (no pulse).</summary>
    public const int Silent = 13;
}

/// <summary>Stable machine reasons that come with a non-zero exit code.</summary>
public static class Reasons
{
    public const string BadRequest = "bad-request";
    public const string UnknownCommand = "unknown-command";
    public const string Expired = "expired";
    public const string Cancelled = "cancelled";
    public const string Timeout = "timeout";
    public const string Busy = "busy";
    public const string NoApproval = "no-approval";
    public const string ServerRestarted = "server-restarted";
    public const string Crashed = "crashed";
    public const string NotFound = "not-found";
    public const string NoGame = "no-game";
    public const string BadReference = "bad-reference";
    public const string ExpectFailed = "expect-failed";
    public const string StepTimeout = "step-timeout";
    public const string TooLarge = "too-large";
}
