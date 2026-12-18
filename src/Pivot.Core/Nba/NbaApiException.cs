namespace Pivot.Core.Nba;

/// <summary>Any failure talking to or reading from NBA.com stats. Messages are suitable for showing in the UI.</summary>
public class NbaApiException : Exception
{
    public int? StatusCode { get; }

    public NbaApiException(string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }
}
