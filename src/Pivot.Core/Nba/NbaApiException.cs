namespace Pivot.Core.Nba;

/// <summary>Any failure talking to or reading from NBA.com stats. Messages are suitable for showing in the UI.</summary>
public class NbaApiException : Exception
{
    public int? StatusCode { get; }

    /// <summary>NBA.com could not be reached or did not answer in time. False for HTTP errors and odd responses.</summary>
    public bool IsConnectionFailure =>
        StatusCode is null && InnerException is HttpRequestException or OperationCanceledException;

    public NbaApiException(string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }
}
